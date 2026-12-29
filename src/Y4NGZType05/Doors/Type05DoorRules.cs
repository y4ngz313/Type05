using System;

namespace Y4NGZType05
{
    /// <summary>What the host knows when it weighs a seal; every input is host-side.</summary>
    internal struct Type05SealFacts
    {
        public bool DoorsOn;
        public bool SealingOn;
        public bool TacticsOn;

        /// <summary>The robot is up and running (not dormant, shut down or dead).</summary>
        public bool Operational;

        public bool OperationActive;
        public bool TrapActive;
        public bool CatchBusy;
        public Type05SensePhase Sense;

        /// <summary>The search memory holds an actual sighting.</summary>
        public bool HasSighting;

        /// <summary>The sighting's holder still stands in its slot, controlled and alive.</summary>
        public bool SightingTargetValid;

        /// <summary>Seconds since the sighting.</summary>
        public double SightingAge;
    }

    /// <summary>The state of a door's record in the ledger.</summary>
    internal enum Type05DoorStatus : byte
    {
        None = 0,
        Welded = 1,
        Cut = 2,
    }

    /// <summary>What one machine does for one door when it reconciles the ledger.</summary>
    internal enum Type05DoorApply : byte
    {
        None,
        ApplyWeld,
        UpdateIntegrity,
        ReleaseWeld,
        ApplyCut,
        ReleaseAndApplyCut,
    }

    /// <summary>What the door wait asks of its caller.</summary>
    internal enum Type05DoorWaitStep : byte
    {
        Wait,
        Retry,
        Opened,
        Timeout,
    }

    /// <summary>Something that happens to the robot or the world that door work answers.</summary>
    internal enum Type05DoorEvent : byte
    {
        Hurt,
        Stun,
        Shutdown,
        Reboot,
        FinalDeath,
        Despawn,
        RoundEnd,
        LeafRemoved,
        SealingOff,
        DoorsOff,
        CatchBusy,
        Handover,
    }

    /// <summary>What door work does about a <see cref="Type05DoorEvent"/>.</summary>
    [Flags]
    internal enum Type05DoorEffect : byte
    {
        None = 0,

        /// <summary>The running operation ends and commits nothing.</summary>
        CancelOperation = 1,

        /// <summary>Every weld this robot made is released.</summary>
        ReleaseWelds = 2,

        /// <summary>The trap ends.</summary>
        ClearTrap = 4,

        /// <summary>The whole ledger goes, cut records included.</summary>
        ClearLedger = 8,

        /// <summary>The robot's record of the doors players broke (the seal grace) is forgotten.</summary>
        ClearGrace = 16,

        /// <summary>The wait at a closed door ends.</summary>
        EndWait = 32,
    }

    /// <summary>
    /// The door work's pure rules: when a seal is allowed and whether its geometry holds, the press rules, the trap, the
    /// search pause, the closed-door wait, when a seal's close has settled, what an event cancels, which unfinished seals
    /// count as retries and what a machine does for a ledger record. Distances are metres and times seconds; it reads no
    /// clock and keeps no world state.
    /// </summary>
    internal static class Type05DoorRules
    {
        /// <summary>
        /// Why a seal is not allowed, or null when it is, in this order: "doors-off", "sealing-off", "tactics-off",
        /// "offline", "operation" (door work already runs), "trap" (a trap is live), "catch", "sense" (neither hunting
        /// nor searching), "no-real-sight", "target-invalid" and "stale-sight" (older than SealSightMaxAge; exactly
        /// that old is allowed).
        /// </summary>
        public static string SealRefusal(in Type05SealFacts facts)
        {
            if (!facts.DoorsOn)
                return "doors-off";
            if (!facts.SealingOn)
                return "sealing-off";
            if (!facts.TacticsOn)
                return "tactics-off";
            if (!facts.Operational)
                return "offline";
            if (facts.OperationActive)
                return "operation";
            if (facts.TrapActive)
                return "trap";
            if (facts.CatchBusy)
                return "catch";
            if (facts.Sense != Type05SensePhase.Hunting && facts.Sense != Type05SensePhase.Searching)
                return "sense";
            if (!facts.HasSighting)
                return "no-real-sight";
            if (!facts.SightingTargetValid)
                return "target-invalid";
            return facts.SightingAge <= Type05DoorTuning.SealSightMaxAge ? null : "stale-sight";
        }

