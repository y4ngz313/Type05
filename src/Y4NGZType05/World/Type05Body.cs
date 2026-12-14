using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05.World
{
    /// <summary>
    /// A dormant Type-05 body: a server-spawned prop with a host-written index and state, registered by that index on
    /// every machine, which shows it from its state. It hides while its state is Active or a robot names it; shown, it
    /// stands where its state puts it and poses its mode's clip through an animator that runs only while the clip
    /// plays, and a fresh power-down plays its chatter. A melee hit sparks on every machine; after the first wake the
    /// host lets the awake robot hear it.
    /// </summary>
    public sealed class Type05Body : NetworkBehaviour
    {
        private const float SparkLifetimeSeconds = 3f;
        private const string ChatterCueName = "RT_sfx_t5_Chatter";
        // A rejected hit is logged at most this often per body, in seconds.
        private const double ImpactLineSeconds = 1.0;
        // No chatter played yet on this machine; every generation is at least 0.
        private const int NoGeneration = -1;

        // Bodies on this machine by index; a despawned body's slot is null.
        private static readonly List<Type05Body> Registry = new List<Type05Body>(Type05DormantTuning.MaxBodies);
        private static GameObject _sparkPrefab;
        private static bool _sparkSearched;
        private static bool _passRadiusLogged;

        // Every body's chatter decode, made at the first chatter: a pick per Random node and the leaves of one play.
        private static int[] _chatterPicks;
        private static List<Type05CueLeafChoice> _chatterLeaves;
        private static Type05CueLeafChoice[] _chatterBuffer;

        /// <summary>The index the server writes into the next body it spawns, read in that body's OnNetworkSpawn.</summary>
        internal static int PendingIndex = Type05State.NoBody;

        /// <summary>The melee trigger, a slightly wider copy of the Blocker; set on the prefab.</summary>
        public CapsuleCollider HitBox;

        private readonly NetworkVariable<int> _index = new NetworkVariable<int>(Type05State.NoBody);
        private readonly NetworkVariable<Type05BodyNetState> _state = new NetworkVariable<Type05BodyNetState>(
            new Type05BodyNetState { Value = Type05BodyState.Initial });
        private bool _ownDespawn;

        // Cached at spawn: every renderer (the plate's among them), collider and NavMesh obstacle under the body, the
        // model's animator, which the prefab carries disabled (null when the prefab could not get one), and the blood coat
        // on those renderers, released at despawn or destroy.
        private Renderer[] _renderers;
        private Renderer _plateRenderer;
        private Collider[] _colliders;
        private NavMeshObstacle[] _obstacles;
        private ScanNodeProperties _scanNode;
        private Collider _scanCollider;
        private Animator _animator;
        private Type05BloodCoat _coat;
        private Type05EyeEmissive _eyeEmissive;

        // What this machine shows; the prefab spawns with everything on. Solid: shown and standing (not shutdown or destroyed).
        private bool _shown = true;
        private bool _solid = true;
        private bool _plateShown = true;
        private bool _scanApplied;

        // The clip and time the model shows, the baked sleep pose until the animator first poses it; _posing while the
        // state's clip still plays.
        private Type05Clip _posedClip = Type05Clip.Sleep;
        private float _posedTime;
        private bool _posing;

        // The chatter's player, made at the first chatter, and the generation it last played or the spawn showed.
        private Type05AudioPlayer _chatter;
        private int _chatterGeneration = NoGeneration;

        // Host, on the rule clock: the body's last relayed hit and its last rejected hit's line.
        private double _relayAt = double.NegativeInfinity;
        private double _impactLineAt = double.NegativeInfinity;

        internal int Index => _index.Value;

        /// <summary>The body's state as the host last wrote it.</summary>
        internal Type05BodyState State => _state.Value.Value;

        /// <summary>Every machine: this dormant body prop is currently visible (not hidden as the active robot's body).</summary>
        internal bool IsShown => _shown;

        // The clip clock every machine shares.
        private double ServerNow => NetworkManager != null ? NetworkManager.ServerTime.Time : Time.timeAsDouble;

        // The per-frame callback has work: the state's clip plays or the chatter sounds.
        private bool Busy => _posing || (_chatter != null && !_chatter.Idle);

        internal static bool TryGet(int index, out Type05Body body)
        {
            body = index >= 0 && index < Registry.Count ? Registry[index] : null;
            return body != null;
        }

        /// <summary>The shown, standing body whose centre is nearest position seen from above; false when this machine shows none.</summary>
        internal static bool TryNearestPlanar(Vector3 position, out int index, out float distance)
        {
            index = Type05State.NoBody;
            distance = float.PositiveInfinity;
            for (int i = 0; i < Registry.Count; i++)
            {
                Type05Body body = Registry[i];
                if (body == null || !body._solid)
                    continue;

                Vector3 offset = body.transform.position - position;
                float planar = Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z);
                if (planar < distance)
                {
                    index = i;
                    distance = planar;
                }
            }

            return index != Type05State.NoBody;
        }

        /// <summary>
        /// Every machine, zero allocations: fills <paramref name="rootsBuffer"/> with the GameObject of every currently
        /// visible dormant/resting/cooling Type05Body prop (excluding the active body and destroyed/despawned bodies)
        /// for Afterlife's ghost-only Channel 1 Green outlines.
        /// </summary>
        internal static int CollectGhostOutlineRoots(int excludeBodyIndex, object[] rootsBuffer)
        {
            if (rootsBuffer == null || rootsBuffer.Length == 0)
                return 0;

            int written = 0;
            for (int i = 0; i < Registry.Count && written < rootsBuffer.Length; i++)
            {
                Type05Body body = Registry[i];
                if (body == null)
                    continue;

                GameObject go = body.gameObject;
                if (go == null)
                    continue;

                if (!Type05PossessionRules.ShouldOutlineBody(
                        body.IsSpawned,
                        go.activeInHierarchy,
                        body._shown,
                        body.Index,
                        excludeBodyIndex,
                        body.State.Mode))
                {
                    continue;
                }

                rootsBuffer[written++] = go;
            }

            return written;
        }

        /// <summary>Shows or hides body index by the hide rule on this machine, when this machine has it.</summary>
        internal static void RefreshLocal(int index)
        {
            if (TryGet(index, out Type05Body body))
                body.Refresh();
        }

        /// <summary>
        /// Despawns, on the server, every body still spawned, then forgets them all; returns how many it despawned.
        /// The next round logs its pass radius again.
        /// </summary>
        internal static int DespawnAll()
        {
            int despawned = 0;
            for (int i = 0; i < Registry.Count; i++)
            {
                Type05Body body = Registry[i];
                if (body != null && body.IsServer && body.IsSpawned)
                {
                    body.DespawnOwn();
                    despawned++;
                }
            }

            Registry.Clear();
            _passRadiusLogged = false;
            return despawned;
        }

        /// <summary>The next spark looks the vanilla prefab up again, and warns again when it is missing.</summary>
        internal static void ForgetSpark()
        {
            _sparkPrefab = null;
            _sparkSearched = false;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer)
            {
                _index.Value = PendingIndex;
                if (Plugin.ModConfig != null)
                {
                    Type05BodyState initial = _state.Value.Value;
                    float configuredPlate = Plugin.ModConfig.PlateHealth.Value;
                    if (!initial.Plate.Equals(configuredPlate))
                    {
                        initial.Plate = configuredPlate;
                        _state.Value = new Type05BodyNetState { Value = initial };
                    }
                }
            }

            SetPassRadius();
            int index = _index.Value;
            if (index < 0)
            {
                Plugin.Log.LogWarning("[Type05] a dormant body spawned without an index; it is not registered.");
                return;
            }

            while (Registry.Count <= index)
                Registry.Add(null);
            Registry[index] = this;

            _renderers = GetComponentsInChildren<Renderer>(true);
            _colliders = GetComponentsInChildren<Collider>(true);
            _obstacles = GetComponentsInChildren<NavMeshObstacle>(true);
            _scanNode = GetComponentInChildren<ScanNodeProperties>(true);
            _scanCollider = _scanNode != null ? _scanNode.GetComponent<Collider>() : null;
            SyncBestiaryScanId();
            Transform plate = PrefabPrep.FindChildRecursive(transform, Plugin.PlateName);
            _plateRenderer = plate != null ? plate.GetComponent<Renderer>() : null;
            _animator = GetComponentInChildren<Animator>(true);
            _coat = new Type05BloodCoat(_renderers);
            _eyeEmissive = new Type05EyeEmissive(_renderers);
            _eyeEmissive.Apply(Type05LampRule.EmissiveOff);

            // A client's initial sync raises no change event, so the spawn value is applied here; a robot that spawned
            // on this machine first may already name this body.
            _state.OnValueChanged += OnStateChanged;
            Apply(State, true);
            Type05CctvBridge.OnBodySpawned(this);
        }

        public override void OnNetworkDespawn()
        {
            _state.OnValueChanged -= OnStateChanged;
            Type05CctvBridge.OnBodyDespawned(this);
            _coat?.Release();
            _coat = null;
            int index = _index.Value;
            if (index >= 0 && index < Registry.Count && Registry[index] == this)
                Registry[index] = null;
            // Anything else that removes a body on the server (another mod, a debug tool) takes it out of the rules.
            if (IsServer && !_ownDespawn && index >= 0 && NetworkManager != null && !NetworkManager.ShutdownInProgress)
                Type05Wake.OnBodyRemoved(index);
            base.OnNetworkDespawn();
        }

        // A destroy without a despawn (a scene unload) still gives the coat's composites back.
        public override void OnDestroy()
        {
            _coat?.Release();
            _coat = null;
            base.OnDestroy();
        }

        /// <summary>Despawns this body on the server for a reset, a failed placement or the mind's removal, which the rules already account for.</summary>
        internal void DespawnOwn()
        {
            _ownDespawn = true;
            NetworkObject.Despawn();
        }

        // Widens the carve, on this machine, until a path keeps the robot's agent off the Blocker: the NavMesh is baked
        // for a thinner agent than the robot, so a path's centre line must stay robot radius + Blocker radius from the
        // body's centre, of which the bake already keeps its own radius. Never narrower than authored; the prefab keeps
        // the authored radius, which the placement fits.
        private void SetPassRadius()
        {
            NavMeshObstacle obstacle = GetComponent<NavMeshObstacle>();
            if (obstacle == null)
                return;

            NavMeshBuildSettings bake = NavMesh.GetSettingsByID(Plugin.RobotAgentTypeId);
            bool known = bake.agentTypeID == Plugin.RobotAgentTypeId;
            float radius = known
                ? Mathf.Max(Plugin.BodyObstacleRadius, Plugin.RobotAgentRadius + Plugin.BodyBlockerRadius - bake.agentRadius)
                : Plugin.BodyObstacleRadius;
            obstacle.radius = radius / Plugin.HorizontalScale(obstacle.transform.lossyScale);
            if (_passRadiusLogged)
                return;

            _passRadiusLogged = true;
            if (known)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] dormant body pass radius {radius:F3} m (robot {Plugin.RobotAgentRadius:F3} + body {Plugin.BodyBlockerRadius:F3} - bake {bake.agentRadius:F3})"));
            else
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] dormant body pass radius {radius:F3} m, the authored one: the robot's agent type {Plugin.RobotAgentTypeId} has no NavMesh settings"));
        }

        /// <summary>
        /// Host: writes the body's state. Every machine, the host too (the change event fires on the writer), shows it
        /// from the change event, which moves the prop to a state's pose; a state equal to the last one writes nothing.
        /// </summary>
        internal void WriteState(in Type05BodyState state)
        {
            if (IsServer)
                _state.Value = new Type05BodyNetState { Value = state };
        }

        private void OnStateChanged(Type05BodyNetState previous, Type05BodyNetState current)
        {
            Apply(current.Value, false);
            Type05CctvBridge.OnBodyChanged(this);
        }

        // Shows a state on this machine: its pose, the hide rule, its blood coat, its clip on the clip clock, then the
        // chatter of a fresh power-down, which a spawn never plays. A body's coat only snaps.
        private void Apply(in Type05BodyState state, bool spawn)
        {
            if (state.HasPose)
                transform.SetPositionAndRotation(new Vector3(state.X, state.Y, state.Z), Quaternion.Euler(0f, state.Yaw, 0f));
            Refresh();
            if (_coat != null && (spawn || state.BloodLevel != _coat.Shown))
            {
                if (state.BloodLevel != _coat.Shown)
                    Plugin.Log.LogInfo($"[Type05] blood-body body={Index} level={state.BloodLevel} spawn={(spawn ? 1 : 0)}");
                _coat.Show(state.BloodLevel);
            }

            double now = ServerNow;
            Vector3 at = transform.position;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] body sync body {Index} (server time {now:F3}): mode {state.Mode}, gen {state.Generation}, pose ({at.x:F2}, {at.y:F2}, {at.z:F2}) yaw {transform.eulerAngles.y:F1}, plate {state.Plate:F2}, spawn {Type05AI.Flag(spawn)}"));
            Pose(state, now);
            if (spawn)
                _chatterGeneration = state.Generation;
            else if (state.Mode == Type05BodyMode.Resting && state.Generation != _chatterGeneration
                && now - state.ClipStart < Type05HandoverTuning.ChatterFresh)
                PlayChatter(state, now);
            enabled = Busy;
        }

        // Copies DawnLib's assigned creatureScanID from the robot prefab onto this dormant body's scan node so scanning
        // a dormant body unlocks the bestiary entry consistently with a held-dormant robot.
        private void SyncBestiaryScanId()
        {
            if (_scanNode == null || _scanNode.creatureScanID >= 0 || Plugin.Type05Prefab == null)
                return;

            ScanNodeProperties robotNode = Plugin.Type05Prefab.GetComponentInChildren<ScanNodeProperties>(true);
            if (robotNode != null && robotNode.creatureScanID >= 0)
                _scanNode.creatureScanID = robotNode.creatureScanID;
        }

        // The hide rule on this machine: hidden while the state is Active or a robot here names this body, else shown.
        private void Refresh()
        {
            Type05BodyState state = State;
            bool shown = state.Mode != Type05BodyMode.Active && !Type05AI.AnyNamesBody(Index);
            bool solid = shown && state.Mode != Type05BodyMode.Destroyed && state.Mode != Type05BodyMode.Shutdown;
            bool plate = shown && state.Plate > 0f;
            Type05ScanNodeStatus scanStatus = Type05ScanNodeRules.ForBody(state.Mode, shown);
            if (shown != _shown || solid != _solid || plate != _plateShown)
            {
                // Shown: every renderer (the plate's while the plate is above 0), standing colliders and NavMesh carve;
                // a shutdown or destroyed body disables its standing colliders/carve. Hidden: none of them.
                _shown = shown;
                _solid = solid;
                _plateShown = plate;
                for (int i = 0; i < _renderers.Length; i++)
                    _renderers[i].enabled = _renderers[i] == _plateRenderer ? plate : shown;
                for (int i = 0; i < _colliders.Length; i++)
                {
                    if (_colliders[i] == _scanCollider)
                        continue;
                    _colliders[i].enabled = solid;
                }
                for (int i = 0; i < _obstacles.Length; i++)
                    _obstacles[i].enabled = solid;
            }

            if (_scanNode != null)
            {
                if (!_scanApplied || _scanNode.subText != scanStatus.SubText)
                    _scanNode.subText = scanStatus.SubText;
                if (!_scanApplied || _scanNode.nodeType != scanStatus.NodeType)
                    _scanNode.nodeType = scanStatus.NodeType;
            }

            if (_scanCollider != null && (!_scanApplied || _scanCollider.enabled != scanStatus.Scannable))
                _scanCollider.enabled = scanStatus.Scannable;
            _scanApplied = true;
        }

        // The state's clip on the clip clock. A clip still playing is posed each frame; a finished one is posed once at its
        // end when the model shows anything else, and the animator then stays off, so a held pose costs nothing and a body
        // never posed keeps its baked sleep pose. As the robot's own animator, it rests at speed 0 and each request runs at
        // speed 1, evaluated with Update(0). Logs a run's start and end, and a single pose.
        private void Pose(in Type05BodyState state, double now)
        {
            Type05BodyPose pose = Type05HandoverRules.PoseFor(state.Mode, state.ClipStart, now, Plugin.ClipLengths);
            bool differs = pose.Clip != _posedClip || pose.Time != _posedTime;
            if (differs && _animator != null)
            {
                _animator.enabled = true;
                _animator.speed = 1f;
                _animator.PlayInFixedTime(Type05AI.ClipStates[(int)pose.Clip], 0, pose.Time);
                _animator.Update(0f);
                _animator.speed = 0f;
                _posedClip = pose.Clip;
                _posedTime = pose.Time;
            }

            bool logged = pose.Running != _posing || (!pose.Running && differs);
            _posing = pose.Running;
            if (!_posing && _animator != null)
                _animator.enabled = false;
            if (logged)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] body pose body {Index} (server time {now:F3}): mode {state.Mode}, clip {Type05ClipPlan.StateName(pose.Clip)}, elapsed {Math.Max(0.0, now - state.ClipStart):F3}, sample {pose.Time:F3}, running {Type05AI.Flag(pose.Running)}"));
        }

        // Every machine, enabled only while the state's clip plays or the chatter sounds.
        private void Update()
        {
            double now = ServerNow;
            if (_posing)
                Pose(State, now);
            if (_chatter != null)
            {
                if (!_chatter.Routed)
                    _chatter.Route(null, null);
                _chatter.Tick(now, Type05AudioPlayer.ListenerPosition());
            }

            enabled = Busy;
        }

        // Every machine: the power-down chatter at the body's head from the clip start, its leaves chosen by the generation
        // so every machine plays the same ones; the player is made at the first chatter.
        private void PlayChatter(in Type05BodyState state, double now)
        {
            _chatterGeneration = state.Generation;
            Type05CueCatalogue catalogue = Type05AudioAssets.Catalogue;
            if (catalogue == null || !catalogue.TryFindCue(ChatterCueName, out int cue))
                return;

            if (_chatter == null)
            {
                Transform head = PrefabPrep.FindChildRecursive(transform, "Head");
                _chatter = new Type05AudioPlayer(head != null ? head : transform, catalogue, Type05AudioAssets.Clips,
                    catalogue.MaxLeaves(cue), catalogue.MaxDistance(cue));
            }

            int leaf = DecodeChatter(catalogue, cue, state.Generation);
            if (!_chatter.Accept((ulong)state.Generation + 1, cue, state.ClipStart, Type05HandoverTuning.ChatterVolume, 1f,
                    Type05CueGroup.PowerState, _chatterBuffer, _chatterLeaves.Count, out string reject))
                Plugin.Log.LogWarning($"[Type05] body chatter body {Index}: refused ({reject})");
            else if (IsServer)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] body chatter body {Index} (server time {now:F3}): gen {state.Generation}, leaf {leaf}"));
        }

        // Fills the shared chatter buffer with one play of cue for generation: each Random node takes its weighted children
        // in turn by generation, and the decode's seed comes from it too. Returns the first node's pick, or -1 without one.
        private static int DecodeChatter(Type05CueCatalogue catalogue, int cue, int generation)
        {
            int randoms = catalogue.RandomCount(cue);
            if (_chatterPicks == null || _chatterPicks.Length < randoms)
                _chatterPicks = new int[randoms];
            if (_chatterLeaves == null)
            {
                int leaves = catalogue.MaxLeaves(cue);
                _chatterLeaves = new List<Type05CueLeafChoice>(leaves);
                _chatterBuffer = new Type05CueLeafChoice[leaves];
            }

            for (int node = 0; node < randoms; node++)
            {
                int children = catalogue.RandomChildCount(cue, node);
                int weighted = 0;
                for (int child = 0; child < children; child++)
                {
                    if (catalogue.RandomWeight(cue, node, child) > 0.0)
                        weighted++;
                }

                int turn = weighted > 0 ? generation % weighted : -1;
                int pick = -1;
                for (int child = 0; child < children && pick < 0 && turn >= 0; child++)
                {
                    if (catalogue.RandomWeight(cue, node, child) > 0.0 && turn-- == 0)
                        pick = child;
                }

                _chatterPicks[node] = pick;
            }

            _chatterLeaves.Clear();
            catalogue.Decode(cue, _chatterPicks, (ushort)(1 + generation % ushort.MaxValue), _chatterLeaves);
            _chatterLeaves.CopyTo(_chatterBuffer);
            return randoms > 0 ? _chatterPicks[0] : -1;
        }

        /// <summary>A melee hit on this machine: spark here, then report it to the host.</summary>
        internal void OnHit(PlayerControllerB playerWhoHit)
        {
            if (!_solid || !IsSpawned)
                return;

            Vector3 point = HitPoint(playerWhoHit);
            PlaySpark(point);
            ImpactServerRpc(point);
        }

        // Host: the verdict on a reported hit (Type05HandoverRules.ImpactAccepted). A relayed hit sparks on every other
        // machine; an admitted one is heard by the awake robot, without the sender, which only this line names. Rejected
        // hits are logged at most once a second per body.
        [ServerRpc(RequireOwnership = false)]
        private void ImpactServerRpc(Vector3 point, ServerRpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            PlayerControllerB player = SenderPlayer(sender);
            Type05AI mind = Type05Wake.Mind;
            double now = Time.timeAsDouble;
            Type05Point centre = Type05AI.ToPoint(HitBox != null ? HitBox.transform.TransformPoint(HitBox.center) : transform.position);
            Type05BodyImpact verdict = Type05HandoverRules.ImpactAccepted(player != null, Type05AI.ToPoint(point), centre,
                player != null ? Type05AI.ToPoint(player.transform.position) : centre, now - _relayAt,
                mind != null && mind.FirstWakeDone, _shown, State.Mode == Type05BodyMode.Destroyed);
            if (Type05HandoverRules.ImpactRelays(verdict))
            {
                _relayAt = now;
                SparkClientRpc(point, sender);
            }

            bool admitted = verdict == Type05BodyImpact.Ok;
            if (admitted)
                mind.HearBodyImpact(point);
            else if (now - _impactLineAt < ImpactLineSeconds)
                return;
            else
                _impactLineAt = now;

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] body impact body {Index} at {now:F3}: sender {sender}, point ({point.x:F2}, {point.y:F2}, {point.z:F2}), admitted {Type05AI.Flag(admitted)}, reason {Type05HandoverRules.ImpactText(verdict)}"));
        }

        // The controlled, living player the sender plays, or null.
        private static PlayerControllerB SenderPlayer(ulong sender)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || !round.ClientPlayerList.TryGetValue(sender, out int slot) || (uint)slot >= (uint)round.allPlayerScripts.Length)
                return null;

            PlayerControllerB player = round.allPlayerScripts[slot];
            return player != null && player.actualClientId == sender && player.isPlayerControlled && !player.isPlayerDead ? player : null;
        }

        [ClientRpc]
        private void SparkClientRpc(Vector3 point, ulong senderClientId)
        {
            // The hitter already sparked locally.
            if (NetworkManager.LocalClientId == senderClientId)
                return;

            PlaySpark(point);
        }

        // The point of the hit trigger nearest the hitter's eyes; without a hitter, the trigger's centre.
        private Vector3 HitPoint(PlayerControllerB playerWhoHit)
        {
            if (HitBox == null)
                return transform.position;
            if (playerWhoHit != null && playerWhoHit.gameplayCamera != null)
                return HitBox.ClosestPoint(playerWhoHit.gameplayCamera.transform.position);
            return HitBox.bounds.center;
        }

        /// <summary>
        /// Vanilla's spark (the apparatus pulled from its machine) at point with its sound off, under parent when given;
        /// it removes itself after 3 s.
        /// </summary>
        internal static void PlaySpark(Vector3 point, Transform parent = null)
        {
            GameObject prefab = SparkPrefab();
            if (prefab == null)
                return;

            GameObject spark = Instantiate(prefab, point, Quaternion.identity, parent);
            AudioSource[] sources = spark.GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
                sources[i].enabled = false;
            spark.SetActive(true);
            Destroy(spark, SparkLifetimeSeconds);
        }

        private static GameObject SparkPrefab()
        {
            if (_sparkPrefab != null || _sparkSearched)
                return _sparkPrefab;

            StartOfRound round = StartOfRound.Instance;
            if (round == null || round.allItemsList == null || round.allItemsList.itemsList == null)
                return null;

            _sparkSearched = true;
            List<Item> items = round.allItemsList.itemsList;
            for (int i = 0; i < items.Count; i++)
            {
                Item item = items[i];
                LungProp lung = item != null && item.spawnPrefab != null ? item.spawnPrefab.GetComponent<LungProp>() : null;
                if (lung != null && lung.sparkParticle != null)
                {
                    _sparkPrefab = lung.sparkParticle;
                    return _sparkPrefab;
                }
            }

            Plugin.Log.LogWarning("[Type05] no vanilla spark (LungProp.sparkParticle) in the item list; no spark shows.");
            return null;
        }
    }
}
