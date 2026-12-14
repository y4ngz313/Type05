using System;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // A reject line per kind at most once a second, and only when its reason changed since the last one.
        private const double RejectLogSeconds = 1.0;
        // The retired Shutdown bodies' reboot times are checked at most this often (clip clock).
        private const double EligibleCheckSeconds = 0.2;
        // Colliders the retire spot's overlap test reads at once.
        private const int RetireHitCapacity = 16;
        private const int HandoverKindCount = (int)Type05HandoverKind.Destroyed + 1;

        // Why a trigger did not hand over: the veto's reasons first, in its order and with its values, then a candidate's.
        private enum HandoverReject : byte
        {
            None,
            FirstWake,
            RoundClosed,
            Dead,
            Stunned,
            Catch,
            Door,
            Scan,
            Phase,
            Sense,
            Settling,
            RetireSpot,
            CurrentGone,
            Ineligible,
            NoCandidate,
            MinimumChase,
            OutsideRadius,
            NoCompletePath,
            EqualOrLonger,
        }

        // Host only, from the first time this robot takes a body (held or woken there): every body's record, the body the
        // mind stands in and the transfers so far. A robot that rose in place has none.
        private Type05BodyLedger _ledger;
        // Made with the ledger: the candidates and squared distances the rules fill, the retire spot's colliders, the
        // retired Shutdown bodies whose reboot time was logged, and each kind's last reject line (reason key, rule time).
        private int[] _handoverIndices;
        private float[] _handoverSquared;
        private Collider[] _retireHits;
        private bool[] _eligibleLogged;
        private int[] _rejectKey;
        private double[] _rejectAt;
        private double _eligibleCheckAt;

        // The wake after a commit plays until _handoverWakeEnd (clip clock); the resume follows it.
        private bool _handoverWake;
        private double _handoverWakeEnd;
        // What the resume reads: a real search that ran at the commit, a noise carried to the new body, and a target a
        // trigger carried without a hunt handle (its slot, client and point).
        private bool _handoverSearching;
        private bool _hasHandoverNoise;
        private Type05Noise _handoverNoise;
        private bool _hasCarriedTarget;
        private int _carriedTargetSlot = Type05State.NoTarget;
        private ulong _carriedTargetClient;
        private Vector3 _carriedTargetPoint;

        // Rule clock: the last commit, the running chase's start in this body, the early search's window, the next chase
        // or intercept check and the work hand-over's due time (PositiveInfinity for none).
        private double _lastTransferAt = double.NegativeInfinity;
        private double _chaseSince;
        private double _earlySearchUntil = double.NegativeInfinity;
        private double _handoverCheckAt;
        private double _workHandoverAt = double.PositiveInfinity;

        // Clip clock: when the reactor ran out or the fall began; the player whose hit did it (slot, client and where they
        // stood).
        private double _depletedAt = double.NegativeInfinity;
        private bool _depletedByPlayer;
        private int _depletedBySlot;
        private ulong _depletedByClient;
        private Vector3 _depletedByPoint;
        // The fall holds its last frame for a hand-over; its final line is out.
        private bool _finalHoldLogged;

        // Host, when the mind first takes body: every body where it stands now and with the coat its prop shows, the one
        // taken Active, a body with no prop or already gone from the wake rules removed; then what the sleeping bodies'
        // senses reuse.
        private void StartLedger(int body)
        {
            int count = Type05Wake.Rules.BodyCount;
            Type05Config config = Plugin.ModConfig;
            _ledger = new Type05BodyLedger();
            _ledger.Begin(count, body, config.PlateHealth.Value, config.ReactorHealth.Value);
            if (!_ledger.Ready)
            {
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] handover ledger robot {NetworkObjectId} at {RuleNow:F3}: refused for body {body} of {count} (at most {Type05DormantTuning.MaxBodies}); the mind stays in its body"));
                _ledger = null;
                return;
            }

            _handoverIndices = new int[Type05DormantTuning.MaxBodies];
            _handoverSquared = new float[Type05DormantTuning.MaxBodies];
            _retireHits = new Collider[RetireHitCapacity];
            _eligibleLogged = new bool[Type05DormantTuning.MaxBodies];
            _rejectKey = new int[HandoverKindCount];
            _rejectAt = new double[HandoverKindCount];
            for (int i = 0; i < count; i++)
            {
                if (Type05Bodies.TryGetPose(i, out Vector3 position, out float yaw))
                    _ledger.SetPose(i, ToPoint(position), yaw);
                bool hasProp = Type05Body.TryGet(i, out Type05Body prop);
                if (hasProp)
                    _ledger.SetBlood(i, prop.State.BloodLevel);
                if (i != body && (!hasProp || !Type05Wake.Rules.IsDormant(i)))
                    _ledger.MarkRemoved(i);
            }

            StartSleeperSenses();
        }

        /// <summary>
        /// Host: moves the mind into body <paramref name="to"/> for kind. True when it committed: the old body's work is
        /// cancelled, the robot stands in the new body's place and, unless it took a cooling body in its shutdown, plays
        /// the wake there before ResumeAfterHandover. On any refusal nothing changes and the reason is logged.
        /// </summary>
        private bool TryHandover(Type05HandoverKind kind, int to, double ruleNow, double clipNow)
        {
            if (_ledger == null || !_ledger.Ready || Refused(kind, ruleNow, clipNow))
                return false;
            if ((uint)to >= (uint)_ledger.Count)
            {
                Reject(kind, HandoverReject.Ineligible, ruleNow);
                return false;
            }

            int from = _ledger.Current;
            bool voluntary = Type05HandoverRules.IsVoluntary(kind);
            Type05State state = State;
            Type05BodyRecord destination = _ledger.Record(to);
            Type05BodyRecord retired = _ledger.Record(from);
            Vector3 here = transform.position;
            retired.Shown.HasPose = true;
            retired.Shown.X = here.x;
            retired.Shown.Y = here.y;
            retired.Shown.Z = here.z;
            retired.Shown.Yaw = transform.eulerAngles.y;
            retired.Shown.Plate = state.PlateHealth;
            retired.Shown.BloodLevel = state.BloodLevel;
            retired.Reactor = state.ReactorHealth;
            retired.RecoverAt = double.NegativeInfinity;
            if (voluntary)
            {
                retired.Shown.Mode = Type05BodyMode.Resting;
                retired.Shown.ClipStart = clipNow;
            }
            else if (kind == Type05HandoverKind.Depleted)
            {
                retired.Shown.Mode = Type05BodyMode.Shutdown;
                retired.Shown.ClipStart = state.ClipStartTime;
                retired.RecoverAt = _recoverAt;
            }
            else
            {
                retired.Shown.Mode = Type05BodyMode.Destroyed;
                retired.Shown.ClipStart = state.Clip == (int)Type05Clip.FallEnd
                    ? state.ClipStartTime - Plugin.ClipLengths[(int)Type05Clip.FallStart]
                    : state.ClipStartTime;
            }

            bool cooling = destination.Shown.Mode == Type05BodyMode.Shutdown && clipNow < destination.RecoverAt;
            if (!_ledger.Commit(to, retired, _reactorMax, clipNow, kind == Type05HandoverKind.Destroyed, out Type05BodyRecord taken))
            {
                Reject(kind, HandoverReject.Ineligible, ruleNow);
                return false;
            }

            _rejectKey[(int)kind] = 0;
            _eligibleLogged[from] = false;
            EndAmbush("transfer", ruleNow);
            _ambushHolding = false;
            CancelBodyWork(ruleNow, clipNow);

            // Warp, the forced send, then the state writes.
            Vector3 place = new Vector3(destination.Shown.X, destination.Shown.Y, destination.Shown.Z);
            float yaw = destination.Shown.Yaw;
            agent.updatePosition = false;
            transform.SetPositionAndRotation(place, Quaternion.Euler(0f, yaw, 0f));
            ForceTransformSend();
            BeginLegStats(0);
            if (Type05Body.TryGet(from, out Type05Body oldProp))
                oldProp.WriteState(_ledger.Record(from).Shown);
            if (Type05Body.TryGet(to, out Type05Body newProp))
                newProp.WriteState(taken.Shown);

            Type05BodyPose shown = Type05HandoverRules.PoseFor(destination.Shown.Mode, destination.Shown.ClipStart, clipNow, Plugin.ClipLengths);
            state = Type05ClipPlan.WithPools(state, taken.Shown.Plate, taken.Reactor);
            state = Type05BloodRules.WithBody(state, taken.Shown.BloodLevel);
            state = cooling
                ? Type05ClipPlan.BeginShutdown(state, taken.Shown.ClipStart, (Type05Clip)Type05State.NoClip, 0f)
                : Type05ClipPlan.EndSense(Type05ClipPlan.BeginRebooting(state, clipNow, shown.Clip, shown.Time));
            state = Type05ClipPlan.EndDoorOp(state);
            state.BodyIndex = to;
            state.TransferGeneration = _ledger.Generation;
            state.TransferX = place.x;
            state.TransferY = place.y;
            state.TransferZ = place.z;
            state.TransferYaw = yaw;
            WritePhase(state);

            if (cooling)
            {
                // Taken in its shutdown: S10's deadline reboots it here.
                _recoverAt = taken.RecoverAt;
                _shutdownPosition = place;
            }
            else
            {
                if (!voluntary)
                    openDoorSpeedMultiplier = enemyType.doorSpeedMultiplier;
                if (!voluntary && _depletedByPlayer)
                {
                    _handoverNoise = Type05NoiseTable.Describe(Type05NoiseSource.Hit, _depletedBySlot, ToPoint(_depletedByPoint), false, false)
                        .FromClient(_depletedByClient);
                    _hasHandoverNoise = true;
                }

                _handoverWake = true;
                _handoverWakeEnd = clipNow + Plugin.ClipLengths[(int)Type05Clip.Wake];
            }

            _depletedByPlayer = false;
            _finalHoldLogged = false;
            _lastTransferAt = ruleNow;
            Type05Wake.OnMindMoved(from, to, kind == Type05HandoverKind.Destroyed);
            LogCommit(kind, from, to, place, yaw, ruleNow, clipNow, destination.Shown.Mode == Type05BodyMode.Shutdown && !cooling, cooling, shown);
            return true;
        }

        // The old body's work ends and the mind's knowledge stays: a director order ends (a real search keeps its point,
        // times and source and only its action ends), the withdrawal leg goes, the door event ends a closed-door wait,
        // every continuation and route of the old body goes without a send, the hunt drops what this body read, and the
        // sight restarts.
        private void CancelBodyWork(double ruleNow, double clipNow)
        {
            Type05SensePhase sense = State.SensePhase;
            _handoverSearching = sense == Type05SensePhase.Searching && _searchSource == Type05SearchSource.Real;
            if (sense == Type05SensePhase.Searching)
            {
                EndSearchAction("handover", clipNow, false);
                if (!_handoverSearching)
                {
                    _senses.Outcome(Type05State.NoTarget, false, false);
                    LogSearchEnd("handover", "handover", ruleNow);
                }
            }
            else if (sense == Type05SensePhase.Investigating || sense == Type05SensePhase.Verifying)
            {
                _senses.Outcome(Type05State.NoTarget, false, false);
            }

            _withdrawLeg = false;
            DoorEvent(Type05DoorEvent.Handover, "handover");

            if (_step == MotionStep.Walk || _step == MotionStep.Settle || _step == MotionStep.Hold)
            {
                // The hold began at the settle's end.
                if (_step != MotionStep.Hold)
                    _leg.End = ruleNow;
                LogLeg("handover");
            }

            CloseTurn();
            _walkDropped = SenseNext.None;
            _senseMove = SenseMove.None;
            _walkEnd = null;
            _clueMoved = false;
            _cornerCount = 0;
            _cornerCursor = 0;
            _deadline = 0.0;
            _workHandoverAt = double.PositiveInfinity;
            agent.speed = 0f;
            agent.updateRotation = false;
            if (agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.velocity = Vector3.zero;
                agent.ResetPath();
            }

            _step = MotionStep.Asleep;

            _hunt.DropTrail();
            _chaseStartPending = false;
            _huntRetryAt = 0.0;
            _huntHeld = false;
            _huntFacing = false;
            _huntTargetRead = false;
            _huntSightDistance = float.PositiveInfinity;

            _senses.ResetSight();
            Array.Clear(_senseTrace, 0, _senseTrace.Length);
            _senseHasLook = false;
            _senseLook = default;
            _personality.ClearAction();
        }

        // Host, every frame before the damage phases: the reboot time of a retired Shutdown body that passed, then, after
        // the settle, a depleted or destroyed robot moves into the body nearest the hitter (else nearest itself); a
        // destroyed one with none takes the cooling body that reboots first.
        private void UpdateDepletionHandover(double clipNow)
        {
            if (_ledger == null || !_ledger.Ready)
                return;

            LogEligibleBodies(clipNow);
            Type05Phase phase = State.Phase;
            if ((phase != Type05Phase.Shutdown && phase != Type05Phase.Dying) || clipNow - _depletedAt < Type05HandoverTuning.DepletionSettle)
                return;

            Type05HandoverKind kind = phase == Type05Phase.Shutdown ? Type05HandoverKind.Depleted : Type05HandoverKind.Destroyed;
            double ruleNow = RuleNow;
            if (Refused(kind, ruleNow, clipNow))
                return;

            Type05Point from = ToPoint(_depletedByPlayer ? _depletedByPoint : transform.position);
            int to = Type05HandoverRules.NearestEligible(_ledger, from, clipNow);
            bool cooling = to < 0 && kind == Type05HandoverKind.Destroyed;
            if (cooling)
                to = Type05HandoverRules.NearestCooling(_ledger, from, clipNow);
            if (to < 0)
            {
                Reject(kind, HandoverReject.NoCandidate, ruleNow);
                return;
            }

            LogChoose(kind, to, ruleNow, FormattableString.Invariant(
                $"from ({from.X:F2}, {from.Y:F2}, {from.Z:F2}) of {(_depletedByPlayer ? "the hitter" : "the robot")}, cooling {Flag(cooling)}"));
            TryHandover(kind, to, ruleNow, clipNow);
        }

        private void LogEligibleBodies(double clipNow)
        {
            if (clipNow < _eligibleCheckAt)
                return;

            _eligibleCheckAt = clipNow + EligibleCheckSeconds;
            for (int i = 0; i < _ledger.Count; i++)
            {
                ref readonly Type05BodyRecord record = ref _ledger.Record(i);
                if (_eligibleLogged[i] || i == _ledger.Current || record.Removed || record.Shown.Mode != Type05BodyMode.Shutdown
                    || clipNow < record.RecoverAt)
                    continue;

                _eligibleLogged[i] = true;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] handover eligible robot {NetworkObjectId} at {RuleNow:F3}: body {i}, recover at {record.RecoverAt:F3}"));
            }
        }

        // Host, after the stun check: the wake after a commit owns the frame to its end, then the robot resumes.
        private bool UpdateHandoverWake(double clipNow)
        {
            if (!_handoverWake)
                return false;
            if (clipNow < _handoverWakeEnd)
                return true;

            _handoverWake = false;
            ResumeAfterHandover(RuleNow, _handoverWakeEnd);
            return true;
        }

        /// <summary>
        /// Host, at the end of a hand-over's wake: a carried target or noise naming a player gone from their slot goes;
        /// the lamp lights; then a seen target is hunted on with the hunt's handle (a carried one gets the reaction a seen
        /// player gets), an unseen one searched for at its last known point (or a heard noise investigated), a carried
        /// noise investigated, a running real search goes on with the same point and times and a plan from this body, a
        /// live ambush waits, and otherwise the robot works from here. clipNow is the wake's end.
        /// </summary>
        private void ResumeAfterHandover(double ruleNow, double clipNow)
        {
            if (IsAfterlifePossessed)
            {
                ResumePossessedAfterHandover(ruleNow, clipNow);
                return;
            }

            int slot = Type05State.NoTarget;
            ulong client = 0UL;
            if (_hunt.Active)
            {
                slot = _hunt.Slot;
                client = _hunt.ClientId;
            }
            else if (_hasCarriedTarget)
            {
                slot = _carriedTargetSlot;
                client = _carriedTargetClient;
            }

            TargetReadout target = default;
            TargetRead read = slot != Type05State.NoTarget ? ReadTarget(slot, client, out target) : TargetRead.Lost;
            if (slot != Type05State.NoTarget && read == TargetRead.Lost)
            {
                LogHandoverCancel(GoneReason(slot, client), FormattableString.Invariant($"target {slot}/{client}"), ruleNow);
                if (_hunt.Active)
                {
                    _hunt.ClearHandle();
                    _senses.EndChase();
                }

                slot = Type05State.NoTarget;
            }

            if (_hasHandoverNoise && _handoverNoise.HasClient && !HoldsSlot(_handoverNoise.Slot, _handoverNoise.ClientId))
            {
                LogHandoverCancel(GoneReason(_handoverNoise.Slot, _handoverNoise.ClientId),
                    FormattableString.Invariant($"noise {_handoverNoise.Source} of {_handoverNoise.Slot}/{_handoverNoise.ClientId}"), ruleNow);
                _hasHandoverNoise = false;
            }

            bool hasTarget = slot != Type05State.NoTarget;
            bool visible = hasTarget && read == TargetRead.Read && Type05Sight.Visible(target.Sample, _sensesSettings);
            bool searching = _handoverSearching;
            bool handle = _hunt.Active;
            bool hasNoise = _hasHandoverNoise;
            Type05Noise noise = _handoverNoise;
            Vector3 carriedPoint = _carriedTargetPoint;
            Type05WakeNext next = Type05HandoverRules.WakeNext(hasTarget, visible, hasNoise, searching, _ambushLive && ruleNow < _ambushUntil);
            ClearCarried();
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover resume robot {NetworkObjectId} at {ruleNow:F3} gen {_ledger.Generation}: body {_ledger.Current}, next {next}, slot {slot} client {(hasTarget ? client.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}, visible {Flag(visible)}"));
            // An ambush commit carries no target, noise or search, so only its deadline keeps a live one from waiting.
            if (_ambushLive && next != Type05WakeNext.Ambush)
                EndAmbush("expired", ruleNow);

            bool lampOn = EvaluateAutoLamp(State.HeadLampOn);
            _lampProbeAt = ruleNow + Type05LampRule.ProbeIntervalSeconds;
            if (lampOn != State.HeadLampOn)
                WriteSense(Type05ClipPlan.WithLamp(State, lampOn, _sensesSettings.LampRange, _sensesSettings.LampBeamWidth));
            if (searching && next != Type05WakeNext.Search)
            {
                _senses.Searching = false;
                LogSearchEnd("handover", next.ToString(), ruleNow);
            }

            if (handle && next != Type05WakeNext.Hunt && next != Type05WakeNext.Search)
            {
                _hunt.ClearHandle();
                _senses.EndChase();
            }

            switch (next)
            {
                case Type05WakeNext.Hunt:
                    if (!handle)
                    {
                        ResumeSighting(slot, client, target, carriedPoint, ruleNow, clipNow);
                        return;
                    }

                    _chaseSince = ruleNow;
                    _senses.ChasedSlot = slot;
                    ResetHuntLines();
                    ReadNewTarget(slot, client, ruleNow);
                    WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Hunting, slot, 0.0));
                    HuntFromStand(clipNow, "handover");
                    return;
                case Type05WakeNext.Search:
                    if (hasTarget)
                    {
                        if (handle)
                            EndHunt(Type05HuntEnd.TargetLost, ruleNow, clipNow);
                        else
                            BeginSearch(Type05State.NoTarget, client, carriedPoint, "handover", false, clipNow);
                        return;
                    }

                    _hunt.ResumeSearch();
                    _senseLook = SearchLook(ToVector(_hunt.SearchPoint));
                    _senseHasLook = true;
                    _lastLookWrite = ruleNow;
                    WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Searching, Type05State.NoTarget, 0.0));
                    if (_hunt.Tactics)
                        PlanSearch(ruleNow);
                    StandForSense(clipNow);
                    return;
                case Type05WakeNext.Investigate:
                    Hearing(StartOfRound.Instance);
                    HearNoise(noise, clipNow);
                    if (!_senses.Investigating && State.SensePhase == Type05SensePhase.None)
                        StartWork(clipNow);
                    return;
                case Type05WakeNext.Ambush:
                    BeginAmbushHold(ruleNow, clipNow);
                    return;
                default:
                    StartWork(clipNow);
                    return;
            }
        }

        // The normal work start where the robot stands.
        private void StartWork(double start)
        {
            BeginLoop();
            NextStop(start);
        }

        private void ClearCarried()
        {
            _handoverSearching = false;
            _hasHandoverNoise = false;
            _handoverNoise = default;
            _hasCarriedTarget = false;
            _carriedTargetSlot = Type05State.NoTarget;
            _carriedTargetClient = 0UL;
            _carriedTargetPoint = default;
        }

        // The slot holds clientId, controlled and alive.
        private static bool HoldsSlot(int slot, ulong clientId)
        {
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            PlayerControllerB player = players != null && (uint)slot < (uint)players.Length ? players[slot] : null;
            return player != null && player.actualClientId == clientId && player.isPlayerControlled && !player.isPlayerDead;
        }

        // Another controlled player holds the slot now, or the player is gone.
        private static string GoneReason(int slot, ulong clientId)
        {
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            PlayerControllerB player = players != null && (uint)slot < (uint)players.Length ? players[slot] : null;
            return player != null && player.isPlayerControlled && player.actualClientId != clientId ? "identity-changed" : "target-lost";
        }

        // Host, where a finished stint starts the next one and where a stint ends early with no further stop: with a
        // ledger the robot stands idle WorkDelay for a work hand-over instead.
        private bool ScheduleWorkHandover(double start)
        {
            if (_ledger == null || !_ledger.Ready)
                return false;

            StopAgent();
            EnterIdle(start);
            _step = MotionStep.HandoverWait;
            _workHandoverAt = RuleNow + Type05HandoverTuning.WorkDelay;
            return true;
        }

        /// <summary>
        /// Host, every frame after the director's orders: a due work hand-over while the robot still waits for it, the
        /// ambush's hold, the proximity wake and, at a real search's check every CheckSeconds, the early search's
        /// intercept, then the ambush. True when the frame's step was taken here.
        /// </summary>
        private bool UpdateHandover(double clipNow)
        {
            if (_ledger == null || !_ledger.Ready)
                return false;

            double ruleNow = RuleNow;
            if (ruleNow >= _workHandoverAt)
            {
                _workHandoverAt = double.PositiveInfinity;
                if (_step == MotionStep.HandoverWait)
                {
                    WorkHandover(ruleNow, clipNow);
                    return true;
                }
            }

            if (UpdateAmbush(ruleNow, clipNow) || ProximityHandover(ruleNow, clipNow))
                return true;
            if (State.SensePhase != Type05SensePhase.Searching || _searchSource != Type05SearchSource.Real || ruleNow < _handoverCheckAt)
                return false;

            _handoverCheckAt = ruleNow + Type05HandoverTuning.CheckSeconds;
            if (Type05HandoverRules.InWindow(ruleNow, _earlySearchUntil))
            {
                Type05Point known = _hunt.LastKnown;
                float takeover = Plugin.ModConfig.TakeoverDistance.Value;
                float radius = Type05HandoverRules.TransferRadius(Vector3.Distance(transform.position, ToVector(known)), takeover, 2f * takeover);
                if (CloserBodyHandover(Type05HandoverKind.SearchIntercept, known, radius, ruleNow, clipNow))
                    return true;
            }

            return AmbushHandover(ruleNow, clipNow);
        }

        // A finished stint's hand-over: a body the mind may take, by the robot's Random, or the next stint from here.
        private void WorkHandover(double ruleNow, double clipNow)
        {
            string decision = "continue";
            if (!Refused(Type05HandoverKind.Work, ruleNow, clipNow))
            {
                int to = Type05HandoverRules.PickWork(_ledger, clipNow, _random.Next(), _handoverIndices);
                if (to < 0)
                {
                    decision = "none-eligible";
                }
                else
                {
                    LogChoose(Type05HandoverKind.Work, to, ruleNow, FormattableString.Invariant($"stops {_loop.Done}/{_loop.Target}"));
                    if (TryHandover(Type05HandoverKind.Work, to, ruleNow, clipNow))
                        decision = "transfer";
                }
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover work robot {NetworkObjectId} at {ruleNow:F3}: stops {_loop.Done}/{_loop.Target}, decision {decision}"));
            if (decision != "transfer")
                StartWork(clipNow);
        }

        // Host, from the hunt tick that saw its target at feet: at most every CheckSeconds, a chase older than the
        // transfer delay hands over to a body with a shorter complete path to the target.
        private bool ChaseHandover(Vector3 feet, double ruleNow, double clipNow)
        {
            if (_ledger == null || !_ledger.Ready || ruleNow < _handoverCheckAt)
                return false;

            _handoverCheckAt = ruleNow + Type05HandoverTuning.CheckSeconds;
            Type05Config config = Plugin.ModConfig;
            if (!Type05HandoverRules.PursuitLongEnough(_chaseSince, ruleNow, config.TransferDelay.Value))
            {
                Reject(Type05HandoverKind.Chase, HandoverReject.MinimumChase, ruleNow);
                return false;
            }

            float takeover = config.TakeoverDistance.Value;
            float radius = Type05HandoverRules.TransferRadius(Vector3.Distance(transform.position, feet), 0.25f * takeover, takeover);
            return CloserBodyHandover(Type05HandoverKind.Chase, ToPoint(feet), radius, ruleNow, clipNow);
        }

        // The first body within radius of known, nearest first, whose complete path to known beats the robot's own.
        private bool CloserBodyHandover(Type05HandoverKind kind, Type05Point known, float radius, double ruleNow, double clipNow)
        {
            if (Refused(kind, ruleNow, clipNow))
                return false;

            int count = Type05HandoverRules.Gather(_ledger, known, radius, clipNow, _handoverIndices, _handoverSquared);
            if (count == 0)
            {
                Reject(kind, Type05HandoverRules.NearestEligible(_ledger, known, clipNow) < 0 ? HandoverReject.NoCandidate : HandoverReject.OutsideRadius,
                    ruleNow);
                return false;
            }

            bool currentComplete = _world.PathLength(ToPoint(transform.position), known, out float currentLength);
            bool anyComplete = false;
            for (int k = 0; k < count; k++)
            {
                int body = _handoverIndices[k];
                ref readonly Type05BodyState shown = ref _ledger.Record(body).Shown;
                bool complete = _world.PathLength(new Type05Point(shown.X, shown.Y, shown.Z), known, out float length);
                anyComplete |= complete;
                if (!Type05HandoverRules.CloserPath(currentComplete, currentLength, complete, length))
                    continue;

                string current = currentComplete ? FormattableString.Invariant($"{currentLength:F2}") : "none";
                LogChoose(kind, body, ruleNow, FormattableString.Invariant(
                    $"chase age {ruleNow - _chaseSince:F2}, radius {radius:F2}, current path {current}, candidate path {length:F2}"));
                return TryHandover(kind, body, ruleNow, clipNow);
            }

            Reject(kind, anyComplete ? HandoverReject.EqualOrLonger : HandoverReject.NoCompletePath, ruleNow);
            return false;
        }

        // Host, as the reactor runs out: the settle's start. With a ledger a depletion during the first wake sets the mind
        // up now, so the depletion's hand-over passes the first-wake veto and resumes as any other does. A hand-over wake
        // still playing ends, and what it carried goes as a cancelled sense's would.
        private void NoteDepletion(double clipNow)
        {
            _depletedAt = clipNow;
            if (_ledger != null && _ledger.Ready)
                PrepareMind();
            if (!_handoverWake)
                return;

            _handoverWake = false;
            _hunt.ClearHandle();
            _senses.Outcome(Type05State.NoTarget, false, false);
            ClearCarried();
        }

        // Host, from the hit that empties the reactor: the hitter, a controlled living player, where they stand now.
        private void NoteDepletedBy(PlayerControllerB player)
        {
            _depletedByPlayer = player != null && player.isPlayerControlled && !player.isPlayerDead;
            if (!_depletedByPlayer)
                return;

            _depletedBySlot = (int)player.playerClientId;
            _depletedByClient = player.actualClientId;
            _depletedByPoint = player.transform.position;
        }

        // Host, at the fall's last frame: another surviving body holds the fall for a hand-over; the last body dies.
        private bool HoldsFallForHandover()
        {
            if (_ledger == null || !_ledger.Ready)
                return false;

            int survivors = 0;
            for (int i = 0; i < _ledger.Count; i++)
            {
                if (i != _ledger.Current && _ledger.Survives(i))
                    survivors++;
            }

            bool hold = survivors > 0;
            if (!hold || !_finalHoldLogged)
            {
                _finalHoldLogged = hold;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] handover final robot {NetworkObjectId} at {RuleNow:F3}: body {_ledger.Current}, survivors {survivors}, policy {(hold ? "mind-moves" : "last-body")}"));
            }

            return hold;
        }

        /// <summary>Host: a body's prop went from the level; the ledger never offers it again, and the mind's own ends an ambush.</summary>
        internal void OnBodyRemovedHandover(int body)
        {
            if (_ledger == null || !_ledger.Ready)
                return;

            _ledger.MarkRemoved(body);
            if (body == _ledger.Current)
                EndAmbush("body-removed", RuleNow);
        }

        /// <summary>
        /// Host: the ship is leaving. A live ambush is dropped, and its hold lets the stand go; a work hand-over still
        /// waiting falls due at once, where the closed round refuses it.
        /// </summary>
        internal void OnShipLeaveHandover()
        {
            if (_ledger == null)
                return;

            if (_ambushLive)
            {
                LogHandoverCancel("round-closed", FormattableString.Invariant($"ambush until {_ambushUntil:F3}"), RuleNow);
                _ambushLive = false;
            }

            if (double.IsPositiveInfinity(_workHandoverAt))
                return;

            LogHandoverCancel("round-closed", "work", RuleNow);
            _workHandoverAt = double.NegativeInfinity;
        }

        // Despawn: the ledger and everything pending go with the robot.
        private void OnNetworkDespawnHandover()
        {
            if (_ledger == null)
                return;

            string pending = !double.IsPositiveInfinity(_workHandoverAt) ? "work" : null;
            if (_handoverWake)
                pending = (pending != null ? pending + ", " : string.Empty) + FormattableString.Invariant($"wake into body {_ledger.Current}");
            if (_ambushLive)
                pending = (pending != null ? pending + ", " : string.Empty) + FormattableString.Invariant($"ambush until {_ambushUntil:F3}");
            if (pending != null)
                LogHandoverCancel("actor-despawn", pending, RuleNow);
            _ledger = null;
            _handoverWake = false;
            _workHandoverAt = double.PositiveInfinity;
            _ambushLive = false;
            _ambushHolding = false;
            ClearCarried();
        }

        // The veto's reason, logged; false lets the kind through.
        private bool Refused(Type05HandoverKind kind, double ruleNow, double clipNow)
        {
            Type05HandoverVeto veto = HandoverVeto(kind, clipNow);
            if (veto == Type05HandoverVeto.None)
                return false;

            Reject(kind, (HandoverReject)veto, ruleNow);
            return true;
        }

        // The veto as the robot stands now. The retire spot's physics runs only when it can decide the answer.
        private Type05HandoverVeto HandoverVeto(Type05HandoverKind kind, double clipNow)
        {
            Type05State state = State;
            bool roundOpen = Type05Wake.RoundActive && !Type05Wake.Rules.Closed;
            bool stunned = this.IsStunned();
            bool scan = ScanActive(clipNow);
            bool prop = Type05Body.TryGet(_ledger.Current, out _);
            Type05HandoverVeto veto = Type05HandoverRules.Veto(new Type05HandoverInputs(kind, FirstWakeDone, roundOpen, isEnemyDead, stunned,
                CatchBusy, DoorBusy, scan, prop, state.Phase, state.SensePhase, clipNow, _depletedAt, true));
            if (!Type05HandoverRules.IsVoluntary(kind) || (veto != Type05HandoverVeto.None && veto != Type05HandoverVeto.CurrentGone)
                || RetireSpotClear())
                return veto;

            return Type05HandoverRules.Veto(new Type05HandoverInputs(kind, FirstWakeDone, roundOpen, isEnemyDead, stunned,
                CatchBusy, DoorBusy, scan, prop, state.Phase, state.SensePhase, clipNow, _depletedAt, false));
        }

        // The old body would stand where the robot stands: clear of the nearest door's origin and of players and bodies.
        private bool RetireSpotClear()
        {
            Vector3 position = transform.position;
            Type05DoorMap.NearestDoor(position, out float planar, out float vertical);
            return Type05HandoverRules.RetireSpotOk(planar, vertical, RetireOverlaps(position));
        }

        // The body's Blocker capsule standing at position against living players and other bodies' blockers; the robot's
        // own colliders are skipped, and a hidden body's are off.
        private bool RetireOverlaps(Vector3 position)
        {
            StartOfRound round = StartOfRound.Instance;
            float radius = Plugin.BodyBlockerRadius;
            float low = Plugin.BodyBlockerBottom + radius;
            Vector3 bottom = position + Vector3.up * low;
            Vector3 top = position + Vector3.up * Mathf.Max(low, Plugin.BodyBlockerTop - radius);
            int mask = (round != null ? round.playersMask : 0) | (1 << Plugin.BodyBlockerLayer);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, _retireHits, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider hit = _retireHits[i];
                if (hit == null || hit.transform.IsChildOf(transform))
                    continue;

                PlayerControllerB player = hit.GetComponentInParent<PlayerControllerB>();
                if (player != null ? player.isPlayerControlled && !player.isPlayerDead : hit.GetComponentInParent<Type05Body>() != null)
                    return true;
            }

            return false;
        }

        private void Reject(Type05HandoverKind kind, HandoverReject reason, double ruleNow)
        {
            Type05State state = State;
            int detail = reason == HandoverReject.Phase ? (int)state.Phase : reason == HandoverReject.Sense ? (int)state.SensePhase : 0;
            int key = ((int)reason << 8) | detail;
            int index = (int)kind;
            if (key == _rejectKey[index] || ruleNow - _rejectAt[index] < RejectLogSeconds)
                return;

            _rejectKey[index] = key;
            _rejectAt[index] = ruleNow;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover reject robot {NetworkObjectId} at {ruleNow:F3} ({HandoverKindText(kind)}): reason {HandoverRejectText(reason, state)}"));
        }

        private void LogChoose(Type05HandoverKind kind, int to, double ruleNow, string detail)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover choose robot {NetworkObjectId} at {ruleNow:F3} gen {_ledger.Generation} ({HandoverKindText(kind)}): body {_ledger.Current} -> {to}, {detail}"));
        }

        private void LogHandoverCancel(string reason, string pending, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover cancel robot {NetworkObjectId} at {ruleNow:F3}: reason {reason}, pending {pending}"));
        }

        private void LogCommit(Type05HandoverKind kind, int from, int to, Vector3 place, float yaw, double ruleNow, double clipNow, bool repaired,
            bool cooling, Type05BodyPose shown)
        {
            int generation = _ledger.Generation;
            ref readonly Type05BodyRecord old = ref _ledger.Record(from);
            ref readonly Type05BodyRecord taken = ref _ledger.Record(to);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover commit robot {NetworkObjectId} at {ruleNow:F3} gen {generation} ({HandoverKindText(kind)}): body {from} -> {to}, pose ({place.x:F2}, {place.y:F2}, {place.z:F2}) yaw {yaw:F1}, retired {old.Shown.Mode}"));
            Type05Point known = _hunt.LastKnown;
            string client = _hunt.Active ? _hunt.ClientId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none";
            string until = _handoverSearching ? FormattableString.Invariant($"{_hunt.Until:F3}") : "none";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover knowledge robot {NetworkObjectId} at {ruleNow:F3} gen {generation}: slot {_hunt.Slot} client {client}, known ({known.X:F2}, {known.Y:F2}, {known.Z:F2}), seen {_hunt.SeenAt:F3}, fresh {_hunt.FreshAt:F3}, search until {until}, source {(_handoverSearching ? _searchSource.ToString() : "none")}"));
            string recover = double.IsNegativeInfinity(old.RecoverAt) ? "none" : FormattableString.Invariant($"{old.RecoverAt:F3}");
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover pools robot {NetworkObjectId} at {ruleNow:F3} gen {generation}: retired {from} plate {old.Shown.Plate:F2} reactor {old.Reactor:F2} recover at {recover}, took {to} plate {taken.Shown.Plate:F2} reactor {taken.Reactor:F2} max {_reactorMax:F2} repaired {Flag(repaired)}"));
            if (repaired)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] handover repair robot {NetworkObjectId} at {ruleNow:F3} gen {generation}: body {to}, reactor {taken.Reactor:F2}, plate 0"));
            if (!cooling)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] handover wake robot {NetworkObjectId} at {ruleNow:F3} gen {generation} (server time {clipNow:F3}): body {to}, from {Type05ClipPlan.StateName(shown.Clip)} {shown.Time:F2}, duration {Plugin.ClipLengths[(int)Type05Clip.Wake]:F2}"));
            LogInvariant(ruleNow);
        }

        // The spawn bookkeeping a hand-over must leave as it was: the spawned enemies, the Type-05 among them, the power
        // and the type's spawn count.
        private void LogInvariant(double ruleNow)
        {
            RoundManager round = RoundManager.Instance;
            int enemies = 0;
            int type05 = 0;
            float power = 0f;
            if (round != null)
            {
                enemies = round.SpawnedEnemies.Count;
                for (int i = 0; i < enemies; i++)
                {
                    if (round.SpawnedEnemies[i] is Type05AI)
                        type05++;
                }

                power = round.currentEnemyPower;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover invariant robot {NetworkObjectId} at {ruleNow:F3} gen {_ledger.Generation}: body {_ledger.Current}, enemies {enemies}, type05 {type05}, power {power:F1}, type count {enemyType.numberSpawned}"));
        }

        private static string HandoverKindText(Type05HandoverKind kind)
        {
            switch (kind)
            {
                case Type05HandoverKind.Chase:
                    return "chase";
                case Type05HandoverKind.SearchIntercept:
                    return "search";
                case Type05HandoverKind.Work:
                    return "work";
                case Type05HandoverKind.Proximity:
                    return "proximity";
                case Type05HandoverKind.Sound:
                    return "sound";
                case Type05HandoverKind.HuntedSound:
                    return "hunted sound";
                case Type05HandoverKind.Ambush:
                    return "ambush";
                case Type05HandoverKind.Depleted:
                    return "depleted";
                default:
                    return "destroyed";
            }
        }

        private static string HandoverRejectText(HandoverReject reason, in Type05State state)
        {
            switch (reason)
            {
                case HandoverReject.FirstWake:
                    return "first-wake-pending";
                case HandoverReject.RoundClosed:
                    return "round-closed";
                case HandoverReject.Dead:
                    return "dead";
                case HandoverReject.Stunned:
                    return "stunned";
                case HandoverReject.Catch:
                    return "catch";
                case HandoverReject.Door:
                    return "door";
                case HandoverReject.Scan:
                    return "scan";
                case HandoverReject.Phase:
                    return "phase " + state.Phase;
                case HandoverReject.Sense:
                    return "sense " + state.SensePhase;
                case HandoverReject.Settling:
                    return "settling";
                case HandoverReject.RetireSpot:
                    return "retire-spot";
                case HandoverReject.CurrentGone:
                    return "current-gone";
                case HandoverReject.Ineligible:
                    return "ineligible";
                case HandoverReject.NoCandidate:
                    return "no-candidate";
                case HandoverReject.MinimumChase:
                    return "minimum-chase";
                case HandoverReject.OutsideRadius:
                    return "outside-radius";
                case HandoverReject.NoCompletePath:
                    return "no-complete-path";
                default:
                    return "equal-or-longer";
            }
        }
    }
}
