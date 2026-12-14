using System;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // The torch's one cue, handed out WeldCueLead seconds before the work ends.
        private const string WeldCue = "BlowTorch_Cut";

        // A cut's onward route starts this many metres past the far face of the leaves.
        private const float FarSideMetres = 1f;

        // A door-observation line at most once a second for the same player, a door-trap wait line at most once a
        // second, and a refused route cut's line once per door and reason in RouteLogSeconds.
        private const double ObservationLogSeconds = 1.0;
        private const double TrapLogSeconds = 1.0;
        private const double RouteLogSeconds = 5.0;

        // Host: the running operation, the epoch the next one takes, the trap a finished weld set and the time door
        // work gives back to the search it paused.
        private Type05DoorOperation _doorOp;
        private int _doorEpoch;
        private Type05Trap _trap;
        private bool _trapDueLogged;
        private Type05SearchPause _searchPause;

        // Host: the operation's stand and its side of the door (+1 along the group's RoomNormal, -1 against), the
        // close's next retry and its first shut reading (NaN before it) on the rule clock, and the leaf's readings.
        private Vector3 _doorStand;
        private float _doorSide;
        private double _doorCloseAt;
        private double _doorShutAt = double.NaN;
        private Type05LeafWatch _leafWatch;

        // Host: the seal and trap checks' next time, the refused seals, the retries of unfinished seals and the
        // candidates' buffer.
        private double _doorCheckAt;
        private readonly Type05SealRefusals _sealRefusals = new Type05SealRefusals();
        private Type05SealRetry _sealRetry;
        private readonly Type05DoorGroup[] _sealCandidates = new Type05DoorGroup[Type05DoorTuning.SealCandidates];

        // The last seal check's candidates and outcomes as logged, and this check's; a candidate logs only when its
        // outcome differs from the last check's.
        private readonly ulong[] _sealLoggedGroups = new ulong[Type05DoorTuning.SealCandidates];
        private readonly string[] _sealLoggedOutcomes = new string[Type05DoorTuning.SealCandidates];
        private readonly ulong[] _sealCheckGroups = new ulong[Type05DoorTuning.SealCandidates];
        private readonly string[] _sealCheckOutcomes = new string[Type05DoorTuning.SealCandidates];
        private int _sealLoggedCount;

        // Host: the path the stand, retreat and onward-route checks route on, created with the loop's paths.
        private NavMeshPath _doorPath;

        // Host: the wait at a closed door the robot touches.
        private Type05DoorWatch _doorWatch;
        private Type05DoorGroup _waitGroup;
        private Type05DoorWait _doorWait;
        private double _waitStart;
        private int _waitAttempts;
        private bool _waitPicture;

        // Host: the log gates.
        private int _observationLogSlot = Type05State.NoTarget;
        private ulong _observationLogClient;
        private double _observationLogAt = double.NegativeInfinity;
        private double _trapLogAt = double.NegativeInfinity;
        private ulong _routeLogGroup;
        private string _routeLogReason;
        private double _routeLogAt = double.NegativeInfinity;

        /// <summary>Host: door work runs; it outranks every goal but a catch.</summary>
        internal bool DoorBusy => _doorOp.Active;

        // Up after its first wake and in none of the phases damage owns.
        private bool DoorOperational
        {
            get
            {
                if (_senses == null || _loop == null)
                    return false;
                switch (State.Phase)
                {
                    case Type05Phase.Dormant:
                    case Type05Phase.Waking:
                    case Type05Phase.Hurt:
                    case Type05Phase.Shutdown:
                    case Type05Phase.Dying:
                    case Type05Phase.Dead:
                        return false;
                    default:
                        return true;
                }
            }
        }

        // What follows door work: a hunt's next leg, a work loop's fresh stop, or the stand of the sense that runs.
        private SenseNext DoorNext()
        {
            switch (State.SensePhase)
            {
                case Type05SensePhase.Hunting:
                    return SenseNext.Hunt;
                case Type05SensePhase.None:
                    return SenseNext.FreshStop;
                default:
                    return SenseNext.Stand;
            }
        }

        // A route cut may begin: doors on, the robot up, no operation and no catch.
        private bool RouteCutAllowed =>
            !_doorOp.Active && Plugin.ModConfig.DoorInteraction.Value && DoorOperational && !CatchBusy;

        // Host, every frame after a catch's step and before the senses: the closed door's wait; a running operation's
        // checks; else, every SealCheckInterval, the trap and then the seal check.
        private void UpdateDoors(double clipNow)
        {
            if (_senses == null)
                return;

            double ruleNow = RuleNow;
            if (_waitGroup != null)
                StepDoorWait(ruleNow);
            if (_doorOp.Active)
            {
                CheckDoorWork(ruleNow, clipNow);
                return;
            }

            if (IsAfterlifePossessed)
                return;

            if (!Plugin.ModConfig.DoorInteraction.Value)
            {
                if (_trap.Active)
                    DoorEvent(Type05DoorEvent.DoorsOff, "doors-off");
                return;
            }

            if (ruleNow < _doorCheckAt)
                return;

            _doorCheckAt = ruleNow + Type05DoorTuning.SealCheckInterval;
            bool operational = DoorOperational;
            if (operational && !CatchBusy)
                ServeTrap(ruleNow, clipNow);
            if (!_doorOp.Active)
                CheckSeal(ruleNow, operational, clipNow);
        }

        // Host, every frame of an operation: it ends unfinished when doors, or for a seal sealing, are switched off, a
        // catch runs, a leaf is gone (a seal's read absent LeafGoneHold seconds without a break, as a moving leaf reads
        // absent a moment; a cut's read absent once), the door no longer needs the work (a seal's door locked or welded,
        // a cut's neither), a seal's door opened again once shut, or the stage passed its deadline.
        private void CheckDoorWork(double ruleNow, double clipNow)
        {
            Type05Config config = Plugin.ModConfig;
            Type05DoorGroup group = Type05DoorMap.Find(_doorOp.Door);
            bool seal = _doorOp.Mode == Type05DoorMode.Seal;
            if (!config.DoorInteraction.Value)
                DoorEvent(Type05DoorEvent.DoorsOff, "doors-off");
            else if (seal && !config.DoorSealing.Value)
                DoorEvent(Type05DoorEvent.SealingOff, "sealing-off");
            else if (CatchBusy)
                DoorEvent(Type05DoorEvent.CatchBusy, "catch");
            else if (group == null || !group.Spawned || _leafWatch.Gone(_doorOp.Mode, group.LeafPresent, ruleNow))
                DoorEvent(Type05DoorEvent.LeafRemoved, "leaf-removed");
            else if (seal ? group.Locked || group.Welded : !group.Locked && !group.Welded)
                CancelDoorOperation("door-changed");
            else if (seal && (_doorOp.Stage == Type05DoorStage.Position || _doorOp.Stage == Type05DoorStage.Work) && !group.Shut)
                CancelDoorOperation("door-opened");
            else if (_doorOp.Expired(ruleNow))
                CancelDoorOperation("deadline");
            else
                return;

            EndDoorState(false, clipNow);
            StopForSense(DoorNext(), "door", clipNow);
        }

        // Host: what an event does to door work (Type05DoorRules.Effect): the operation ends unfinished, this robot's
        // welds go, the trap ends, the seal grace is forgotten, the closed-door wait ends. The caller moves the robot and
        // writes its phase; a hand-over is raised only while no operation runs.
        private void DoorEvent(Type05DoorEvent doorEvent, string reason)
        {
            Type05DoorEffect effect = Type05DoorRules.Effect(doorEvent, _doorOp.Active ? _doorOp.Mode : Type05DoorMode.None);
            if ((effect & Type05DoorEffect.CancelOperation) != 0)
                CancelDoorOperation(reason);
            if ((effect & Type05DoorEffect.ReleaseWelds) != 0)
                HostReleaseWelds(reason);
            if ((effect & Type05DoorEffect.ClearTrap) != 0)
                ClearTrap(reason);
            if ((effect & Type05DoorEffect.ClearGrace) != 0)
                _sealGrace.Clear();
            if ((effect & Type05DoorEffect.EndWait) != 0 && _waitGroup != null)
                EndDoorWait(reason);
        }

        // Host: the operation ends unfinished and commits nothing: its line, a seal's retry noted when its reason counts,
        // the weld cue stopped while the work runs, the paused search's time given back and a search walk kept for a cut
        // failed.
        private void CancelDoorOperation(string reason)
        {
            if (!_doorOp.Active)
                return;

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-op cancel robot={NetworkObjectId} group={_doorOp.Door} epoch={_doorOp.Epoch} mode={_doorOp.Mode} stage={_doorOp.Stage} reason={reason} committed=false"));
            if (_doorOp.Mode == Type05DoorMode.Seal && Type05DoorRules.CountsAsSealRetry(reason))
                NoteSealRetry(_doorOp.Door);
            if (_doorOp.CueSent && _doorOp.Stage == Type05DoorStage.Work)
                StopCueGroupHost(Type05CueGroup.Weld);
            _doorOp.Cancel();
            _doorOpFromPossession = false;
            ResumeSearchClock();
            SearchCutEnded(false);
        }

        // Host: a seal of door ended unfinished: the door is held off for SealRetryBackoff, or, at the last attempt,
        // refused in the refusal memory at the sighting and the robot's cells.
        private void NoteSealRetry(ulong door)
        {
            double ruleNow = RuleNow;
            bool refused = _sealRetry.Fail(door, ruleNow);
            if (refused && _memory != null)
                _sealRefusals.Refuse((int)door, _memory.ObservationPoint, ToPoint(transform.position), ruleNow);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-retry robot={NetworkObjectId} group={door} attempt={_sealRetry.Attempts} next={_sealRetry.Next:F3} outcome={(refused ? "refused" : "wait")}"));
        }

        // A search door work paused gets the paused time back, within the search's allowance.
        private void ResumeSearchClock()
        {
            double extension = _searchPause.Release(_hunt.Until, RuleNow);
            if (extension > 0.0 && State.SensePhase == Type05SensePhase.Searching)
                _hunt.ExtendSearch(extension);
        }

        // The door fields leave the snapshot, which ends a seal's guard: a robot showing the work, or any other phase
        // but Idle with idle, idles from the pose it shows; else only the fields go.
        private void EndDoorState(bool idle, double clipNow)
        {
            Type05State state = State;
            if (state.Phase == Type05Phase.Welding || (idle && state.Phase != Type05Phase.Idle))
            {
                ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
                WritePhase(Type05ClipPlan.EndDoorOp(Type05ClipPlan.BeginIdle(state, clipNow, fromClip, fromTime)));
                return;
            }

            if (state.DoorOpMode != Type05DoorMode.None || state.DoorOpDoor != 0UL)
                WriteSense(Type05ClipPlan.EndDoorOp(state));
        }

        // Host, from a door step the robot stands in: the operation ends unfinished and the robot idles; the door step
        // takes the sense's next step in the next frame.
        private void AbandonDoorWork(string reason, double clipNow)
        {
            CancelDoorOperation(reason);
            EndDoorState(false, clipNow);
            StandAtDoor(clipNow);
        }

        // Host, at a stun's start during door work: the operation ends unfinished and the robot idles where it stands;
        // the door step takes the sense's next step once the stun is over.
        private void StunDoorWork(double clipNow)
        {
            DoorEvent(Type05DoorEvent.Stun, "stun");
            AbortStep(clipNow);
            EndDoorState(true, clipNow);
            _step = MotionStep.Door;
        }

        // Host, at despawn, round reset and unload: the operation ends unfinished and the trap ends. The cue, the
        // ledger and the snapshot go with the robot on every machine, and ReleaseDoorsHere lets go of its welds and
        // guard there, so nothing is sent from here.
        private void OnNetworkDespawnDoors()
        {
            if (!IsServer)
                return;

            if (_doorOp.Active)
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] door-op cancel robot={NetworkObjectId} group={_doorOp.Door} epoch={_doorOp.Epoch} mode={_doorOp.Mode} stage={_doorOp.Stage} reason=despawn committed=false"));
                _doorOp.Cancel();
            }

            if (_trap.Active)
            {
                LogTrap("released", "despawn");
                _trap.Clear();
            }

            _waitGroup = null;
            _sealRefusals.Clear();
            _sealRetry.Clear();
            _sealLoggedCount = 0;
        }

        // Host: door work begins on group, worked from stand on side: a new epoch, the work's seconds held now, fresh
        // leaf readings, the seal retries started over on another door, a running search paused with its action ended
        // and the sense's head toward the door. The caller moves the robot.
        private void BeginDoorWork(Type05DoorMode mode, Type05DoorCause cause, Type05DoorGroup group, Vector3 stand, float side, double clipNow)
        {
            double ruleNow = RuleNow;
            _doorEpoch++;
            _doorOp.Begin(mode, cause, group.Id, _doorEpoch, Plugin.ModConfig.DoorWorkSeconds.Value, ruleNow);
            _doorOpFromPossession = false;
            _doorStand = stand;
            _doorSide = side;
            _leafWatch.Clear();
            _sealRetry.Begin(group.Id);
            Type05SensePhase sense = State.SensePhase;
            if (sense == Type05SensePhase.Searching)
            {
                _searchPause.Capture(_hunt.Until, ruleNow);
                CancelSearchAction("door", clipNow, true);
            }

            if (sense != Type05SensePhase.None)
            {
                _senseLook = group.Centre;
                _senseHasLook = true;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-op start robot={NetworkObjectId} group={group.Id} epoch={_doorEpoch} mode={mode} cause={cause} duration={_doorOp.Duration:F2} side={side:F0} stand=({stand.x:F2},{stand.y:F2},{stand.z:F2}) sense={sense}"));
        }

        private void EnterDoorStage(Type05DoorStage stage)
        {
            _doorOp.Enter(stage, RuleNow);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-op phase robot={NetworkObjectId} group={_doorOp.Door} epoch={_doorOp.Epoch} phase={stage} at={ServerNow:F3}"));
        }

        // The operation moves the robot from where it stands: the walk to the stand, the close's wait, the turn to the
        // door or the walk away from it.
        private void DoorContinue(double clipNow)
        {
            _senseMove = SenseMove.None;
            Type05DoorGroup group = Type05DoorMap.Find(_doorOp.Door);
            if (group == null)
            {
                AbandonDoorWork("leaf-removed", clipNow);
                return;
            }

            switch (_doorOp.Stage)
            {
                case Type05DoorStage.Approach:
                    if (Vector3.Distance(transform.position, _doorStand) <= Type05BodyTuning.Metres(Type05BodyTuning.ArrivalRadiusUnits))
                    {
                        LeaveApproach(group, clipNow);
                        return;
                    }

                    if (RouteTo(_doorStand) != NavMeshPathStatus.PathComplete)
                    {
                        AbandonDoorWork("no-stand-route", clipNow);
                        return;
                    }

                    WalkForDoor(clipNow);
                    return;
                case Type05DoorStage.Position:
                    FaceDoor(group, clipNow);
                    return;
                case Type05DoorStage.Retreat:
                    Retreat(group, clipNow);
                    return;
                case Type05DoorStage.Work:
                    _step = MotionStep.Door;
                    return;
                default:
                    StandAtDoor(clipNow);
                    return;
            }
        }

        // The operation's walk on the routed path at the walk speed, through the leg's turn; FinishWalk hands it back.
        private void WalkForDoor(double clipNow)
        {
            _legClip = Type05Clip.Walk;
            _walkSpeed = Plugin.ModConfig.WalkSpeed.Value;
            _headLook = Plugin.ModConfig.HeadLook.Value;
            _glanced = false;
            _senseMove = SenseMove.Door;
            BeginLegStats(0);
            _wantedYaw = LegHeading();
            ContinueTurn(clipNow);
        }

        // Idle in place on the door step: the close's wait, or after door work ended until the next frame.
        private void StandAtDoor(double clipNow)
        {
            StopAgent();
            EnterIdle(clipNow);
            _step = MotionStep.Door;
        }

        // At the stand: a seal holds the door from here on, its guard in the snapshot, and shuts it first when any leaf
        // is open or still moving; then the robot turns to the door.
        private void LeaveApproach(Type05DoorGroup group, double clipNow)
        {
            if (_doorOp.Mode == Type05DoorMode.Seal)
            {
                WriteSense(Type05ClipPlan.WithDoorOp(State, _doorOp.Mode, _doorOp.Door, _doorOp.Epoch, 0.0, (float)_doorOp.Duration));
                if (!group.Shut || group.LeafMoving || !group.LeafPresent)
                {
                    EnterDoorStage(Type05DoorStage.Close);
                    group.Close();
                    _doorCloseAt = RuleNow + Type05DoorTuning.DoorRetryInterval;
                    _doorShutAt = double.NaN;
                    StandAtDoor(clipNow);
                    return;
                }
            }

            EnterDoorStage(Type05DoorStage.Position);
            FaceDoor(group, clipNow);
        }

        // The robot turns to face the leaves from its side; TurnDone starts the work.
        private void FaceDoor(Type05DoorGroup group, double clipNow)
        {
            Vector3 facing = group.RoomNormal * -_doorSide;
            _wantedYaw = Mathf.Atan2(facing.x, facing.z) * Mathf.Rad2Deg;
            _senseMove = SenseMove.Door;
            ContinueTurn(clipNow);
        }

        // Facing the door: the work starts at start (clip clock), the robot still, the torch's clip from the pose shown.
        private void DoorFaced(double start)
        {
            EnterDoorStage(Type05DoorStage.Work);
            StopAgent();
            Type05State state = State;
            ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.BeginWelding(state, start, _doorOp.Mode, _doorOp.Door, _doorOp.Epoch, (float)_doorOp.Duration, fromClip, fromTime));
            _step = MotionStep.Door;
        }

        // Host, every frame of the door step: the close waits for the door to shut, asking again each retry interval,
        // and then for its leaf to settle (Type05DoorRules.CloseSettle) before the robot turns to it; the work hands out
        // its cue and ends at its duration, a seal's only while its leaf reads present (Type05DoorRules.WorkCommits).
        // With no operation the sense's next step runs.
        private void StepDoor(double clipNow)
        {
            if (!_doorOp.Active)
            {
                ContinueAfterStop(DoorNext(), clipNow);
                return;
            }

            // CheckDoorWork ends the operation on a missing group in the next frame.
            Type05DoorGroup group = Type05DoorMap.Find(_doorOp.Door);
            if (group == null)
                return;

            double ruleNow = RuleNow;
            switch (_doorOp.Stage)
            {
                case Type05DoorStage.Close:
                    if (!group.Shut)
                    {
                        _doorShutAt = double.NaN;
                        if (ruleNow >= _doorCloseAt)
                        {
                            group.Close();
                            _doorCloseAt = ruleNow + Type05DoorTuning.DoorRetryInterval;
                        }

                        return;
                    }

                    if (double.IsNaN(_doorShutAt))
                        _doorShutAt = ruleNow;
                    bool present = group.LeafPresent;
                    bool moving = group.LeafMoving;
                    string settle = Type05DoorRules.CloseSettle(present, moving, ruleNow - _doorShutAt);
                    if (settle == null)
                        return;

                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] door-settle robot={NetworkObjectId} group={_doorOp.Door} epoch={_doorOp.Epoch} outcome={settle} shut={ruleNow - _doorShutAt:F2} present={Flag(present)} moving={Flag(moving)}"));
                    EnterDoorStage(Type05DoorStage.Position);
                    FaceDoor(group, clipNow);
                    return;
                case Type05DoorStage.Work:
                    if (_doorOp.CueDue(ruleNow))
                        PlayCueHost(WeldCue, group: Type05CueGroup.Weld);
                    if (_doorOp.WorkDone(ruleNow) && Type05DoorRules.WorkCommits(_doorOp.Mode, group.LeafPresent))
                        EndWork(group, clipNow);
                    return;
            }
        }

        // The work's duration passed and its cue stops: a seal commits its weld; a cut backs away before the door opens.
        private void EndWork(Type05DoorGroup group, double clipNow)
        {
            if (_doorOp.CueSent)
                StopCueGroupHost(Type05CueGroup.Weld);
            if (_doorOp.Mode == Type05DoorMode.Seal)
            {
                CommitSeal(group, clipNow);
                return;
            }

            EndDoorState(false, clipNow);
            EnterDoorStage(Type05DoorStage.Retreat);
            Retreat(group, clipNow);
        }

        // The seal's weld commits at the latch edge, the seal retries clear, the trap starts for the sighting's player,
        // the paused search gets its time back and the robot takes the sense's next step.
        private void CommitSeal(Type05DoorGroup group, double clipNow)
        {
            double ruleNow = RuleNow;
            _doorOp.Complete();
            _sealRetry.Clear();
            int weld = HostCommitWeld(group, group.SeamAnchor(transform.position.y));
            LogDoorDone(weld != 0, weld);
            bool fromPossession = _doorOpFromPossession;
            _doorOpFromPossession = false;
            if (weld != 0 && !IsAfterlifePossessed && !fromPossession && _memory != null && _memory.HasObservation)
            {
                _trap.Begin(group.Id, _memory.ObservedSlot, _memory.ObservedClient, ruleNow);
                _trapDueLogged = false;
                LogTrap("wait", "sealed");
            }

            ResumeSearchClock();
            EndDoorState(false, clipNow);
            ContinueAfterStop(DoorNext(), clipNow);
        }

        // A cut backs RetreatPreferred, else RetreatFallback, away from its stand before the door opens; a robot already
        // that far commits at once.
        private void Retreat(Type05DoorGroup group, double clipNow)
        {
            float floorY = transform.position.y;
            float away = group.Depth(transform.position) * _doorSide - group.HalfThickness - Type05DoorTuning.StandDistance;
            if (away >= Type05DoorTuning.RetreatPreferred)
            {
                CommitCut(group, clipNow);
                return;
            }

            if (RetreatRoute(group, floorY, Type05DoorTuning.RetreatPreferred))
            {
                WalkForDoor(clipNow);
                return;
            }

            if (away >= Type05DoorTuning.RetreatFallback)
            {
                CommitCut(group, clipNow);
                return;
            }

            if (RetreatRoute(group, floorY, Type05DoorTuning.RetreatFallback))
            {
                WalkForDoor(clipNow);
                return;
            }

            AbandonDoorWork("no-retreat", clipNow);
        }

        // A complete route, in the walk's path, to the point distance beyond the stand on the operation's side.
        private bool RetreatRoute(Type05DoorGroup group, float floorY, float distance) =>
            DoorPoint(group, _doorSide, floorY, Type05DoorTuning.StandDistance + distance, out Vector3 point)
            && RouteTo(point) == NavMeshPathStatus.PathComplete;

        // The cut commits: the door is unlocked and opened on every machine, a trap on it ends, the paused search gets
        // its time back with the walk the cut stood in for tried again, and the robot takes the sense's next step, which
        // routes its goal again.
        private void CommitCut(Type05DoorGroup group, double clipNow)
        {
            _doorOp.Complete();
            _doorOpFromPossession = false;
            bool cut = HostCommitCut(group);
            LogDoorDone(cut, 0);
            SearchCutEnded(cut);
            if (_trap.Active && _trap.Door == group.Id)
                ClearTrap("cut");
            ResumeSearchClock();
            EndDoorState(false, clipNow);
            ContinueAfterStop(DoorNext(), clipNow);
        }

        // The operation's walk ended (end null at its point): the stage after it, or short of its point the operation
        // ends unfinished.
        private void DoorWalkEnded(string end, double clipNow)
        {
            _step = MotionStep.Door;
            if (!_doorOp.Active)
            {
                ContinueAfterStop(DoorNext(), clipNow);
                return;
            }

            Type05DoorGroup group = Type05DoorMap.Find(_doorOp.Door);
            if (end != null || group == null)
            {
                CancelDoorOperation(end != null ? "walk " + end : "leaf-removed");
                EndDoorState(false, clipNow);
                ContinueAfterStop(DoorNext(), clipNow);
                return;
            }

            if (_doorOp.Stage == Type05DoorStage.Approach)
                LeaveApproach(group, clipNow);
            else
                CommitCut(group, clipNow);
        }

        // The point distance metres from the leaves' face on side, at floorY, snapped to the NavMesh and still on side.
        private bool DoorPoint(Type05DoorGroup group, float side, float floorY, float distance, out Vector3 point)
        {
            point = group.Centre + group.RoomNormal * (side * (group.HalfThickness + distance));
            point.y = floorY;
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, Type05BodyTuning.Metres(NodeSnapUnits), agent.areaMask)
                || group.Depth(hit.position) * side <= group.HalfThickness)
                return false;

            point = hit.position;
            return true;
        }

        // The robot reaches point: it stands within the walk's arrival radius, or has a complete route there.
        private bool DoorReachable(Vector3 point)
        {
            Vector3 position = transform.position;
            if (Vector3.Distance(position, point) <= Type05BodyTuning.Metres(Type05BodyTuning.ArrivalRadiusUnits))
                return true;

            int mask = agent.areaMask;
            return NavMesh.SamplePosition(position, out NavMeshHit from, Type05BodyTuning.Metres(NodeSnapUnits), mask)
                && NavMesh.CalculatePath(from.position, point, mask, _doorPath)
                && _doorPath.status == NavMeshPathStatus.PathComplete;
        }

        // Past the door from side, a complete route goes on to goal.
        private bool FarRoute(Type05DoorGroup group, float side, float floorY, Vector3 goal)
        {
            int mask = agent.areaMask;
            return DoorPoint(group, -side, floorY, FarSideMetres, out Vector3 far)
                && NavMesh.SamplePosition(goal, out NavMeshHit end, Type05BodyTuning.Metres(NodeSnapUnits), mask)
                && NavMesh.CalculatePath(far, end.position, mask, _doorPath)
                && _doorPath.status == NavMeshPathStatus.PathComplete;
        }

        // A cut's stand from side at floorY with a route there, as null, or the reason there is none.
        private string CutStand(Type05DoorGroup group, float side, float floorY, out Vector3 stand)
        {
            if (!DoorPoint(group, side, floorY, Type05DoorTuning.StandDistance, out stand))
                return "no-stand";
            return DoorReachable(stand) ? null : "no-stand-route";
        }

        // A route that came back partial in the walk's path, toward goal: a cuttable door near its end takes the motion
        // over (true); else the caller's failure runs as it was.
        private bool InterceptRoute(NavMeshPathStatus status, Vector3 goal, string site, bool walking, double clipNow)
        {
            if (status != NavMeshPathStatus.PathPartial || !RouteCutAllowed)
                return false;

            int count = ReadCorners(_path);
            return count > 0 && TryRouteCut(_corners[count - 1], goal, site, walking, clipNow);
        }

        // A partial route toward goal ends at end: a locked or welded door within reach of it (never the door of the
        // robot's live trap) whose stand on the robot's side has a route and whose far side has a complete route on to
        // goal is cut. Walking, the walk stops first; standing, the robot goes at once.
        private bool TryRouteCut(Vector3 end, Vector3 goal, string site, bool walking, double clipNow)
        {
            double ruleNow = RuleNow;
            ulong kept = _trap.Active && ruleNow < _trap.Expires ? _trap.Door : 0UL;
            Type05DoorGroup group = Type05DoorMap.RouteDoor(end, kept);
            if (group == null)
                return false;

            float side = group.Depth(end) >= 0f ? 1f : -1f;
            string refusal = CutStand(group, side, end.y, out Vector3 stand);
            if (refusal == null && !FarRoute(group, side, end.y, goal))
                refusal = "far-side-partial";
            if (refusal != null)
            {
                LogRouteRefusal(group, site, refusal, ruleNow);
                return false;
            }

            BeginDoorWork(Type05DoorMode.Cut, group.Welded ? Type05DoorCause.WeldedRoute : Type05DoorCause.LockedRoute, group, stand, side, clipNow);
            if (walking)
                StopForSense(SenseNext.Stand, "door", clipNow);
            else
                DoorContinue(clipNow);
            return true;
        }

        // The work loop reached no stop: a candidate whose route came back partial at a cuttable door is cut toward.
        private bool CutTowardStop(double start)
        {
            if (_pickReachable != 0 || !RouteCutAllowed)
                return false;

            for (int k = 0; k < _candidates.Count; k++)
            {
                if (!_candidatePartial[k])
                    continue;

                int count = ReadCorners(_candidatePaths[k]);
                if (count > 0 && TryRouteCut(_corners[count - 1], ToVector(_candidates[k].Point), "work", false, start))
                    return true;
            }

            return false;
        }

        // Host, each check while up and free of a catch: a trap whose door lost a leaf is dropped; else a fresh look at
        // its player restarts the hold, and once due the robot cuts its door open from its side.
        private void ServeTrap(double ruleNow, double clipNow)
        {
            if (!_trap.Active)
                return;

            Type05DoorGroup group = Type05DoorMap.Find(_trap.Door);
            if (group == null || !group.Spawned || !group.LeafPresent)
            {
                HostDropDoor(_trap.Door, "leaf-removed");
                ClearTrap("leaf-removed");
                return;
            }

            bool valid = ReadTarget(_trap.Slot, _trap.Client, out _) != TargetRead.Lost;
            bool sightingIsTarget = _memory.HasObservation && _memory.ObservedSlot == _trap.Slot && _memory.ObservedClient == _trap.Client;
            double expires = _trap.Expires;
            bool due = _trap.Due(ruleNow, valid, sightingIsTarget, sightingIsTarget ? _memory.ObservationTime : 0.0);
            if (_trap.Expires != expires && ruleNow >= _trapLogAt)
            {
                _trapLogAt = ruleNow + TrapLogSeconds;
                LogTrap("wait", "sight");
            }

            if (!due)
                return;

            if (!_trapDueLogged)
            {
                _trapDueLogged = true;
                LogTrap("cut-due", valid ? "expired" : "target-invalid");
            }

            Vector3 position = transform.position;
            float side = group.Depth(position) >= 0f ? 1f : -1f;
            string refusal = CutStand(group, side, position.y, out Vector3 stand);
            if (refusal != null)
            {
                LogRouteRefusal(group, "trap", refusal, ruleNow);
                return;
            }

            BeginDoorWork(Type05DoorMode.Cut, Type05DoorCause.ExpiredTrap, group, stand, side, clipNow);
            StopForSense(SenseNext.Stand, "door", clipNow);
        }

        // Host: the trap ends, with its line.
        private void ClearTrap(string reason)
        {
            if (!_trap.Active)
                return;

            LogTrap("released", reason);
            _trap.Clear();
            _trapDueLogged = false;
        }

        // Host, from the ledger: a weld of this robot's went (pressed open, cut or dropped); the trap on that door ends.
        // A cut it makes needless ends at its next check.
        partial void OnHostWeldVanished(ulong door, int weldId, string reason)
        {
            if (_trap.Active && _trap.Door == door)
                ClearTrap(reason);
        }

        // Host, every SealCheckInterval with no operation: the seal's rules on the robot's state and its last real
        // sighting, then each candidate door nearest first: not in the grace of a weld players broke, not held off after
        // an unfinished seal, not refused here lately, the sighting and the robot in its room, the geometry, and a stand
        // with a route. The first that passes is sealed.
        private void CheckSeal(double ruleNow, bool operational, double clipNow)
        {
            Type05Config config = Plugin.ModConfig;
            Type05SensePhase sense = State.SensePhase;
            bool sighting = _memory != null && _memory.HasObservation;
            bool senseSeals = sense == Type05SensePhase.Hunting || sense == Type05SensePhase.Searching;
            Type05SealFacts facts = new Type05SealFacts
            {
                DoorsOn = config.DoorInteraction.Value,
                SealingOn = config.DoorSealing.Value,
                TacticsOn = config.SearchTactics.Value,
                Operational = operational,
                OperationActive = _doorOp.Active,
                TrapActive = _trap.Active,
                CatchBusy = CatchBusy,
                Sense = sense,
                HasSighting = sighting,
                SightingTargetValid = sighting && senseSeals && !_trap.Active
                    && ReadTarget(_memory.ObservedSlot, _memory.ObservedClient, out _) != TargetRead.Lost,
                SightingAge = sighting ? ruleNow - _memory.ObservationTime : double.PositiveInfinity,
            };
            if (Type05DoorRules.SealRefusal(facts) != null)
            {
                _sealLoggedCount = 0;
                return;
            }

            Vector3 robot = transform.position;
            int count = Type05DoorMap.SealCandidates(robot, _sealCandidates);
            Type05Point observation = _memory.ObservationPoint;
            Type05Point robotPoint = ToPoint(robot);
            int observedTile = count > 0 ? Type05LevelFacts.TileOf(ToVector(observation)) : -1;
            int robotTile = count > 0 ? Type05LevelFacts.TileOf(robot) : -1;
            for (int i = 0; i < count; i++)
            {
                Type05DoorGroup group = _sealCandidates[i];
                Vector3 stand = robot;
                string reason;
                string hold = Type05DoorRules.SealDoorHold(_sealGrace, _sealRetry, _sealRefusals, group.Id, observation, robotPoint, ruleNow);
                if (hold != null)
                {
                    reason = hold;
                }
                else
                {
                    reason = observedTile != group.RoomTile ? "observation-not-in-room"
                        : robotTile != group.RoomTile ? "robot-not-in-room"
                        : Type05DoorRules.SealGeometry(ToPoint(group.Centre), ToPoint(group.RoomNormal), robotPoint, observation,
                            Plugin.RobotAgentRadius, group.HalfThickness);
                    if (reason == null && CutStand(group, 1f, robot.y, out stand) != null)
                        reason = "no-stand";
                    if (reason != null)
                        _sealRefusals.Refuse((int)group.Id, observation, robotPoint, ruleNow);
                }

                NoteSealCheck(i, group, reason, sense, facts.SightingAge, robot);
                if (reason != null)
                    continue;

                EndSealCheckLog(i + 1);
                BeginDoorWork(Type05DoorMode.Seal, Type05DoorCause.Room, group, stand, 1f, clipNow);
                StopForSense(SenseNext.Stand, "door", clipNow);
                return;
            }

            EndSealCheckLog(count);
        }

        // A candidate's seal check: its line when its outcome differs from the last check's.
        private void NoteSealCheck(int index, Type05DoorGroup group, string reason, Type05SensePhase sense, double sightAge, Vector3 robot)
        {
            string outcome = reason ?? "allowed";
            _sealCheckGroups[index] = group.Id;
            _sealCheckOutcomes[index] = outcome;
            for (int i = 0; i < _sealLoggedCount; i++)
            {
                if (_sealLoggedGroups[i] == group.Id && string.Equals(_sealLoggedOutcomes[i], outcome))
                    return;
            }

            string shown = reason == "grace"
                ? FormattableString.Invariant($"grace-{_sealGrace.SecondsLeft(group.Id, RuleNow):F1}s")
                : reason ?? "-";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-seal-check robot={NetworkObjectId} group={group.Id} sense={sense} target={_memory.ObservedSlot}/{_memory.ObservedClient} sightAge={sightAge:F2} distance={Vector3.Distance(robot, group.Centre):F2} room={group.RoomTile} allow={Flag(reason == null)} reason={shown}"));
        }

        // The check's candidates become the last check's.
        private void EndSealCheckLog(int count)
        {
            for (int i = 0; i < count; i++)
            {
                _sealLoggedGroups[i] = _sealCheckGroups[i];
                _sealLoggedOutcomes[i] = _sealCheckOutcomes[i];
            }

            _sealLoggedCount = count;
        }

        // While door work runs every noise heard is dropped: door work outranks what it would start.
        private void DropNoises()
        {
            if (_hearing == null)
                return;

            double ruleNow = RuleNow;
            while (_hearing.TryDequeue(out Type05Noise noise))
                IgnoreNoise(noise, ruleNow, float.NaN, float.NaN, false, false, "door work");
        }

        // While door work runs the senses only watch: the hunted player, else the holder of the last real sighting, seen
        // now is a real sighting, and the hunt's.
        private void WatchDuringDoorWork(double ruleNow)
        {
            bool hunting = State.SensePhase == Type05SensePhase.Hunting && _hunt.Active;
            int slot;
            ulong clientId;
            if (hunting)
            {
                slot = _hunt.Slot;
                clientId = _hunt.ClientId;
            }
            else if (_memory != null && _memory.HasObservation)
            {
                slot = _memory.ObservedSlot;
                clientId = _memory.ObservedClient;
            }
            else
            {
                return;
            }

            if (ReadTarget(slot, clientId, out TargetReadout target) != TargetRead.Read || !Type05Sight.Visible(target.Sample, _sensesSettings))
                return;

            Type05Point feet = ToPoint(target.Feet);
            if (hunting)
                _hunt.Sighted(feet, ruleNow);
            ActualSighting(slot, clientId, feet, ruleNow);
        }

        /// <summary>
        /// Host, from Type05DoorWatch: the robot touched a closed, unlocked door it may open; the wait for it begins.
        /// False for a door outside the door map (a big door) and for the door the running operation works.
        /// </summary>
        internal bool DoorContact(DoorLock door)
        {
            Type05DoorGroup group = Type05DoorMap.Of(door);
            if (group == null || _senses == null || (_doorOp.Active && group.Id == _doorOp.Door))
                return false;

            _waitGroup = group;
            _waitStart = RuleNow;
            _waitAttempts = 0;
            _waitPicture = group.OpenPicture;
            _doorWait.Begin(_waitStart);
            return true;
        }

        /// <summary>Host, from Type05DoorWatch: the robot left the door's trigger; its wait ends.</summary>
        internal void DoorContactEnded(DoorLock door)
        {
            if (_waitGroup != null && _waitGroup.Contains(door))
                EndDoorWait("left");
        }

        // Host, every frame of a door wait: a door that went, locked or is held ends it; a still door is opened again at
        // the retry times; an open one ends it, and one still shut at the wait's limit stops the walk.
        private void StepDoorWait(double ruleNow)
        {
            Type05DoorGroup group = _waitGroup;
            if (!group.Spawned || !group.LeafPresent || group.Locked || Type05WeldHold.Holds(group.Primary))
            {
                EndDoorWait("held");
                return;
            }

            bool picture = group.OpenPicture;
            bool moved = picture != _waitPicture;
            _waitPicture = picture;
            switch (_doorWait.Step(ruleNow, !group.Shut, moved))
            {
                case Type05DoorWaitStep.Retry:
                    _waitAttempts++;
                    group.Open();
                    LogDoorWait("retry", ruleNow);
                    return;
                case Type05DoorWaitStep.Opened:
                    EndDoorWait("open");
                    return;
                case Type05DoorWaitStep.Timeout:
                    EndDoorWait("timeout");
                    DoorStuck();
                    return;
            }
        }

        private void EndDoorWait(string outcome)
        {
            LogDoorWait(outcome, RuleNow);
            _waitGroup = null;
            if (_doorWatch == null)
                _doorWatch = GetComponentInChildren<Type05DoorWatch>(true);
            _doorWatch?.ClearContact();
        }

        // A closed door stopped the walk: its owner ends it as one that did not arrive, a hunt's as a failed route.
        private void DoorStuck()
        {
            if (_step != MotionStep.Walk)
                return;

            if (_senseMove == SenseMove.Hunt)
                HuntRouteFailed(RuleNow);
            EndWalk("door stuck");
        }

        // A real sighting the seal reads: at most one line a second for the same player.
        private void LogObservation(int slot, ulong clientId, double ruleNow)
        {
            if (slot == _observationLogSlot && clientId == _observationLogClient && ruleNow < _observationLogAt + ObservationLogSeconds)
                return;

            _observationLogSlot = slot;
            _observationLogClient = clientId;
            _observationLogAt = ruleNow;
            Type05Point point = _memory.ObservationPoint;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-observation robot={NetworkObjectId} target={slot}/{clientId} point=({point.X:F2},{point.Y:F2},{point.Z:F2}) seen={ruleNow:F3} source=sight"));
        }

        private void LogTrap(string action, string reason)
        {
            bool sighted = _memory != null && _memory.HasObservation && _memory.ObservedSlot == _trap.Slot && _memory.ObservedClient == _trap.Client;
            string lastSight = sighted ? _memory.ObservationTime.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "-";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-trap robot={NetworkObjectId} group={_trap.Door} target={_trap.Slot}/{_trap.Client} lastSight={lastSight} expires={_trap.Expires:F3} action={action} reason={reason}"));
        }

        private void LogDoorDone(bool committed, int weld)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-op done robot={NetworkObjectId} group={_doorOp.Door} epoch={_doorOp.Epoch} mode={_doorOp.Mode} cause={_doorOp.Cause} weld={weld} committed={Flag(committed)}"));
        }

        private void LogRouteRefusal(Type05DoorGroup group, string site, string reason, double ruleNow)
        {
            if (group.Id == _routeLogGroup && string.Equals(reason, _routeLogReason) && ruleNow < _routeLogAt + RouteLogSeconds)
                return;

            _routeLogGroup = group.Id;
            _routeLogReason = reason;
            _routeLogAt = ruleNow;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-op refused robot={NetworkObjectId} group={group.Id} site={site} reason={reason}"));
        }

        private void LogDoorWait(string outcome, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-wait robot={NetworkObjectId} group={_waitGroup.Id} elapsed={ruleNow - _waitStart:F2} attempt={_waitAttempts} outcome={outcome}"));
        }
    }
}