        /// <summary>How deep inside the room, from the door plane, the robot must stand for a seal: RobotPlaneMin, or its radius plus half the door's thickness plus EntryClearance when that is more.</summary>
        public static float RequiredDepth(float robotRadius, float halfThickness) =>
            MathF.Max(Type05DoorTuning.RobotPlaneMin, robotRadius + halfThickness + Type05DoorTuning.EntryClearance);

        /// <summary>
        /// Whether a seal's geometry holds, as null or a reason. Depths are flat distances from the door's centre along
        /// roomNormal (unit, flat, into the room). "observation-outside": the observation is on the far side of the door
        /// plane. "observation-near-plane": it is on the room side but not strictly farther than ObservationPlaneMin.
        /// "robot-not-inside": the robot is not yet RequiredDepth inside; exactly that deep is inside.
        /// </summary>
        public static string SealGeometry(Type05Point centre, Type05Point roomNormal, Type05Point robot, Type05Point observed,
            float robotRadius, float halfThickness)
        {
            float observedDepth = Depth(centre, roomNormal, observed);
            if (observedDepth < 0f)
                return "observation-outside";
            if (!(observedDepth > Type05DoorTuning.ObservationPlaneMin))
                return "observation-near-plane";
            return Depth(centre, roomNormal, robot) >= RequiredDepth(robotRadius, halfThickness) ? null : "robot-not-inside";
        }

        /// <summary>
        /// Fills into with the indexes of up to SealCandidates eligible centres strictly nearer the robot than
        /// SealRadius, nearest first (the lower index first on a tie), and returns how many. Only the first count
        /// centres and eligible entries are read; into holds at least SealCandidates entries.
        /// </summary>
        public static int NearestCandidates(Type05Point robot, Type05Point[] centres, bool[] eligible, int count, int[] into)
        {
            int found = 0;
            float nearest = 0f;
            float next = 0f;
            for (int i = 0; i < count; i++)
            {
                if (!eligible[i])
                    continue;
                float distance = Type05Point.Distance(robot, centres[i]);
                if (!(distance < Type05DoorTuning.SealRadius))
                    continue;
                if (found == 0)
                {
                    into[0] = i;
                    nearest = distance;
                    found = 1;
                }
                else if (distance < nearest)
                {
                    into[1] = into[0];
                    next = nearest;
                    into[0] = i;
                    nearest = distance;
                    found = 2;
                }
                else if (found == 1)
                {
                    into[1] = i;
                    next = distance;
                    found = 2;
                }
                else if (distance < next)
                {
                    into[1] = i;
                    next = distance;
                }
            }

            return found;
        }

