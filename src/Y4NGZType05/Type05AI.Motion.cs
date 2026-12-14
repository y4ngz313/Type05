using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // The host's step inside the phase every machine sees. Clip ends, the glance's end and the stop hold are on the
        // clip clock (ServerNow); every other wait is on the rule clock (RuleNow).
        private enum MotionStep
        {
            // Dormant or waking: no loop yet.
            Asleep,
            // Idle until the next pick.
            Retry,
            // Idle, the head toward the leg's heading, before the turn.
            Glance,
            // A turn clip.
            Turn,
            // Idle, the transform turning toward the leg's heading.
            SmoothTurn,
            // Idle until the replaced body's carve has left the NavMesh under the robot.
            HoleWait,
            // Walking the leg.
            Walk,
            // Still Walking, the agent braking, until it settles.
            Settle,
            // Still Walking, stopped and sent, while a client's smoothed position catches up.
            Hold,
            // A work clip.
            Work,
            // Idle, stopped for a sense: the investigation's hold, the verify, a hunt waiting for a route, the search's
            // listen, clear, inspects, holds and pauses, or an ambush's wait.
            SenseStand,
            // Door work standing: the close's wait or the work; with no operation, the sense's next step.
            Door,
            // Idle after a work stint, until the work hand-over is due.
            HandoverWait,
        }

        // What follows a sense's stop: standing for the sense (the stand step runs whichever sense is on), the hunt's
        // next leg, or the work loop's fresh stop.
        private enum SenseNext : byte
        {
            None,
            Stand,
            FreshStop,
            Hunt,
        }

        // Whose the current turn or walk is: the work loop's, a sense's turn that returns to the stand (toward a
        // glimpse, along a search's flight or a search's own turn), the walk to the clue, a hunt leg, a search walk, or
        // door work's walk or turn.
        private enum SenseMove : byte
        {
            None,
            Turn,
            Walk,
            Hunt,
            Search,
            Door,
        }

        // One turn, from its first clip or smooth turn to the heading or its stop, for its log line: the yaw messages
        // vanilla sent and the snapshot writes, both counted on the host.
        private struct TurnTrace
        {
            public bool Open;
            public bool Sense;
            public int Clips;
            public bool Smooth;
            public float StartYaw;
            public float EndYaw;
            public float WantedYaw;
            public int Messages;
            public int Writes;
        }

        // One leg's numbers for its log line, on the rule clock: Start at the pick, WalkStart when Walking begins, End
        // when the robot has stopped and its pose is sent (or when its walk is refused). The hold after End is counted
        // apart; distance, speeds and OffMeshLink (the agent on an off-mesh link in any frame) cover walking and
        // braking only.
        private struct LegStats
        {
            public int Number;
            public int Stop;
            public int Target;
            public double Start;
            public double WalkStart;
            public double End;
            public float Distance;
            public Vector3 LastPosition;
            public float MaxSpeed;
            public float CornerMinSpeed;
            public float FullSpeedSeconds;
            public int PhaseWrites;
            public int AnchorWrites;
            public int LookWrites;
            public int SenseWrites;
            public int NearestBody;
            public float NearestDistance;
            public bool OffMeshLink;
        }

        // The walk clip of the current leg: walk_01 for the work loop, a clue and a search, a chase start or gait for a
        // hunt.
        private Type05Clip _legClip = Type05Clip.Walk;

        // The corner buffer starts with this many slots and doubles whenever a path fills it.
        private const int InitialCornerCapacity = 64;

        // A sampled node, and the robot itself, snap to the NavMesh within this many addon units.
        private const float NodeSnapUnits = 64f;

        // The first walk waits, at most FirstWalkWaitSeconds, for NavMesh within FirstWalkProbe metres of the robot.
        private const float FirstWalkProbe = 0.1f;
        private const float FirstWalkWaitSeconds = 2f;

        // A walk's end stays Walking until the agent is slower than SettleSpeed or SettleSeconds pass.
        private const float SettleSpeed = 0.05f;
        private const float SettleSeconds = 0.3f;

        // After a walk's forced send the phase stays Walking for this many of vanilla's position smoothing times
        // (syncMovementSpeed), so a client's smoothed position has arrived before the next clip starts.
        private const float WalkHoldSmoothings = 3f;

        // A corner is passed within this planar distance, or once the robot is beyond it along the path.
        private const float CornerPassRadius = 0.25f;

        // A flat direction, to a leg's heading corner or to the look point, needs at least this length.
        private const float MinDirectionDistance = 0.1f;

        // The leg log's full speed is this share of the walk speed.
        private const float FullSpeedShare = 0.95f;

        // Host only, created when the robot's first loop starts.
        private System.Random _random;
        private Type05WorkLoop _loop;
        private NavMeshPath _path;
        private NavMeshPath[] _candidatePaths;
        // The last pick's candidates whose route came back partial, and how many had a complete one.
        private bool[] _candidatePartial;
        private int _pickReachable;
        private List<Type05StopCandidate> _candidates;
        private List<int> _nodesInRange;
        private List<int> _sampleOrder;
        private Vector3[] _corners;
        private List<Type05Point> _ahead;

        private MotionStep _step;
        // The rule-clock start of the Retry, SmoothTurn, HoleWait and Settle waits.
        private double _stepStart;
        // The clip-clock ends of the glance and of the stop hold.
        private double _glanceEnd;
        private double _holdEnd;
        private int _cornerCount;
        private int _cornerCursor;
        private Vector3 _stop;
        private Vector3 _lastStop;
        private float _wantedYaw;
        private float _walkSpeed;
        private bool _headLook;
        private bool _glanced;
        // Why the walk ends without its stop, or null when it arrived.
        private string _walkEnd;
        private double _deadline;
        private float _cornerFactor;
        private double _cornerSampleAt;
        private double _lastAnchorWrite;
        private double _lastLookWrite;
        private bool _noStopLogged;
        // A forced send left the yaw for the next base.Update to send.
        private bool _yawSendForced;
        private LegStats _leg;
        private SenseMove _senseMove;
        // A walk a sense stopped: what FinishWalk runs in place of the work loop's end of the leg.
        private SenseNext _walkDropped;
        // The open turn, and a closed one whose last forced yaw send goes out in the next base.Update.
        private TurnTrace _turn;
        private TurnTrace _closingTurn;

        // Host, every frame after base.Update: a live catch's guard, a depleted or destroyed robot's hand-over, then a damage
        // phase, a stun, a hand-over's wake or a catch's attack, which end the frame here; else door work, the senses, whose
        // noises or hunt may start a hand-over (the hunt also a catch) that ends the frame too, the director's orders, the
        // hand-overs' checks, then the work loop's, a sense's or door work's step. A held mind (Dormant), a robot in its
        // first wake and a client do nothing here.
        private void UpdateMotion()
        {
            if (!IsServer || !IsSpawned)
                return;

            // base.Update, earlier this frame, sent any yaw a forced send left for it.
            _yawSendForced = false;
            if (_closingTurn.Open)
                LogTurn();
            double clipNow = ServerNow;
            // A stun ends a live catch and a recovery runs to its end in every phase, a flinch's included.
            GuardCatch(clipNow);
            UpdateDepletionHandover(clipNow);
            // Damage owns a hurt, the shutdown, a reboot's wake and the death: no senses, no step. A stun holds the rest,
            // but a running inspect's scan sound still plays when the clip reaches the scan, as its picture shows.
            if (UpdateDamage(clipNow))
                return;
            if (UpdateStun(clipNow))
            {
                if (_searchAct == SearchAct.Inspect)
                    PlayDueScanCue(clipNow);
                return;
            }
            if (UpdateHandoverWake(clipNow))
                return;
            // A catch owns its attack clip.
            if (UpdateCatch(clipNow))
                return;
            UpdateDoors(clipNow);
            if (IsAfterlifePossessed)
            {
                StepPossessedMotion(clipNow);
                return;
            }
            UpdateSenses(clipNow);
            if (State.Phase == Type05Phase.Attacking || _handoverWake)
                return;
            // The director's orders reach the robot only here, after its senses and outside a catch.
            StepDirector(clipNow);
            if (UpdateHandover(clipNow))
                return;
            switch (_step)
            {
                case MotionStep.Asleep:
                    Type05State state = State;
                    float wakeLength = Plugin.ClipLengths[(int)Type05Clip.Wake];
                    if (Type05ClipPlan.WakeDone(state, clipNow, wakeLength))
                        StartLoop(state.ClipStartTime + wakeLength);
                    break;
                case MotionStep.Retry:
                    if (RuleNow >= _stepStart + Type05BodyTuning.NoStopRetrySeconds)
                    {
                        if (_loop.Done == 0)
                            BeginLoop();
                        NextStop(clipNow);
                    }

                    break;
                case MotionStep.Glance:
                    if (clipNow >= _glanceEnd)
                        ContinueTurn(_glanceEnd);
                    break;
                case MotionStep.Turn:
                    UpdateTurn(clipNow);
                    break;
                case MotionStep.SmoothTurn:
                    UpdateSmoothTurn(clipNow);
                    break;
                case MotionStep.HoleWait:
                    if (NavMeshUnderRobot() || RuleNow - _stepStart >= FirstWalkWaitSeconds)
                        BeginWalk(clipNow);
                    break;
                case MotionStep.Walk:
                    if (_senseMove == SenseMove.Hunt)
                    {
                        UpdateHuntLeg(clipNow);
                        break;
                    }

                    if (_senseMove == SenseMove.Search)
                    {
                        UpdateSearchWalk();
                        break;
                    }

                    UpdateWalk();
                    if (_step == MotionStep.Walk && _senseMove == SenseMove.Walk && _senses.Investigating)
                        StepInvestigation(clipNow, false);
                    break;
                case MotionStep.Settle:
                    UpdateSettle(clipNow);
                    break;
                case MotionStep.Hold:
                    if (clipNow >= _holdEnd)
                        FinishWalk(clipNow);
                    break;
                case MotionStep.Work:
                    UpdateWork(clipNow);
                    break;
                case MotionStep.SenseStand:
                    if (_senses.Investigating)
                        StepInvestigation(clipNow, false);
                    else if (State.SensePhase == Type05SensePhase.Hunting)
                        StepHuntStand(clipNow);
                    else if (State.SensePhase == Type05SensePhase.Searching)
                        StepSearch(clipNow);
                    break;
                case MotionStep.Door:
                    StepDoor(clipNow);
                    break;
                case MotionStep.HandoverWait:
                    break;
            }

            UpdateWalkAnchor();
        }

        // Once per robot, at the end of its first wake or at a depletion during it while it keeps a ledger: one Random,
        // the reused path buffers, the search's world and plan, the director and the senses' minds, all of which a reboot
        // keeps. It writes no state and starts no sense tick or step.
        private void PrepareMind()
        {
            if (_loop != null)
                return;

            int seed = StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0;
            _random = new System.Random(unchecked(seed * 397 ^ (int)NetworkObjectId));
            _loop = new Type05WorkLoop();
            _path = new NavMeshPath();
            _candidatePaths = new NavMeshPath[Type05BodyTuning.StopSamples];
            for (int i = 0; i < _candidatePaths.Length; i++)
                _candidatePaths[i] = new NavMeshPath();
            _candidatePartial = new bool[Type05BodyTuning.StopSamples];
            _doorPath = new NavMeshPath();
            int nodes = allAINodes != null ? allAINodes.Length : 0;
            _candidates = new List<Type05StopCandidate>(Type05BodyTuning.StopSamples);
            _nodesInRange = new List<int>(nodes);
            _sampleOrder = new List<int>(nodes);
            _corners = new Vector3[InitialCornerCapacity];
            _ahead = new List<Type05Point>(InitialCornerCapacity + 1);
            _world = new Type05SearchWorld(agent, NetworkObjectId);
            _plan = new Type05SearchPlan(_world, _memory, _personality);
            CreateDirector();
            CreateSenses();
            if (_ledger != null)
                LogInvariant(RuleNow);
        }

        // After a wake clip, the first wake's or a reboot's: the mind when it is not set up yet, then the senses and a
        // fresh loop, whose first move investigates a noise heard during the wake clip when there was one.
        private void StartLoop(double start)
        {
            PrepareMind();
            StartSenses();
            BeginLoop();
            if (!StartPendingNoise(start))
                NextStop(start);
        }

        private void BeginLoop()
        {
            _lastStop = transform.position;
            _loop.Begin(ToPoint(_lastStop), _random);
        }

        // Picks the next stop, a withdrawal's point while one lasts, else a sampled node, and starts its leg at start
        // (clip clock). With none, a loop that has reached a stop ends early: the work hand-over waits, else a new loop
        // begins where the robot stands; with no stop reachable a door in the way of one is cut; a loop that has reached
        // none idles and retries.
        private void NextStop(double start)
        {
            _withdrawLeg = WithdrawalStop();
            bool found = _withdrawLeg || PickStop();
            if (!found && _loop.NoStopDelay <= 0f)
            {
                if (ScheduleWorkHandover(start))
                    return;
                BeginLoop();
                found = PickStop();
            }

            if (found)
            {
                StartLeg(start);
                return;
            }

            if (CutTowardStop(start))
                return;

            // Picks fail quietly from here until one succeeds. The robot idles with no path, so a path a hunt or a search
            // held ends here.
            _noStopLogged = true;
            StopAgent();
            EnterIdle(start);
            _step = MotionStep.Retry;
            _stepStart = RuleNow;
        }

        // Paths only to a sample of the nodes in range, each snapped to the NavMesh; the chosen one's path is the leg's.
        private bool PickStop()
        {
            long started = System.Diagnostics.Stopwatch.GetTimestamp();
            Vector3 position = transform.position;
            int mask = agent.areaMask;
            float snap = Type05BodyTuning.Metres(NodeSnapUnits);
            float search = Type05BodyTuning.Metres(Type05BodyTuning.StopSearchUnits);
            int reachable = 0;
            _nodesInRange.Clear();
            _candidates.Clear();
            if (allAINodes != null && NavMesh.SamplePosition(position, out NavMeshHit from, snap, mask))
            {
                for (int i = 0; i < allAINodes.Length; i++)
                {
                    if (allAINodes[i] != null && Vector3.Distance(allAINodes[i].transform.position, position) <= search)
                        _nodesInRange.Add(i);
                }

                Type05WorkLoop.SampleOrder(_nodesInRange.Count, _random, _sampleOrder);
                for (int k = 0; k < _sampleOrder.Count; k++)
                {
                    Vector3 node = allAINodes[_nodesInRange[_sampleOrder[k]]].transform.position;
                    float length = float.NaN;
                    if (NavMesh.SamplePosition(node, out NavMeshHit hit, snap, mask))
                    {
                        node = hit.position;
                        NavMeshPath path = _candidatePaths[k];
                        bool routed = NavMesh.CalculatePath(from.position, node, mask, path);
                        if (routed && path.status == NavMeshPathStatus.PathComplete)
                        {
                            length = PathLength(path);
                            reachable++;
                        }

                        _candidatePartial[k] = routed && path.status == NavMeshPathStatus.PathPartial;
                    }
                    else
                    {
                        _candidatePartial[k] = false;
                    }

                    _candidates.Add(new Type05StopCandidate(ToPoint(node), length));
                }
            }

            _pickReachable = reachable;
            Vector3 forward = transform.forward;
            int chosen = _loop.Choose(_candidates, ToPoint(position), forward.x, forward.z, RuleNow);
            double ms = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (chosen < 0)
            {
                if (!_noStopLogged)
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] pick found no stop in {ms:F2} ms: {_nodesInRange.Count} nodes in range, {_candidates.Count} tried, {reachable} reachable; loop {_loop.Done}/{_loop.Target} {(_loop.NoStopDelay <= 0f ? "ends early" : "idles and retries")}"));
                return false;
            }

            _noStopLogged = false;
            (_path, _candidatePaths[chosen]) = (_candidatePaths[chosen], _path);
            _stop = ToVector(_candidates[chosen].Point);
            _cornerCount = ReadCorners(_path);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] pick stop {_loop.Done + 1}/{_loop.Target} in {ms:F2} ms: {_nodesInRange.Count} nodes in range, {_candidates.Count} tried, {reachable} reachable, chose ({_stop.x:F2}, {_stop.y:F2}, {_stop.z:F2}) path {_candidates[chosen].PathLength:F2} m"));
            return true;
        }

        private float PathLength(NavMeshPath path)
        {
            int count = ReadCorners(path);
            float length = 0f;
            for (int i = 1; i < count; i++)
                length += Vector3.Distance(_corners[i - 1], _corners[i]);
            return length;
        }

        // Reads every corner of path into the corner buffer. A path that fills the buffer may have more corners, so the
        // buffer, and the walk's look-ahead list with it, doubles and the path is read again; this runs only while
        // picking a stop or routing a sense's walk.
        private int ReadCorners(NavMeshPath path)
        {
            int count = path.GetCornersNonAlloc(_corners);
            while (count == _corners.Length)
            {
                _corners = new Vector3[_corners.Length * 2];
                _ahead.Capacity = _corners.Length + 1;
                count = path.GetCornersNonAlloc(_corners);
            }

            return count;
        }

        // Standing: a head glance toward the leg's heading when the turn is large enough and head look is on, then the
        // turn clips, the smooth turn and the walk.
        private void StartLeg(double start)
        {
            BeginLegStats(_loop.Done + 1);
            _legClip = Type05Clip.Walk;
            _walkSpeed = Plugin.ModConfig.WalkSpeed.Value;
            _headLook = Plugin.ModConfig.HeadLook.Value;
            _wantedYaw = LegHeading();
            float turn = Mathf.DeltaAngle(transform.eulerAngles.y, _wantedYaw);
            _glanced = _headLook && Type05TurnPlan.NeedsGlance(turn);
            if (!_glanced)
            {
                ContinueTurn(start);
                return;
            }

            // The head leads the turn, at most LookMaxYaw round from the body's forward toward the turn's side.
            float glanceYaw = transform.eulerAngles.y + Mathf.Clamp(turn, -Type05BodyTuning.LookMaxYaw, Type05BodyTuning.LookMaxYaw);
            Vector3 look = eye.position + Quaternion.Euler(0f, glanceYaw, 0f) * Vector3.forward * Type05BodyTuning.LookWriteReach;
            Type05State state = State;
            if (state.Phase == Type05Phase.Idle)
            {
                WriteLook(Type05ClipPlan.WithLook(state, true, look.x, look.y, look.z));
            }
            else
            {
                ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
                WritePhase(Type05ClipPlan.WithLook(Type05ClipPlan.BeginIdle(state, start, fromClip, fromTime), true, look.x, look.y, look.z));
            }

            _lastLookWrite = RuleNow;
            _glanceEnd = start + Type05BodyTuning.GlanceSeconds;
            PlayCueHost(LookingCue, PersonalityLookVolume, group: Type05CueGroup.Personality);
            _step = MotionStep.Glance;
        }

        // The yaw toward the path's first corner away from the robot; the current yaw when every corner is underfoot.
        private float LegHeading()
        {
            Vector3 position = transform.position;
            for (int i = 1; i < _cornerCount; i++)
            {
                Vector3 offset = _corners[i] - position;
                if (Planar(offset) > MinDirectionDistance)
                    return Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            }

            return transform.eulerAngles.y;
        }

        // A leg's log numbers from now; stop is the work stop it walks to, or 0 for a clue.
        private void BeginLegStats(int stop)
        {
            _leg = new LegStats
            {
                Number = _leg.Number + 1,
                Stop = stop,
                Target = _loop.Target,
                Start = RuleNow,
                CornerMinSpeed = float.PositiveInfinity,
                FullSpeedSeconds = -1f,
                NearestBody = Type05State.NoBody,
                NearestDistance = float.PositiveInfinity,
            };
        }

        // A turn clip per step of the remaining turn, then the smooth turn, then the walk, from start (clip clock).
        private void ContinueTurn(double start)
        {
            float yaw = transform.eulerAngles.y;
            float remaining = Mathf.DeltaAngle(yaw, _wantedYaw);
            if (Type05TurnPlan.NeedsClip(remaining))
            {
                OpenTurn(yaw, true);
                float step = Type05TurnPlan.Step(remaining);
                Type05Clip clip = Type05TurnPlan.ClipFor(step);
                Type05State state = State;
                ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
                WritePhase(Type05ClipPlan.BeginTurning(state, start, clip, yaw, step, fromClip, fromTime));
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] turn {Type05ClipPlan.StateName(clip)} {step:F1} deg from yaw {yaw:F1} toward {_wantedYaw:F1} (remaining {remaining:F1} deg)"));
                _step = MotionStep.Turn;
                return;
            }

            if (Mathf.Abs(remaining) >= Type05BodyTuning.SmoothTurnDone)
            {
                OpenTurn(yaw, false);
                EnterIdle(start);
                _step = MotionStep.SmoothTurn;
                _stepStart = RuleNow;
                return;
            }

            TurnDone(start);
        }

        // At the clip's end the yaw is exactly the turn's, sent at once, and the remaining turn is checked again.
        private void UpdateTurn(double clipNow)
        {
            Type05State state = State;
            double end = state.ClipStartTime + Plugin.ClipLengths[state.Clip];
            if (clipNow < end)
                return;

            transform.rotation = Quaternion.Euler(0f, state.TurnYaw + state.TurnStep, 0f);
            ForceTransformSend();
            ContinueTurn(end);
        }

        // Vanilla's yaw send carries the smooth turn; its end is sent at once.
        private void UpdateSmoothTurn(double clipNow)
        {
            float yaw = transform.eulerAngles.y;
            if (Mathf.Abs(Mathf.DeltaAngle(yaw, _wantedYaw)) >= Type05BodyTuning.SmoothTurnDone
                && RuleNow - _stepStart < Type05BodyTuning.SmoothTurnMaxSeconds)
            {
                float turned = Mathf.MoveTowardsAngle(yaw, _wantedYaw, Type05BodyTuning.StandingTurnRate * Time.deltaTime);
                transform.rotation = Quaternion.Euler(0f, turned, 0f);
                return;
            }

            ForceTransformSend();
            TurnDone(clipNow);
        }

        // The heading is reached: the turn closes; door work's turn to the door starts the work, a sense's turn returns
        // to the stand, any other walks its leg.
        private void TurnDone(double start)
        {
            CloseTurn();
            if (_senseMove == SenseMove.Door && _doorOp.Stage == Type05DoorStage.Position)
            {
                _senseMove = SenseMove.None;
                DoorFaced(start);
                return;
            }

            if (_senseMove != SenseMove.Turn)
            {
                StartWalk(start);
                return;
            }

            _senseMove = SenseMove.None;
            StandForSense(start);
        }

        // The first walk waits, idle, for the replaced body's carve to leave the NavMesh under the robot.
        private void StartWalk(double start)
        {
            if (agent.updatePosition || NavMeshUnderRobot())
            {
                BeginWalk(start);
                return;
            }

            EnterIdle(start);
            _step = MotionStep.HoleWait;
            _stepStart = RuleNow;
        }

        private bool NavMeshUnderRobot() => NavMesh.SamplePosition(transform.position, out _, FirstWalkProbe, agent.areaMask);

        private void BeginWalk(double start)
        {
            agent.speed = 0f;
            string refused = null;
            if (!agent.updatePosition && !PlaceAgent(_step == MotionStep.HoleWait ? (float)(RuleNow - _stepStart) : 0f))
                refused = "warp failed";
            else if (!agent.isOnNavMesh || !agent.SetPath(_path))
                refused = "path refused";

            if (refused != null)
            {
                // The robot has not moved, so nothing needs a hold.
                StopAgent();
                EnterIdle(start);
                if (_senseMove == SenseMove.Walk)
                {
                    // A refused walk to the clue ends its route: the investigation searches, never retrying the clue.
                    _leg.End = RuleNow;
                    LogLeg(refused);
                    _senseMove = SenseMove.None;
                    _step = MotionStep.SenseStand;
                    StepInvestigation(start, true);
                    return;
                }

                if (_senseMove == SenseMove.Door)
                {
                    // A refused door walk ends its operation unfinished.
                    _leg.End = RuleNow;
                    LogLeg(refused);
                    _senseMove = SenseMove.None;
                    DoorWalkEnded(refused, start);
                    return;
                }

                if (_senseMove == SenseMove.Hunt || _senseMove == SenseMove.Search)
                {
                    // A refused hunt leg is a route that failed; a refused search walk is a failed approach.
                    SenseMove move = _senseMove;
                    _leg.End = RuleNow;
                    LogLeg(refused);
                    _senseMove = SenseMove.None;
                    _step = MotionStep.SenseStand;
                    if (move == SenseMove.Hunt)
                        HuntRouteFailed(RuleNow);
                    else
                        SearchWalkEnded(refused, start);
                    return;
                }

                // Retried after a pause rather than at once, so a robot off the NavMesh cannot pick stop after stop in one
                // frame; a first walk runs the NavMesh check and the warp again. EnterIdle writes nothing when the robot
                // already idles, so a glance's target would outlive its leg.
                ClearLook();
                _loop.Skip(ToPoint(_stop), RuleNow);
                _leg.End = RuleNow;
                LogLeg(refused);
                _step = MotionStep.Retry;
                _stepStart = RuleNow;
                return;
            }

            agent.isStopped = false;
            agent.updateRotation = true;
            _cornerCursor = 1;
            _cornerFactor = 1f;
            double ruleNow = RuleNow;
            _cornerSampleAt = ruleNow;
            // A hunt leg has no deadline: it runs until the hunt stops it. A search step's walk ends at the time its step
            // set; the walk to the search's point, like every other, at its approach deadline, which a door walk's
            // approach stage keeps to.
            _deadline = _senseMove == SenseMove.Hunt
                ? double.PositiveInfinity
                : _senseMove == SenseMove.Search && _searchWalk != SearchWalk.Travel
                    ? _searchWalkUntil
                    : ruleNow + Type05Gait.ApproachDeadline(Vector3.Distance(transform.position, _stop), _walkSpeed);
            if (_senseMove == SenseMove.Door)
                _doorOp.AllowApproachWalk(_deadline - ruleNow, ruleNow);
            _leg.WalkStart = ruleNow;
            _leg.LastPosition = transform.position;
            Type05State state = State;
            ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
            Type05State walking = Type05ClipPlan.BeginWalking(state, start, _legClip, fromClip, fromTime, 0f, 0f);
            // Only this leg's own glance carries into its walk; the walking look then sets a fresh target.
            WritePhase(_glanced ? walking : Type05ClipPlan.WithLook(walking, false, 0f, 0f, 0f));
            _lastAnchorWrite = ruleNow;
            _step = MotionStep.Walk;
        }

        // updatePosition stays off until a warp succeeds, so the agent never snaps the robot to the edge of the body's
        // carve and never moves it to a stale simulated position when the property turns on; from then the agent moves
        // the robot for its life. A failed warp leaves the robot where it stands.
        private bool PlaceAgent(float waited)
        {
            Vector3 position = transform.position;
            if (!agent.Warp(position))
            {
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] first walk: warp failed after {waited:F2} s waiting for the NavMesh; the robot stays at ({position.x:F2}, {position.y:F2}, {position.z:F2})"));
                return false;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] first walk: warp placed after {waited:F2} s waiting for the NavMesh; transform to agent offset {Vector3.Distance(position, agent.nextPosition):F3} m"));
            agent.updatePosition = true;
            return true;
        }

        // A hunt leg calls this only on a complete path and has no deadline; it ends neither at the path's end nor on
        // a lost path, which the hunt rebuilds.
        private void UpdateWalk()
        {
            // Only a complete route reaches the stop; a partial one ends the leg like a lost one.
            if (!agent.isOnNavMesh || !agent.hasPath || agent.pathStatus != NavMeshPathStatus.PathComplete)
            {
                EndWalk(agent.pathStatus == NavMeshPathStatus.PathPartial ? "path partial" : "path invalid");
                return;
            }

            double ruleNow = RuleNow;
            if (ruleNow >= _deadline)
            {
                EndWalk("deadline");
                return;
            }

            Vector3 position = transform.position;
            float speed = Planar(agent.velocity);
            TrackLeg(ruleNow, position, speed);
            AdvanceCornerCursor(position);
            float remaining = RemainingPath(position);
            // The agent adjusts its corridor and may replace the path; its own remaining distance on its complete path,
            // once known and finite, wins when it is shorter than the cached corners give.
            if (!agent.pathPending && agent.remainingDistance < remaining)
                remaining = agent.remainingDistance;
            if (_senseMove != SenseMove.Hunt && remaining <= Type05BodyTuning.Metres(Type05BodyTuning.ArrivalRadiusUnits))
            {
                EndWalk(null);
                return;
            }

            _ahead.Clear();
            _ahead.Add(ToPoint(position));
            for (int i = _cornerCursor; i < _cornerCount; i++)
                _ahead.Add(ToPoint(_corners[i]));

            if (ruleNow >= _cornerSampleAt)
            {
                _cornerSampleAt = ruleNow + Type05BodyTuning.CornerInterval;
                Type05Point near = Type05Gait.PointAlong(_ahead, Type05BodyTuning.Metres(Type05BodyTuning.CornerNearUnits));
                Type05Point far = Type05Gait.PointAlong(_ahead, Type05Gait.FarSample(speed));
                _cornerFactor = Type05Gait.CornerFactor(Type05Gait.CornerAngle(_ahead[0], near, far));
            }

            Vector3 forward = transform.forward;
            Vector3 desired = agent.desiredVelocity;
            float heading = Type05Gait.HeadingFactor(Type05Point.PlanarAngle(forward.x, forward.z, desired.x, desired.z));
            agent.speed = Type05Gait.TargetSpeed(_walkSpeed, _cornerFactor, heading, remaining);
            // A sense's look owns the head while it runs.
            if (_headLook && _senseMove == SenseMove.None)
                UpdateWalkLook(ruleNow, forward);
        }

        // The cursor is the next corner to reach.
        private void AdvanceCornerCursor(Vector3 position)
        {
            while (_cornerCursor < _cornerCount - 1)
            {
                Vector3 corner = _corners[_cornerCursor];
                Vector3 leg = corner - _corners[_cornerCursor - 1];
                Vector3 offset = position - corner;
                if (Planar(offset) > CornerPassRadius && leg.x * offset.x + leg.z * offset.z < 0f)
                    return;
                _cornerCursor++;
            }
        }

        // The path length left from the robot through the remaining cached corners.
        private float RemainingPath(Vector3 position)
        {
            float remaining = Vector3.Distance(position, _corners[_cornerCursor]);
            for (int i = _cornerCursor + 1; i < _cornerCount; i++)
                remaining += Vector3.Distance(_corners[i - 1], _corners[i]);
            return remaining;
        }

        // The head looks at the path LookAheadUnits ahead at eye height; the written target lies LookWriteReach
        // along that flat direction, rewritten when it drifts and never toward a point too far round.
        private void UpdateWalkLook(double ruleNow, Vector3 forward)
        {
            if (ruleNow - _lastLookWrite < Type05BodyTuning.LookWriteMinSeconds)
                return;

            Vector3 eyePosition = eye.position;
            Type05Point ahead = Type05Gait.PointAlong(_ahead, Type05BodyTuning.Metres(Type05BodyTuning.LookAheadUnits));
            Vector3 toAhead = new Vector3(ahead.X - eyePosition.x, 0f, ahead.Z - eyePosition.z);
            if (toAhead.sqrMagnitude < MinDirectionDistance * MinDirectionDistance)
                return;

            Type05State state = State;
            if (!Type05HeadLook.TargetAllowed(Type05Point.PlanarAngle(forward.x, forward.z, toAhead.x, toAhead.z)))
            {
                if (state.HasLookTarget)
                {
                    WriteLook(Type05ClipPlan.WithLook(state, false, 0f, 0f, 0f));
                    _lastLookWrite = ruleNow;
                }

                return;
            }

            Type05Point wanted = new Type05Point(ahead.X, eyePosition.y, ahead.Z);
            if (state.HasLookTarget && !Type05HeadLook.WriteStale(
                    ToPoint(eyePosition), new Type05Point(state.LookX, state.LookY, state.LookZ), wanted))
                return;

            Vector3 target = eyePosition + toAhead.normalized * Type05BodyTuning.LookWriteReach;
            WriteLook(Type05ClipPlan.WithLook(state, true, target.x, target.y, target.z));
            _lastLookWrite = ruleNow;
        }

        // Every way out of Walking, at the stop (skipped null), past the deadline or with the path lost: the agent
        // brakes and settles, its final position and yaw are sent, and Walking holds while a client's smoothed position
        // catches up, so the next clip never starts on a robot still gliding in. FinishWalk then ends the leg.
        private void EndWalk(string skipped)
        {
            _walkEnd = skipped;
            if (agent.isOnNavMesh)
                agent.isStopped = true;
            // Braking speeds are not corner speeds.
            _cornerFactor = 1f;
            _step = MotionStep.Settle;
            _stepStart = RuleNow;
        }

        // Clients smooth toward the sent position in real time, so the hold runs on the clip clock. The rate-0 anchor
        // goes out at once, so a machine joining during the hold does not extrapolate the walk.
        private void UpdateSettle(double clipNow)
        {
            double ruleNow = RuleNow;
            Vector3 position = transform.position;
            float speed = Planar(agent.velocity);
            TrackLeg(ruleNow, position, speed);
            if (speed >= SettleSpeed && ruleNow - _stepStart < SettleSeconds)
                return;

            StopAgent();
            ForceTransformSend();
            WriteAnchor(Type05ClipPlan.Reanchor(State, clipNow, _walkPhase, 0f));
            _lastAnchorWrite = ruleNow;
            _leg.End = ruleNow;
            _holdEnd = clipNow + WalkHoldSmoothings * syncMovementSpeed;
            _step = MotionStep.Hold;
        }

        // After the hold: at the stop it counts and a work clip starts; a skipped stop is refused for a while and the
        // robot picks another. A walk a sense stopped runs the sense's next step instead, and a walk to a clue ends the
        // investigation's route, unless a noise moved the clue meanwhile: then the robot walks on to the new clue. A
        // hunt leg goes on from a stand; a search walk arrives or fails, or walks on to a newer search point; door
        // work's walk goes on to its next stage.
        private void FinishWalk(double clipNow)
        {
            bool clueMoved = _clueMoved;
            _clueMoved = false;
            if (_walkDropped != SenseNext.None)
            {
                SenseNext next = _walkDropped;
                _walkDropped = SenseNext.None;
                LogLeg(_walkEnd);
                ContinueAfterStop(next, clipNow);
                return;
            }

            if (_senseMove == SenseMove.Door)
            {
                LogLeg(_walkEnd);
                _senseMove = SenseMove.None;
                DoorWalkEnded(_walkEnd, clipNow);
                return;
            }

            if (_senseMove == SenseMove.Walk)
            {
                LogLeg(_walkEnd);
                _senseMove = SenseMove.None;
                _step = MotionStep.SenseStand;
                StepInvestigation(clipNow, !clueMoved);
                return;
            }

            if (_senseMove == SenseMove.Hunt)
            {
                LogLeg(_walkEnd);
                _senseMove = SenseMove.None;
                _step = MotionStep.SenseStand;
                HuntFromStand(clipNow, "leg end");
                return;
            }

            if (_senseMove == SenseMove.Search)
            {
                LogLeg(_walkEnd);
                _senseMove = SenseMove.None;
                _step = MotionStep.SenseStand;
                if (clueMoved)
                    StartSearchWalk(clipNow);
                else
                    SearchWalkEnded(_walkEnd, clipNow);
                return;
            }

            if (_walkEnd != null)
            {
                _loop.Skip(ToPoint(_stop), RuleNow);
                LogLeg(_walkEnd);
                NextStop(clipNow);
                return;
            }

            Vector3 position = transform.position;
            _loop.Reached(ToPoint(position));
            Type05Clip work = Type05ClipPlan.PickWork(_random);
            Type05State state = State;
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.BeginWorking(state, clipNow, work, fromClip, fromTime));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] stop {_loop.Done}/{_loop.Target} at ({position.x:F2}, {position.y:F2}, {position.z:F2}), {Vector3.Distance(_lastStop, position):F2} m from the last, work {Type05ClipPlan.StateName(work)}"));
            _lastStop = position;
            LogLeg(null);
            if (_withdrawLeg)
                WithdrawalArrived(position);
            _step = MotionStep.Work;
        }

        // At the work clip's end: once this loop has its stops the work hand-over waits, else a new loop begins; then the
        // next stop.
        private void UpdateWork(double clipNow)
        {
            Type05State state = State;
            double end = state.ClipStartTime + Plugin.ClipLengths[state.Clip];
            if (clipNow < end)
                return;

            if (_loop.Complete)
            {
                if (ScheduleWorkHandover(end))
                    return;
                BeginLoop();
            }

            NextStop(end);
        }

        // The agent stops in place. A hunt or a search holds it as a stun does (EnemyStun.HoldAgent), path kept; every
        // other stop clears the path.
        private void StopAgent()
        {
            agent.speed = 0f;
            agent.updateRotation = false;
            if (!agent.isOnNavMesh)
                return;

            if (SenseHoldsPath)
            {
                this.HoldAgent();
                return;
            }

            agent.isStopped = true;
            agent.velocity = Vector3.zero;
            agent.ResetPath();
        }

        // A hunt or a search: every stop holds the agent with its path; the stun's end lets only a walk go again.
        private bool SenseHoldsPath =>
            State.SensePhase == Type05SensePhase.Hunting || State.SensePhase == Type05SensePhase.Searching;

        private void EnterIdle(double start)
        {
            Type05State state = State;
            if (state.Phase == Type05Phase.Idle)
                return;

            ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.BeginIdle(state, start, fromClip, fromTime));
        }

        private void ClearLook()
        {
            Type05State state = State;
            if (state.HasLookTarget)
                WriteLook(Type05ClipPlan.WithLook(state, false, 0f, 0f, 0f));
        }

        // A sense takes the robot. A walk stops through its settle and hold and FinishWalk runs next; a turn stops at the
        // yaw it has reached, sent at once; anything else stops now. Then next runs: the stand, the hunt's next leg, or
        // the work loop's fresh stop, which drops the work goal the robot had.
        private void StopForSense(SenseNext next, string reason, double clipNow)
        {
            switch (_step)
            {
                case MotionStep.Walk:
                    EndWalk(reason);
                    _walkDropped = next;
                    return;
                case MotionStep.Settle:
                case MotionStep.Hold:
                    if (_walkEnd == null)
                        _walkEnd = reason;
                    _walkDropped = next;
                    return;
                case MotionStep.Turn:
                case MotionStep.SmoothTurn:
                    StopTurn(clipNow);
                    break;
            }

            ContinueAfterStop(next, clipNow);
        }

        // Damage takes the robot at once: a turn stops at the yaw it has reached and a walk where it stands, skipping the
        // settle and hold, both sent at once; the leg is logged as skipped, every continuation of the step dropped and an
        // ambush ended.
        private void AbortStep(double clipNow)
        {
            switch (_step)
            {
                case MotionStep.Turn:
                case MotionStep.SmoothTurn:
                    StopTurn(clipNow);
                    break;
                case MotionStep.Walk:
                case MotionStep.Settle:
                case MotionStep.Hold:
                    // The hold began at the settle's end.
                    if (_step != MotionStep.Hold)
                        _leg.End = RuleNow;
                    LogLeg("damage");
                    ForceTransformSend();
                    break;
            }

            _walkDropped = SenseNext.None;
            _senseMove = SenseMove.None;
            _walkEnd = null;
            _clueMoved = false;
            StopAgent();
            _step = MotionStep.Asleep;
            EndAmbush("damage", RuleNow);
            _ambushHolding = false;
        }

        // A clip turn stops at the yaw its clip has reached; either turn sends its yaw at once and closes.
        private void StopTurn(double clipNow)
        {
            if (_step == MotionStep.Turn)
            {
                Type05State state = State;
                float elapsed = (float)Math.Max(0.0, clipNow - state.ClipStartTime);
                transform.rotation = Quaternion.Euler(0f, Type05TurnPlan.YawAt(state.TurnYaw, state.TurnStep, elapsed, Plugin.ClipLengths[state.Clip]), 0f);
            }

            ForceTransformSend();
            CloseTurn();
        }

        // The sense's next step after a stop; while door work runs, the operation's next move instead.
        private void ContinueAfterStop(SenseNext next, double clipNow)
        {
            _senseMove = SenseMove.None;
            if (DoorBusy)
            {
                DoorContinue(clipNow);
                return;
            }

            if (IsAfterlifePossessed)
            {
                ReturnPossessedIdle(clipNow);
                return;
            }

            if (next == SenseNext.Stand)
            {
                StandForSense(clipNow);
                return;
            }

            if (next == SenseNext.Hunt)
            {
                HuntFromStand(clipNow, "hunt begin");
                return;
            }

            if (_loop.Complete)
                BeginLoop();
            NextStop(clipNow);
        }

        // Idle in place for the sense that runs; the sense's look target is already written.
        private void StandForSense(double start)
        {
            StopAgent();
            EnterIdle(start);
            _step = MotionStep.SenseStand;
        }

        // The pose this machine shows at start, which the next phase blends from.
        private void ShownPose(in Type05State state, double start, out Type05Clip clip, out float time)
        {
            Type05ClipPlan.Pose(state, start, _walkPhase, Plugin.ClipLengths, out clip, out time);
        }

        // Host: the host's own phase, as of its last frame, moves the anchor when the anchor's prediction is off, for
        // a machine that joins mid-leg. The anchor is on the clip clock, so its rate counts cycles per clip-clock
        // second, which game time's scale stretches.
        private void UpdateWalkAnchor()
        {
            Type05State state = State;
            if (state.Phase != Type05Phase.Walking || state.Clip != _shownLegClip || state.ClipStartTime != _shownLegStart
                || RuleNow - _lastAnchorWrite < Type05BodyTuning.WalkAnchorMinSeconds)
                return;

            float predicted = Type05WalkPhase.Predict(state.WalkPhase, state.WalkAnchorTime, state.WalkRate, _walkPhaseTime,
                !Type05ClipPlan.IsChaseStart((Type05Clip)state.Clip));
            if (!Type05WalkPhase.AnchorStale(_walkPhase, predicted))
                return;

            float rate = Planar(agent.velocity) * Time.timeScale / Plugin.WalkStrides[state.Clip];
            WriteAnchor(Type05ClipPlan.Reanchor(state, _walkPhaseTime, _walkPhase, rate));
            _lastAnchorWrite = RuleNow;
        }

        // Vanilla sends a position only past updatePositionThreshold and a yaw only past 6 degrees; this sends both
        // exactly, so a client does not stand off the host's pose through a whole clip.
        private void ForceTransformSend()
        {
            float threshold = updatePositionThreshold;
            updatePositionThreshold = 0f;
            SyncPositionToClients();
            updatePositionThreshold = threshold;
            // The next owner frame of base Update sees a 180-degree turn and sends the yaw.
            VanillaEnemyYaw.Previous(this) = transform.eulerAngles.y + 180f;
            _yawSendForced = true;
        }

        // The phase starts, the walk anchor moves or the look target changes: one call site per cause, counted per leg.
        private void WritePhase(Type05State state)
        {
            WriteState(state);
            _leg.PhaseWrites++;
        }

        private void WriteAnchor(Type05State state)
        {
            WriteState(state);
            _leg.AnchorWrites++;
        }

        private void WriteLook(Type05State state)
        {
            WriteState(state);
            _leg.LookWrites++;
        }

        private void WriteSense(Type05State state)
        {
            WriteState(state);
            _leg.SenseWrites++;
        }

        // A turn opens at its first clip or smooth turn and counts its rotation messages and writes until it closes.
        private void OpenTurn(float yaw, bool clip)
        {
            if (!_turn.Open)
                _turn = new TurnTrace { Open = true, Sense = _senseMove != SenseMove.None, StartYaw = yaw };
            _turn.WantedYaw = _wantedYaw;
            if (clip)
                _turn.Clips++;
            else
                _turn.Smooth = true;
        }

        // The turn reached its heading or a sense stopped it. Its last forced yaw send goes out in the next base.Update,
        // so its line waits for that frame; a turn still waiting is logged first.
        private void CloseTurn()
        {
            if (!_turn.Open)
                return;

            if (_closingTurn.Open)
                LogTurn();
            _turn.EndYaw = transform.eulerAngles.y;
            _closingTurn = _turn;
            _turn = default;
        }

        // Host: vanilla sent one yaw message in this frame's base.Update.
        private void CountRotationMessage()
        {
            if (_closingTurn.Open)
                _closingTurn.Messages++;
            else if (_turn.Open)
                _turn.Messages++;
        }

        private void LogTurn()
        {
            TurnTrace turn = _closingTurn;
            _closingTurn = default;
            if (!VerboseLog)
                return;
            string kind = turn.Clips == 0 ? "smooth" : turn.Smooth ? "clip+smooth" : "clip";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] turn done {(turn.Sense ? "sense" : "work")} {kind} ({turn.Clips} clips) from yaw {turn.StartYaw:F1} to {turn.EndYaw:F1} (wanted {turn.WantedYaw:F1}): rotation messages {turn.Messages}, snapshot writes {turn.Writes}"));
        }

        // Per walking or braking frame: distance, speeds, the off-mesh link and the nearest shown dormant body, centre
        // to centre.
        private void TrackLeg(double ruleNow, Vector3 position, float speed)
        {
            _leg.Distance += Planar(position - _leg.LastPosition);
            _leg.LastPosition = position;
            _leg.OffMeshLink |= agent.isOnOffMeshLink;
            _leg.MaxSpeed = Mathf.Max(_leg.MaxSpeed, speed);
            if (_cornerFactor < 1f)
                _leg.CornerMinSpeed = Mathf.Min(_leg.CornerMinSpeed, speed);
            if (_leg.FullSpeedSeconds < 0f && speed >= FullSpeedShare * _walkSpeed)
                _leg.FullSpeedSeconds = (float)(ruleNow - _leg.WalkStart);
            if (VerboseLog && Type05Body.TryNearestPlanar(position, out int body, out float distance) && distance < _leg.NearestDistance)
            {
                _leg.NearestBody = body;
                _leg.NearestDistance = distance;
            }
        }

        // skipped is the reason a leg ended without its stop, or null at the stop. The seconds run from the pick to
        // End; the hold after End is listed apart; the writes and their rate cover the whole leg, hold included.
        private void LogLeg(string skipped)
        {
            if (!VerboseLog)
                return;
            float seconds = (float)(_leg.End - _leg.Start);
            float held = (float)(RuleNow - _leg.End);
            int writes = _leg.PhaseWrites + _leg.AnchorWrites + _leg.LookWrites + _leg.SenseWrites;
            float total = seconds + held;
            float stride = Plugin.WalkStrides[(int)_legClip];
            string outcome = skipped != null ? $" skipped ({skipped})" : string.Empty;
            string cornerMin = float.IsInfinity(_leg.CornerMinSpeed) ? "-" : _leg.CornerMinSpeed.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            string fullSpeed = _leg.FullSpeedSeconds < 0f ? "-" : _leg.FullSpeedSeconds.ToString("F2", System.Globalization.CultureInfo.InvariantCulture);
            string nearest = _leg.NearestBody != Type05State.NoBody
                ? FormattableString.Invariant($"{_leg.NearestBody} {_leg.NearestDistance:F2} m")
                : "none";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] leg {_leg.Number} to stop {_leg.Stop}/{_leg.Target}{outcome}: {_leg.Distance:F2} m in {seconds:F2} s, held {held:F2} s, speed {_leg.MaxSpeed:F2}/{cornerMin} m/s, 0 to full speed in {fullSpeed} s, clip {Type05ClipPlan.StateName(_legClip)} stride {stride:F3} m, playback x{_leg.MaxSpeed / stride * Plugin.ClipLengths[(int)_legClip]:F2}, writes {writes} ({(total > 0f ? writes / total : 0f):F2}/s: anchor {_leg.AnchorWrites}, look {_leg.LookWrites}), nearest dormant body {nearest}, link {(_leg.OffMeshLink ? "true" : "false")}"));
        }
    }
}
