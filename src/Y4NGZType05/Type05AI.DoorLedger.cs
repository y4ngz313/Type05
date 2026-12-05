using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    /// <summary>
    /// One door in a robot's ledger: its primary DoorLock and twin (default when none), the weld id (a host counter
    /// never reused in the process), the status (Type05DoorStatus), the weld's integrity and full integrity (0 for a
    /// cut) and the seam anchor in the frame of the primary door's network root.
    /// </summary>
    internal struct Type05DoorRecord : INetworkSerializeByMemcpy, IEquatable<Type05DoorRecord>
    {
        public NetworkBehaviourReference Door;
        public NetworkBehaviourReference Twin;
        public int WeldId;
        public byte Status;
        public ushort Integrity;
        public ushort MaxIntegrity;
        public Vector3 Seam;

        public bool Equals(Type05DoorRecord other) =>
            Door.Equals(other.Door) && Twin.Equals(other.Twin) && WeldId == other.WeldId && Status == other.Status
            && Integrity == other.Integrity && MaxIntegrity == other.MaxIntegrity && Seam.Equals(other.Seam);

        public override bool Equals(object obj) => obj is Type05DoorRecord other && Equals(other);

        public override int GetHashCode() => unchecked((Door.GetHashCode() * 397 ^ WeldId) * 397 ^ Status * 31 ^ Integrity);
    }

    public sealed partial class Type05AI
    {
        // The strike a press on a weld makes, from the robot.
        private const string DoorStrikeCue = "RT_sfx_Type5_5_Shot";

        // A player's refused presses log at most once per this many seconds.
        private const double PressRefusalLogGap = 1.0;

        private static readonly RaycastHit[] PressHits = new RaycastHit[16];

        // Host: the last weld id handed out.
        private static int _lastWeldId;

        // Every machine: the last reconcile pass of any robot, so one robot's pass never matches another's.
        private static int _doorReconcilePass;

        // Server write, everyone read: the doors this robot welded or cut, which late joiners receive with the spawn.
        private NetworkList<Type05DoorRecord> _doorLedger;

        // Every machine: a door in the ledger has not resolved yet, and is tried again next frame.
        private bool _doorReconcile;

        // Every machine: the welds this robot shows here, the weld ids whose cut was applied here and the weld ids
        // already logged as not resolved.
        private readonly List<Type05WeldHold> _weldHolds = new List<Type05WeldHold>();
        private readonly List<int> _cutsApplied = new List<int>();
        private readonly List<int> _unresolvedWelds = new List<int>();

        // Every machine: the doors the state's seal guards, and the door it names while that has not resolved yet.
        private readonly List<Type05WeldHold> _sealGuards = new List<Type05WeldHold>();
        private ulong _sealGuardDoor;
        private bool _sealGuardPending;

        // Host: the ledger's revision, each player slot's press cooldown, the refused-press log gate of each slot and,
        // last, of every sender with no slot, and the press count.
        private int _doorRevision;
        private readonly Type05PressClock _pressClock = new Type05PressClock();
        private readonly double[] _pressRefusalLogAt = new double[Type05SearchTuning.PlayerSlots + 1];
        private int _pressSequence;

        // Host: the doors players broke the weld of, which the robot does not seal again for SealBreakGrace.
        private readonly Type05DoorGrace _sealGrace = new Type05DoorGrace();

        /// <summary>
        /// Host: a weld this robot made is gone, broken by presses, cut, dropped or released; reason says which. The
        /// door is the group's primary door id.
        /// </summary>
        partial void OnHostWeldVanished(ulong door, int weldId, string reason);

        // The ledger exists before the spawn, as a NetworkList must.
        private void AwakeDoorLedger()
        {
            _doorLedger = new NetworkList<Type05DoorRecord>(null, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);
            Array.Fill(_pressRefusalLogAt, double.NegativeInfinity);
        }

        // Every machine: applies the spawn's ledger, then each change as it lands, so a weld shows in the same step as
        // the state that ends its seal; the host builds its door map for the round.
        private void OnNetworkSpawnDoorLedger()
        {
            _doorLedger.OnListChanged += OnDoorLedgerChanged;
            if (_doorLedger.Count > 0)
                ReconcileDoors();
            if (IsServer)
                Type05DoorMap.EnsureBuilt();
        }

        private void OnNetworkDespawnDoorLedger()
        {
            _doorLedger.OnListChanged -= OnDoorLedgerChanged;
            ReleaseDoorsHere("despawn");
        }

        private void OnDoorLedgerChanged(NetworkListEvent<Type05DoorRecord> change) => ReconcileDoors();

        // Every machine, each frame: applies a ledger door that had not resolved, and a seal guard whose door had not.
        private void UpdateDoorLedger()
        {
            if (_doorReconcile)
                ReconcileDoors();
            if (_sealGuardPending)
                ApplySealGuard(State);
        }

        /// <summary>
        /// Host: welds the group shut with the full clamped WeldIntegrity and the seam at seamLocal (its Frame's space,
        /// SeamAnchor), and returns the weld id; 0 when the group is not spawned or not measured.
        /// </summary>
        internal int HostCommitWeld(Type05DoorGroup group, Vector3 seamLocal)
        {
            if (!IsServer || !IsSpawned || group == null || !group.Spawned || !group.HasGeometry)
                return 0;

            int integrity = Type05DoorRules.ClampIntegrity(Plugin.ModConfig.WeldIntegrity.Value);
            Type05DoorRecord record = NewRecord(group, seamLocal);
            record.Status = (byte)Type05DoorStatus.Welded;
            record.Integrity = (ushort)integrity;
            record.MaxIntegrity = (ushort)integrity;
            DropFromOtherRobots(group.Id, "weld");
            WriteDoorRecord(group.Id, record, "weld");
            return record.WeldId;
        }

        /// <summary>
        /// Host: cuts the group open. Its record becomes a Cut with a new weld id, which lifts any weld on it first, and
        /// every machine then applies the cut once: unlocked when locked and open when shut. The record stays for the
        /// robot's life, so a late joiner applies it too; later use of the door is ordinary. False when the group is
        /// not spawned.
        /// </summary>
        internal bool HostCommitCut(Type05DoorGroup group)
        {
            if (!IsServer || !IsSpawned || group == null || !group.Spawned)
                return false;

            DropFromOtherRobots(group.Id, "cut");
            int index = IndexOfDoor(group.Id);
            bool welded = index >= 0 && _doorLedger[index].Status == (byte)Type05DoorStatus.Welded;
            int oldWeld = index >= 0 ? _doorLedger[index].WeldId : 0;
            Type05DoorRecord record = NewRecord(group, index >= 0 ? _doorLedger[index].Seam : Vector3.zero);
            record.Status = (byte)Type05DoorStatus.Cut;
            WriteDoorRecord(group.Id, record, "cut");
            if (welded)
                OnHostWeldVanished(group.Id, oldWeld, "cut");
            return true;
        }

        /// <summary>Host: lifts every weld this robot holds, keeping its cuts.</summary>
        internal void HostReleaseWelds(string reason)
        {
            if (!IsServer || _doorLedger == null)
                return;

            for (int i = _doorLedger.Count - 1; i >= 0; i--)
            {
                Type05DoorRecord record = _doorLedger[i];
                if (record.Status != (byte)Type05DoorStatus.Welded)
                    continue;
                ulong door = DoorId(record);
                _doorLedger.RemoveAt(i);
                LogLedger(door, record, "removed", reason);
                OnHostWeldVanished(door, record.WeldId, reason);
            }
        }

        /// <summary>Host: forgets the door's record, weld or cut (its leaf is gone, or another robot takes it).</summary>
        internal void HostDropDoor(ulong door, string reason)
        {
            if (!IsServer || _doorLedger == null)
                return;

            int index = IndexOfDoor(door);
            if (index < 0)
                return;
            Type05DoorRecord record = _doorLedger[index];
            _doorLedger.RemoveAt(index);
            LogLedger(door, record, "removed", reason);
            if (record.Status == (byte)Type05DoorStatus.Welded)
                OnHostWeldVanished(door, record.WeldId, reason);
        }

        /// <summary>Host: this robot's ledger holds a weld on the door, as its primary or its twin.</summary>
        internal bool Welded(DoorLock door)
        {
            if (door == null || _doorLedger == null)
                return false;
            for (int i = 0; i < _doorLedger.Count; i++)
            {
                Type05DoorRecord record = _doorLedger[i];
                if (record.Status != (byte)Type05DoorStatus.Welded)
                    continue;
                if ((record.Door.TryGet(out DoorLock primary, NetworkManager) && primary == door)
                    || (record.Twin.TryGet(out DoorLock twin, NetworkManager) && twin == door))
                    return true;
            }

            return false;
        }

        /// <summary>The local player's press on a weld this robot shows: sent to the host, which judges it.</summary>
        internal void SendWeldPress(DoorLock door, int weldId)
        {
            StartOfRound round = StartOfRound.Instance;
            if (!IsSpawned || door == null || !door.IsSpawned || round == null)
                return;
            RequestWeldPressServerRpc(new NetworkBehaviourReference(door), weldId, round.randomMapSeed);
        }

        [ServerRpc(RequireOwnership = false)]
        private void RequestWeldPressServerRpc(NetworkBehaviourReference door, int weldId, int roundSeed, ServerRpcParams rpcParams = default)
        {
            AcceptWeldPress(rpcParams.Receive.SenderClientId, door, weldId, roundSeed);
        }

        // Host: one press from client sender on a weld. The ledger, the round, the sender's player, its reach to the
        // weld and a clear line decide it (Type05DoorRules.PressRefusal); an accepted press strikes the weld and takes
        // PressDamage off it, and the last one breaks it: the record goes and the door opens.
        private void AcceptWeldPress(ulong sender, NetworkBehaviourReference doorRef, int weldId, int roundSeed)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || _doorLedger == null)
                return;

            PlayerControllerB[] players = round.allPlayerScripts;
            int slot = round.ClientPlayerList.TryGetValue(sender, out int listed) ? listed : Type05State.NoTarget;
            PlayerControllerB player = (uint)slot < (uint)players.Length ? players[slot] : null;
            int index = doorRef.TryGet(out DoorLock pressed, NetworkManager) ? IndexOfDoor(pressed) : -1;
            Type05DoorRecord record = index >= 0 ? _doorLedger[index] : default;
            Type05WeldHold hold = index >= 0 ? Type05WeldHold.Of(pressed) : null;
            ulong door = index >= 0 ? pressed.NetworkObjectId : 0UL;

            Type05PressFacts facts = default;
            facts.WeldPresent = index >= 0 && record.Status == (byte)Type05DoorStatus.Welded;
            facts.WeldIdMatches = record.WeldId == weldId;
            facts.RoundMatches = roundSeed == round.randomMapSeed && round.shipHasLanded;
            facts.SenderOwnsPlayer = player != null && VictimRpc.SenderOwnsSlot(sender, player);
            facts.PlayerAlive = player != null && player.isPlayerControlled && !player.isPlayerDead;
            facts.Captive = player != null && (player.isClimbingLadder || player.inSpecialInteractAnimation || (_catchLive && _catchSlot == slot));
            facts.ReachDistance = float.PositiveInfinity;
            if (player != null && player.gameplayCamera != null && hold != null && hold.NearestWeldPoint(player.gameplayCamera.transform.position, out Vector3 nearest))
            {
                Vector3 eye = player.gameplayCamera.transform.position;
                facts.ReachDistance = Vector3.Distance(eye, nearest);
                facts.LineClear = PressLineClear(eye, nearest, hold, record);
            }

            double now = RuleNow;
            string refusal = Type05DoorRules.PressRefusal(facts, _pressClock, slot, now);
            int sequence = ++_pressSequence;
            if (refusal != null)
            {
                int gate = (uint)slot < (uint)Type05SearchTuning.PlayerSlots ? slot : Type05SearchTuning.PlayerSlots;
                if (now >= _pressRefusalLogAt[gate] + PressRefusalLogGap)
                {
                    _pressRefusalLogAt[gate] = now;
                    LogPress(sender, slot, door, record, sequence, false, refusal, record.Integrity);
                }

                return;
            }

            int integrity = Type05DoorRules.PressedIntegrity(record.Integrity);
            float volume = Plugin.ModConfig.DoorStrikeVolume.Value;
            if (volume > 0f)
                PlayCueHost(DoorStrikeCue, volume);
            LogPress(sender, slot, door, record, sequence, true, "accepted", integrity);
            if (integrity > 0)
            {
                record.Integrity = (ushort)integrity;
                WriteDoorRecord(door, record, "press");
                return;
            }

            BreakWeld(index, door, record);
        }

        // Host: the eye sees the weld point past nothing but the door's own colliders and the weld.
        private bool PressLineClear(Vector3 eye, Vector3 point, Type05WeldHold hold, in Type05DoorRecord record)
        {
            Vector3 toPoint = point - eye;
            float distance = toPoint.magnitude;
            if (distance <= 0.01f)
                return true;

            record.Twin.TryGet(out DoorLock twinDoor, NetworkManager);
            Type05WeldHold twin = twinDoor != null ? Type05WeldHold.Of(twinDoor) : null;
            int hits = Physics.RaycastNonAlloc(eye, toPoint / distance, PressHits, distance - 0.01f,
                StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < hits; i++)
            {
                Collider collider = PressHits[i].collider;
                if (!hold.OwnsCollider(collider) && (twin == null || !twin.OwnsCollider(collider)))
                    return false;
            }

            return true;
        }

        // Host: the last press broke the weld: the record goes, which lifts it here at once, every machine lifts it,
        // the door opens and the door's seal grace starts.
        private void BreakWeld(int index, ulong door, Type05DoorRecord record)
        {
            record.Door.TryGet(out DoorLock primary, NetworkManager);
            record.Twin.TryGet(out DoorLock twin, NetworkManager);
            _doorLedger.RemoveAt(index);
            _sealGrace.RecordBreak(DoorId(record), RuleNow);
            record.Integrity = 0;
            LogLedger(door, record, "removed", "break");
            Type05WeldHold.Of(primary)?.OpenNetworked();
            Type05WeldHold.Of(twin)?.OpenNetworked();
            OnHostWeldVanished(door, record.WeldId, "break");
        }

        /// <summary>
        /// Host, after it refused an open a client asked for on a door this robot guards: tells every client how the
        /// host shows the door's picture.
        /// </summary>
        internal void HostSendDoorPicture(DoorLock door, bool open)
        {
            if (IsServer && IsSpawned && door != null && door.IsSpawned)
                DoorPictureClientRpc(new NetworkBehaviourReference(door), open);
        }

        [ClientRpc]
        private void DoorPictureClientRpc(NetworkBehaviourReference door, bool open)
        {
            if (!IsServer && door.TryGet(out DoorLock shown, NetworkManager))
                Type05WeldHold.Of(shown).ShowPicture(open);
        }

        private Type05DoorRecord NewRecord(Type05DoorGroup group, Vector3 seamLocal)
        {
            Type05DoorRecord record = default;
            record.Door = new NetworkBehaviourReference(group.Primary);
            record.Twin = group.Twin != null ? new NetworkBehaviourReference(group.Twin) : default;
            record.WeldId = ++_lastWeldId;
            record.Seam = seamLocal;
            return record;
        }

        // Host: another robot's record on the door goes before this robot writes its own.
        private void DropFromOtherRobots(ulong door, string reason)
        {
            for (int i = 0; i < Live.Count; i++)
            {
                if (Live[i] != null && Live[i] != this)
                    Live[i].HostDropDoor(door, reason);
            }
        }

        // Host: writes the door's record in place or adds it and logs it; the change applies it here at once.
        private void WriteDoorRecord(ulong door, Type05DoorRecord record, string reason)
        {
            int index = IndexOfDoor(door);
            if (index >= 0)
                _doorLedger[index] = record;
            else
                _doorLedger.Add(record);
            LogLedger(door, record, ((Type05DoorStatus)record.Status).ToString(), reason);
        }

        // The index of the record whose primary door has network object id door, or -1.
        private int IndexOfDoor(ulong door)
        {
            if (_doorLedger == null)
                return -1;
            for (int i = 0; i < _doorLedger.Count; i++)
            {
                if (DoorId(_doorLedger[i]) == door)
                    return i;
            }

            return -1;
        }

        // The index of the record whose primary or twin door is door, or -1.
        private int IndexOfDoor(DoorLock door)
        {
            for (int i = 0; i < _doorLedger.Count; i++)
            {
                Type05DoorRecord record = _doorLedger[i];
                if ((record.Door.TryGet(out DoorLock primary, NetworkManager) && primary == door)
                    || (record.Twin.TryGet(out DoorLock twin, NetworkManager) && twin == door))
                    return i;
            }

            return -1;
        }

        private ulong DoorId(in Type05DoorRecord record) =>
            record.Door.TryGet(out DoorLock primary, NetworkManager) ? primary.NetworkObjectId : 0UL;

        // Every machine: shows each record's door as the ledger has it (Type05DoorRules.Reconcile, again after every
        // step until nothing is left to do), then lifts every weld this robot shows whose record is gone. A record
        // whose doors do not resolve yet waits for the next frame.
        private void ReconcileDoors()
        {
            _doorReconcile = false;
            if (_doorLedger == null)
                return;

            int pass = ++_doorReconcilePass;
            for (int i = 0; i < _doorLedger.Count; i++)
            {
                Type05DoorRecord record = _doorLedger[i];
                DoorLock twinDoor = null;
                bool resolved = record.Door.TryGet(out DoorLock primary, NetworkManager)
                    && (record.Twin.Equals(default(NetworkBehaviourReference)) || record.Twin.TryGet(out twinDoor, NetworkManager));
                if (!resolved)
                {
                    _doorReconcile = true;
                    if (!_unresolvedWelds.Contains(record.WeldId))
                    {
                        _unresolvedWelds.Add(record.WeldId);
                        LogApply(record, null, Type05DoorApply.None, false);
                    }

                    continue;
                }

                _unresolvedWelds.Remove(record.WeldId);
                Type05WeldHold hold = Type05WeldHold.Of(primary);
                Type05WeldHold twin = Type05WeldHold.Of(twinDoor);
                hold.ReconcilePass = pass;
                ApplyDoorRecord(record, hold, twin);
            }

            for (int i = _weldHolds.Count - 1; i >= 0; i--)
            {
                Type05WeldHold hold = _weldHolds[i];
                if (hold != null && hold.ReconcilePass == pass)
                    continue;
                _weldHolds.RemoveAt(i);
                if (hold == null)
                    continue;
                Type05DoorRecord gone = default;
                gone.WeldId = hold.AppliedWeldId;
                hold.ReleaseWeld("removed");
                LogApply(gone, hold, Type05DoorApply.ReleaseWeld, true);
            }
        }

        private void ApplyDoorRecord(in Type05DoorRecord record, Type05WeldHold hold, Type05WeldHold twin)
        {
            Type05DoorStatus desired = (Type05DoorStatus)record.Status;
            for (int step = 0; step < 3; step++)
            {
                bool leaf = hold.LeafPresent && (twin == null || twin.LeafPresent);
                Type05DoorApply apply = Type05DoorRules.Reconcile(desired, record.WeldId, record.Integrity,
                    hold.AppliedStatus, hold.AppliedWeldId, hold.AppliedIntegrity, _cutsApplied.Contains(record.WeldId), leaf);
                switch (apply)
                {
                    case Type05DoorApply.None:
                        return;
                    case Type05DoorApply.ApplyWeld:
                        hold.ApplyWeld(this, twin, record.WeldId, record.Integrity, record.Seam);
                        if (!_weldHolds.Contains(hold))
                            _weldHolds.Add(hold);
                        break;
                    case Type05DoorApply.UpdateIntegrity:
                        hold.SetIntegrity(record.Integrity);
                        break;
                    case Type05DoorApply.ReleaseWeld:
                        hold.ReleaseWeld(leaf ? "replaced" : "leaf-removed");
                        _weldHolds.Remove(hold);
                        break;
                    case Type05DoorApply.ApplyCut:
                        ApplyDoorCut(record.WeldId, hold, twin);
                        break;
                    case Type05DoorApply.ReleaseAndApplyCut:
                        hold.ReleaseWeld("cut");
                        _weldHolds.Remove(hold);
                        ApplyDoorCut(record.WeldId, hold, twin);
                        break;
                }

                LogApply(record, hold, apply, true);
            }
        }

        // Every machine, once per weld id: the host unlocks and opens the door through vanilla's networked paths, a
        // client unlocks and opens its own copy.
        private void ApplyDoorCut(int weldId, Type05WeldHold hold, Type05WeldHold twin)
        {
            _cutsApplied.Add(weldId);
            if (IsServer)
            {
                hold.UnlockNetworked();
                twin?.UnlockNetworked();
                hold.OpenNetworked();
                twin?.OpenNetworked();
                return;
            }

            hold.ApplyCutLocal();
            twin?.ApplyCutLocal();
        }

        // Every machine, from the state: the door a seal operation names is guarded with its twin from the moment the
        // state names it until the state names another door or none.
        private void ApplySealGuard(in Type05State state)
        {
            ulong door = state.DoorOpMode == Type05DoorMode.Seal ? state.DoorOpDoor : 0UL;
            if (door == _sealGuardDoor && !_sealGuardPending)
                return;

            ClearSealGuards();
            _sealGuardDoor = door;
            _sealGuardPending = false;
            if (door == 0UL)
                return;
            if (NetworkManager == null || !NetworkManager.SpawnManager.SpawnedObjects.TryGetValue(door, out NetworkObject root))
            {
                _sealGuardPending = true;
                return;
            }

            DoorLock[] doors = root.GetComponentsInChildren<DoorLock>();
            for (int i = 0; i < doors.Length; i++)
            {
                GuardSeal(doors[i]);
                DoorLock twin = doors[i].twinDoor;
                if (twin != null && twin.twinDoor == doors[i])
                    GuardSeal(twin);
            }
        }

        private void GuardSeal(DoorLock door)
        {
            Type05WeldHold hold = Type05WeldHold.Of(door);
            if (hold == null || _sealGuards.Contains(hold))
                return;
            hold.SetSealOwner(this);
            _sealGuards.Add(hold);
        }

        private int ClearSealGuards()
        {
            int count = _sealGuards.Count;
            for (int i = 0; i < count; i++)
            {
                if (_sealGuards[i] != null)
                    _sealGuards[i].ClearSealOwner(this);
            }

            _sealGuards.Clear();
            return count;
        }

        // Every machine, at despawn or destroy: lifts every weld and seal guard this robot shows here and forgets the
        // host's seal grace.
        private void ReleaseDoorsHere(string reason)
        {
            int holds = 0;
            int seams = 0;
            for (int i = _weldHolds.Count - 1; i >= 0; i--)
            {
                Type05WeldHold hold = _weldHolds[i];
                if (hold == null)
                    continue;
                seams += hold.SeamCount;
                hold.ReleaseWeld(reason);
                holds++;
            }

            _weldHolds.Clear();
            int guards = ClearSealGuards();
            int records = _doorLedger != null ? _doorLedger.Count : 0;
            bool any = holds > 0 || guards > 0 || _cutsApplied.Count > 0 || _unresolvedWelds.Count > 0 || _sealGuardDoor != 0UL;
            _cutsApplied.Clear();
            _unresolvedWelds.Clear();
            _sealGuardDoor = 0UL;
            _sealGuardPending = false;
            _doorReconcile = false;
            _sealGrace.Clear();
            if (any)
                Plugin.Log.LogInfo($"[Type05] door-reset robot={NetworkObjectId} reason={reason} records={records} holds={holds} seams={seams} guards={guards}");
        }

        private void LogLedger(ulong door, in Type05DoorRecord record, string status, string reason)
        {
            _doorRevision++;
            Plugin.Log.LogInfo($"[Type05] door-ledger robot={NetworkObjectId} round={RoundSeed()} revision={_doorRevision} group={door} weld={record.WeldId} status={status} integrity={record.Integrity}/{record.MaxIntegrity} reason={reason}");
        }

        private void LogApply(in Type05DoorRecord record, Type05WeldHold hold, Type05DoorApply apply, bool resolved)
        {
            ulong door = hold != null && hold.Door != null ? hold.Door.NetworkObjectId : 0UL;
            ulong peer = NetworkManager != null ? NetworkManager.LocalClientId : 0UL;
            bool locked = hold != null && hold.Door != null && hold.Door.isLocked;
            Plugin.Log.LogInfo($"[Type05] door-apply robot={NetworkObjectId} peer={peer} round={RoundSeed()} group={door} weld={record.WeldId} status={(Type05DoorStatus)record.Status} action={apply} resolved={resolved} seam={hold != null && hold.SeamCount > 0} blocker={hold != null && hold.WeldShown} obstacle={hold != null && hold.WeldShown} locked={locked} open={hold != null && hold.DoorOpened}");
        }

        private void LogPress(ulong sender, int slot, ulong door, in Type05DoorRecord record, int sequence, bool accepted, string reason, int remaining)
        {
            Plugin.Log.LogInfo($"[Type05] door-press robot={NetworkObjectId} sender={sender} slot={slot} group={door} weld={record.WeldId} revision={_doorRevision} sequence={sequence} accepted={accepted} reason={reason} remaining={remaining}/{record.MaxIntegrity}");
        }

        private static int RoundSeed() => StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0;
    }
}