        /// <summary>
        /// The door nearest the partial path's end, by flat distance, among the first count centres whose cuttable
        /// entry is true, when it lies within RouteDoorReach of the end; else -1.
        /// </summary>
        public static int PickRouteDoor(Type05Point pathEnd, Type05Point[] centres, bool[] cuttable, int count)
        {
            int best = -1;
            float bestDistance = 0f;
            for (int i = 0; i < count; i++)
            {
                if (!cuttable[i])
                    continue;
                float distance = Type05Point.PlanarDistance(pathEnd, centres[i]);
                if (distance <= Type05DoorTuning.RouteDoorReach && (best < 0 || distance < bestDistance))
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return best;
        }

        /// <summary>The configured work seconds, held to WorkSecondsMin to WorkSecondsMax.</summary>
        public static double ClampWorkSeconds(double configured) =>
            Math.Clamp(configured, Type05DoorTuning.WorkSecondsMin, Type05DoorTuning.WorkSecondsMax);

        /// <summary>
        /// The unweld clip's time elapsed seconds into a work of duration seconds, for a clip nativeLength long: with
        /// progress p (0 to 1, 1 once the duration is 0 or less) a seal plays it reversed, (1 - p) of the length, and a
        /// cut plays it forward, p of the length; no operation shows its first frame.
        /// </summary>
        public static double UnweldClipTime(double elapsed, double duration, double nativeLength, Type05DoorMode mode)
        {
            double progress = duration > 0.0 ? Math.Clamp(elapsed / duration, 0.0, 1.0) : 1.0;
            switch (mode)
            {
                case Type05DoorMode.Seal:
                    return (1.0 - progress) * nativeLength;
                case Type05DoorMode.Cut:
                    return progress * nativeLength;
                default:
                    return 0.0;
            }
        }

        /// <summary>When the weld cue starts: CueLead before the work ends, never before it begins.</summary>
        public static double WeldCueAt(double workStart, double duration) =>
            workStart + Math.Max(0.0, duration - Type05DoorTuning.CueLead);

        /// <summary>The weld's integrity after a press: PressDamage less, never below 0.</summary>
        public static int PressedIntegrity(int integrity) => Math.Max(0, integrity - Type05DoorTuning.PressDamage);

        /// <summary>How many presses break a weld of maxIntegrity.</summary>
        public static int PressesToBreak(int maxIntegrity) =>
            maxIntegrity <= 0 ? 0 : (maxIntegrity + Type05DoorTuning.PressDamage - 1) / Type05DoorTuning.PressDamage;

        /// <summary>The configured integrity, held to WeldIntegrityMin to WeldIntegrityMax.</summary>
        public static int ClampIntegrity(int configured) =>
            Math.Clamp(configured, Type05DoorTuning.WeldIntegrityMin, Type05DoorTuning.WeldIntegrityMax);

        /// <summary>
        /// Why a press on a weld is refused, or null when it is accepted (and then counted against the player's
        /// cooldown), in this order: "no-weld", "stale-weld", "round", "sender", "dead", "captive", "reach" (beyond
        /// PressReach plus PressReachSlack; exactly that far is allowed), "line" and "cooldown". A refused press leaves the cooldown alone.
        /// </summary>
        public static string PressRefusal(in Type05PressFacts facts, Type05PressClock clock, int slot, double now)
        {
            if (!facts.WeldPresent)
                return "no-weld";
            if (!facts.WeldIdMatches)
                return "stale-weld";
            if (!facts.RoundMatches)
                return "round";
            if (!facts.SenderOwnsPlayer)
                return "sender";
            if (!facts.PlayerAlive)
                return "dead";
            if (facts.Captive)
                return "captive";
            if (!(facts.ReachDistance <= Type05DoorTuning.PressReach + Type05DoorTuning.PressReachSlack))
                return "reach";
            if (!facts.LineClear)
                return "line";
            return clock.Admit(slot, now) ? null : "cooldown";
        }

        /// <summary>
        /// What door work does about doorEvent while an operation of activeMode runs (None when none runs). Hurt, Stun,
        /// Shutdown, LeafRemoved and CatchBusy cancel the operation; Reboot does nothing (a reboot resumes no operation);
        /// SealingOff cancels a seal only; DoorsOff cancels the operation and ends the trap; FinalDeath cancels, releases
        /// the welds, ends the trap and clears the grace record, keeping the cut records; Despawn and RoundEnd also clear
        /// the whole ledger. Handover only ends the closed-door wait (its trigger contact belongs to the old place): the
        /// operation, the welds, the trap and the grace record stay.
        /// </summary>
        public static Type05DoorEffect Effect(Type05DoorEvent doorEvent, Type05DoorMode activeMode)
        {
            bool active = activeMode != Type05DoorMode.None;
            Type05DoorEffect cancel = active ? Type05DoorEffect.CancelOperation : Type05DoorEffect.None;
            switch (doorEvent)
            {
                case Type05DoorEvent.Hurt:
                case Type05DoorEvent.Stun:
                case Type05DoorEvent.Shutdown:
                case Type05DoorEvent.LeafRemoved:
                case Type05DoorEvent.CatchBusy:
                    return cancel;
                case Type05DoorEvent.Reboot:
                    return Type05DoorEffect.None;
                case Type05DoorEvent.FinalDeath:
                    return cancel | Type05DoorEffect.ReleaseWelds | Type05DoorEffect.ClearTrap | Type05DoorEffect.ClearGrace;
                case Type05DoorEvent.Despawn:
                case Type05DoorEvent.RoundEnd:
                    return cancel | Type05DoorEffect.ReleaseWelds | Type05DoorEffect.ClearTrap | Type05DoorEffect.ClearGrace | Type05DoorEffect.ClearLedger;
                case Type05DoorEvent.Handover:
                    return Type05DoorEffect.EndWait;
                case Type05DoorEvent.SealingOff:
                    return activeMode == Type05DoorMode.Seal ? Type05DoorEffect.CancelOperation : Type05DoorEffect.None;
                case Type05DoorEvent.DoorsOff:
                    return cancel | Type05DoorEffect.ClearTrap;
                default:
                    return Type05DoorEffect.None;
            }
        }

        /// <summary>
        /// Why a seal candidate door is held off, or null, in this order: "grace" (players broke its weld under
        /// SealBreakGrace ago; exactly that long ago is allowed), "retry-wait" (an unfinished seal's backoff) or
        /// "refused-recently" (the refusal memory). A later check runs only when the earlier ones pass, and a hold here
        /// changes none of the three memories: only a failed seal feeds the retry and the refusals.
        /// </summary>
        public static string SealDoorHold(Type05DoorGrace grace, in Type05SealRetry retry, Type05SealRefusals refusals,
            ulong door, Type05Point observation, Type05Point robot, double now)
        {
            if (grace.Refuses(door, now))
                return "grace";
            if (retry.Waiting(door, now))
                return "retry-wait";
            return refusals.Blocked((int)door, observation, robot, now) ? "refused-recently" : null;
        }

        /// <summary>
        /// Where a seal's close stands once the door reads shut, shutSeconds ago: "settled" when it has read shut since
        /// an earlier frame and its leaf is present and still; "timeout" when it has read shut more than CloseSettleLimit
        /// seconds (exactly that long still waits); else null, waiting for a leaf the close set moving.
        /// </summary>
        public static string CloseSettle(bool leafPresent, bool leafMoving, double shutSeconds)
        {
            if (shutSeconds > 0.0 && leafPresent && !leafMoving)
                return "settled";
            return shutSeconds > Type05DoorTuning.CloseSettleLimit ? "timeout" : null;
        }

        /// <summary>A seal that ends unfinished for reason counts against its door's retries: "leaf-removed", "door-opened" or "deadline".</summary>
        public static bool CountsAsSealRetry(string reason) =>
            reason == "leaf-removed" || reason == "door-opened" || reason == "deadline";

        /// <summary>
        /// The work's end commits: a cut always, a seal only while every leaf reads present. A seal whose leaf reads
        /// absent when its work is done holds until the leaf reads present again or its absence or the Work deadline
        /// cancels it.
        /// </summary>
        public static bool WorkCommits(Type05DoorMode mode, bool leafPresent) => mode != Type05DoorMode.Seal || leafPresent;

        /// <summary>
        /// What one machine does for one door. desired is the ledger's record (None for no record) with its weld id and
        /// integrity; applied is the weld hold this machine has on the door (Welded, or None for none) with its weld id
        /// and integrity; cutApplied says this machine already applied the cut of desiredWeldId. A door with no leaf gets
        /// nothing applied, only a held weld released. A hold of another weld id is released first: the caller
        /// reconciles again after it applies anything but None.
        /// </summary>
        public static Type05DoorApply Reconcile(Type05DoorStatus desired, int desiredWeldId, int desiredIntegrity,
            Type05DoorStatus applied, int appliedWeldId, int appliedIntegrity, bool cutApplied, bool leafPresent)
        {
            bool held = applied == Type05DoorStatus.Welded;
            if (desired == Type05DoorStatus.None || !leafPresent)
                return held ? Type05DoorApply.ReleaseWeld : Type05DoorApply.None;

            if (desired == Type05DoorStatus.Welded)
            {
                if (!held)
                    return Type05DoorApply.ApplyWeld;
                if (appliedWeldId != desiredWeldId)
                    return Type05DoorApply.ReleaseWeld;
                return appliedIntegrity != desiredIntegrity ? Type05DoorApply.UpdateIntegrity : Type05DoorApply.None;
            }

            if (held)
                return cutApplied ? Type05DoorApply.ReleaseWeld : Type05DoorApply.ReleaseAndApplyCut;
            return cutApplied ? Type05DoorApply.None : Type05DoorApply.ApplyCut;
        }

        // The signed flat distance of point from centre along the flat normal.
        private static float Depth(Type05Point centre, Type05Point normal, Type05Point point) =>
            (point.X - centre.X) * normal.X + (point.Z - centre.Z) * normal.Z;
    }

    /// <summary>What the host knows about one press on a weld.</summary>
    internal struct Type05PressFacts
    {
        /// <summary>The ledger holds a Welded record for the door.</summary>
        public bool WeldPresent;

        /// <summary>The press names the record's weld id.</summary>
        public bool WeldIdMatches;

        /// <summary>The press names the current round and the ship has landed.</summary>
        public bool RoundMatches;

        /// <summary>The sender is the client that owns the pressing player.</summary>
        public bool SenderOwnsPlayer;

        /// <summary>The player is controlled and alive.</summary>
        public bool PlayerAlive;

        /// <summary>The player is on a ladder, in a special animation or this robot's catch victim.</summary>
        public bool Captive;

        /// <summary>Metres from the player's eye to the nearest point of the weld.</summary>
        public float ReachDistance;

        /// <summary>Nothing but the door's own colliders lies between the eye and that point.</summary>
        public bool LineClear;
    }

    /// <summary>Each player slot's last accepted press, so presses come at least PressCooldown apart.</summary>
    internal sealed class Type05PressClock
    {
        private readonly double[] _last = new double[Type05SearchTuning.PlayerSlots];

        public Type05PressClock()
        {
            Clear();
        }

        /// <summary>
        /// Accepts a press of slot at now and counts it, unless the slot's last accepted press was under PressCooldown
        /// earlier (exactly that earlier is accepted); a refused press changes nothing. A slot out of range is refused.
        /// </summary>
        public bool Admit(int slot, double now)
        {
            if ((uint)slot >= (uint)_last.Length || now < _last[slot] + Type05DoorTuning.PressCooldown)
                return false;
            _last[slot] = now;
            return true;
        }

        /// <summary>The slot's last press is forgotten.</summary>
        public void Forget(int slot)
        {
            if ((uint)slot < (uint)_last.Length)
                _last[slot] = double.NegativeInfinity;
        }

        /// <summary>Every slot's last press is forgotten.</summary>
        public void Clear()
        {
            Array.Fill(_last, double.NegativeInfinity);
        }
    }

    /// <summary>
    /// The memory of refused seals: a refusal blocks the same door, observation cell and robot cell for RefusalBlock
    /// seconds, and the whole memory is dropped RefusalReset seconds after it last started. A cell is RefusalCell
    /// wide: the observation's in all three axes, the robot's flat.
    /// </summary>
    internal sealed class Type05SealRefusals
    {
        private const int Capacity = 32;

        private struct Entry
        {
            public int Group;
            public int ObsX;
            public int ObsY;
            public int ObsZ;
            public int RobotX;
            public int RobotZ;
            public double Until;
        }

        private readonly Entry[] _entries = new Entry[Capacity];
        private int _count;
        private int _next;
        private bool _started;
        private double _epochStart;

        /// <summary>The same door, observation cell and robot cell were refused under RefusalBlock seconds ago.</summary>
        public bool Blocked(int group, Type05Point observation, Type05Point robot, double now)
        {
            Roll(now);
            Entry key = Key(group, observation, robot);
            for (int i = 0; i < _count; i++)
            {
                Entry entry = _entries[i];
                if (entry.Group == key.Group && entry.ObsX == key.ObsX && entry.ObsY == key.ObsY && entry.ObsZ == key.ObsZ
                    && entry.RobotX == key.RobotX && entry.RobotZ == key.RobotZ && now < entry.Until)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Remembers a refusal at now; the oldest entry goes when the memory is full.</summary>
        public void Refuse(int group, Type05Point observation, Type05Point robot, double now)
        {
            Roll(now);
            Entry entry = Key(group, observation, robot);
            entry.Until = now + Type05DoorTuning.RefusalBlock;
            _entries[_next] = entry;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity)
                _count++;
        }

        /// <summary>Every refusal is forgotten.</summary>
        public void Clear()
        {
            _count = 0;
            _next = 0;
            _started = false;
        }

        private void Roll(double now)
        {
            if (!_started)
            {
                _started = true;
                _epochStart = now;
            }
            else if (now - _epochStart >= Type05DoorTuning.RefusalReset)
            {
                _count = 0;
                _next = 0;
                _epochStart = now;
            }
        }

        private static Entry Key(int group, Type05Point observation, Type05Point robot) => new Entry
        {
            Group = group,
            ObsX = Cell(observation.X),
            ObsY = Cell(observation.Y),
            ObsZ = Cell(observation.Z),
            RobotX = Cell(robot.X),
            RobotZ = Cell(robot.Z),
        };

        private static int Cell(float value) => (int)MathF.Floor(value / Type05DoorTuning.RefusalCell);
    }

    /// <summary>
    /// An operation's readings of its door's leaf. A seal's leaf is gone once it has read absent for LeafGoneHold seconds
    /// without a break (exactly that long is gone), and a reading of present ends the absence: a moving leaf whose
    /// animation switches its colliders off for a moment is never gone. A cut's leaf is gone at its first absent reading.
    /// </summary>
    internal struct Type05LeafWatch
    {
        private bool _absent;
        private double _since;

        /// <summary>Takes the reading of an operation of mode at now; true when the leaf is gone.</summary>
        public bool Gone(Type05DoorMode mode, bool present, double now)
        {
            if (mode != Type05DoorMode.Seal)
                return !present;

            if (present)
            {
                _absent = false;
                return false;
            }

            if (!_absent)
            {
                _absent = true;
                _since = now;
            }

            return now - _since >= Type05DoorTuning.LeafGoneHold;
        }

        public void Clear() => this = default;
    }

    /// <summary>
    /// The retries of a door's seal: a seal that ends unfinished holds its door off for SealRetryBackoff seconds, and the
    /// SealRetryAttempts-th in a row on that door refuses it instead, after which the count starts over. An operation,
    /// seal or cut, that begins on another door starts the count over; a committed seal clears it.
    /// </summary>
    internal struct Type05SealRetry
    {
        public ulong Door { get; private set; }

        /// <summary>The unfinished seals in a row on Door.</summary>
        public int Attempts { get; private set; }

        /// <summary>When Door may be sealed again: the backoff's end, or the refusal's when the last failure refused it.</summary>
        public double Next { get; private set; }

        /// <summary>An operation, seal or cut, begins on door: the count starts over unless it is the count's door.</summary>
        public void Begin(ulong door)
        {
            if (door != Door)
                this = default;
        }

        /// <summary>A seal of door ended unfinished at now: true when that refuses the door, false when it holds off until Next.</summary>
        public bool Fail(ulong door, double now)
        {
            if (door != Door || Attempts >= Type05DoorTuning.SealRetryAttempts)
            {
                Door = door;
                Attempts = 0;
            }

            Attempts++;
            bool refused = Attempts >= Type05DoorTuning.SealRetryAttempts;
            Next = now + (refused ? Type05DoorTuning.RefusalBlock : Type05DoorTuning.SealRetryBackoff);
            return refused;
        }

        /// <summary>A seal of door is held off at now: it ended unfinished there short of a refusal and Next has not come.</summary>
        public readonly bool Waiting(ulong door, double now) =>
            door == Door && Attempts > 0 && Attempts < Type05DoorTuning.SealRetryAttempts && now < Next;

        public void Clear() => this = default;
    }

    /// <summary>
    /// The doors players broke the weld of, by primary door id: a door whose weld broke at breakAt is not sealed again
    /// until SealBreakGrace seconds later (exactly then it is allowed). It holds at most Capacity doors, and a full
    /// record gives the oldest break's place to a new door; the same door's later break replaces its own.
    /// </summary>
    internal sealed class Type05DoorGrace
    {
        private const int Capacity = 16;

        private readonly ulong[] _door = new ulong[Capacity];
        private readonly double[] _breakAt = new double[Capacity];
        private int _count;

        /// <summary>The weld on door was broken by players at now.</summary>
        public void RecordBreak(ulong door, double now)
        {
            int slot = IndexOf(door);
            if (slot < 0)
            {
                if (_count < Capacity)
                {
                    slot = _count++;
                }
                else
                {
                    slot = 0;
                    for (int i = 1; i < Capacity; i++)
                    {
                        if (_breakAt[i] < _breakAt[slot])
                            slot = i;
                    }
                }
            }

            _door[slot] = door;
            _breakAt[slot] = now;
        }

        /// <summary>A seal on door at now is refused: its weld broke less than SealBreakGrace seconds ago.</summary>
        public bool Refuses(ulong door, double now)
        {
            int slot = IndexOf(door);
            return slot >= 0 && now < _breakAt[slot] + Type05DoorTuning.SealBreakGrace;
        }

        /// <summary>The seconds of door's grace left at now; 0 when it has none.</summary>
        public double SecondsLeft(ulong door, double now)
        {
            int slot = IndexOf(door);
            return slot >= 0 ? Math.Max(0.0, _breakAt[slot] + Type05DoorTuning.SealBreakGrace - now) : 0.0;
        }

        /// <summary>Every break is forgotten.</summary>
        public void Clear()
        {
            _count = 0;
        }

        private int IndexOf(ulong door)
        {
            for (int i = 0; i < _count; i++)
            {
                if (_door[i] == door)
                    return i;
            }

            return -1;
        }
    }

    /// <summary>
    /// The trap a finished weld sets: the robot cuts the door open when it expires. It expires TrapHold seconds after
    /// the weld completes, and each look at the trapped player that is under TrapSightRefresh seconds old restarts the
    /// hold; a target that is gone makes it due at once. Noise never refreshes it.
    /// </summary>
    internal struct Type05Trap
    {
        public bool Active;

        /// <summary>The welded door's primary network object id.</summary>
        public ulong Door;

        /// <summary>The trapped player's slot and actual client id.</summary>
        public int Slot;
        public ulong Client;

        public double Expires;

        /// <summary>The trap starts on door for the player at slot and client when the weld completed at completedAt.</summary>
        public void Begin(ulong door, int slot, ulong client, double completedAt)
        {
            Active = true;
            Door = door;
            Slot = slot;
            Client = client;
            Expires = completedAt + Type05DoorTuning.TrapHold;
        }

        /// <summary>The trap ends.</summary>
        public void Clear()
        {
            this = default;
        }

        /// <summary>
        /// The trap is due at now. While the target is valid and the robot's last real sighting is of it, less than
        /// TrapSightRefresh old, the hold restarts at now; an invalid target is due at once; due once now reaches the expiry.
        /// </summary>
        public bool Due(double now, bool targetValid, bool sightingIsTarget, double sightingTime)
        {
            if (!Active)
                return false;
            if (!targetValid)
                return true;
            if (sightingIsTarget && now - sightingTime < Type05DoorTuning.TrapSightRefresh)
                Expires = now + Type05DoorTuning.TrapHold;
            return now >= Expires;
        }
    }

    /// <summary>
    /// What door work gives back to a search it paused. Each search resets it to its work seconds plus SearchPauseExtra,
    /// which the pauses of that search use up between them: a pause captures the search's end, and when it releases with
    /// that end unchanged the search's end moves by the paused time, at most what is left.
    /// </summary>
    internal struct Type05SearchPause
    {
        private double _allowance;
        private bool _captured;
        private double _until;
        private double _start;

        /// <summary>A new search: the allowance is workSeconds plus SearchPauseExtra and nothing is captured.</summary>
        public void Reset(double workSeconds)
        {
            _allowance = workSeconds + Type05DoorTuning.SearchPauseExtra;
            _captured = false;
        }

        /// <summary>A pause begins at now on a search that ends at until.</summary>
        public void Capture(double until, double now)
        {
            _captured = true;
            _until = until;
            _start = now;
        }

        /// <summary>
        /// The pause ends at now on a search that now ends at currentUntil: the seconds to extend it by, which the
        /// allowance loses. 0 when nothing was captured or the end changed meanwhile.
        /// </summary>
        public double Release(double currentUntil, double now)
        {
            if (!_captured)
                return 0.0;
            _captured = false;
            if (currentUntil != _until)
                return 0.0;
            double extension = Math.Clamp(now - _start, 0.0, Math.Max(0.0, _allowance));
            _allowance -= extension;
            return extension;
        }
    }

    /// <summary>
    /// The wait at a closed door that is in the way: the door is retried at most each DoorRetryInterval once it has
    /// stood still more than DoorMotionQuiet seconds, and the wait times out DoorWaitLimit seconds after it began.
    /// </summary>
    internal struct Type05DoorWait
    {
        private double _start;
        private double _quietSince;
        private double _lastRetry;
        private bool _done;

        /// <summary>A wait begins at now.</summary>
        public void Begin(double now)
        {
            _start = now;
            _quietSince = now;
            _lastRetry = double.NegativeInfinity;
            _done = false;
        }

        /// <summary>
        /// The step at now: Opened once the door is open, Timeout once at DoorWaitLimit, Retry when the door has been
        /// still strictly longer than DoorMotionQuiet and no retry came under DoorRetryInterval ago, else Wait. moved
        /// says the door moved since the last step, which restarts the quiet time. After Opened or Timeout every step waits.
        /// </summary>
        public Type05DoorWaitStep Step(double now, bool open, bool moved)
        {
            if (_done)
                return Type05DoorWaitStep.Wait;
            if (open)
            {
                _done = true;
                return Type05DoorWaitStep.Opened;
            }

            if (now - _start >= Type05DoorTuning.DoorWaitLimit)
            {
                _done = true;
                return Type05DoorWaitStep.Timeout;
            }

            if (moved)
                _quietSince = now;
            if (now - _quietSince > Type05DoorTuning.DoorMotionQuiet && now >= _lastRetry + Type05DoorTuning.DoorRetryInterval)
            {
                _lastRetry = now;
                return Type05DoorWaitStep.Retry;
            }

            return Type05DoorWaitStep.Wait;
        }
    }
}
