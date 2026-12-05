using System;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Host only, from the mind's setup (PrepareMind) to the despawn: the hunt's target handle and trail, and the
        // search's state.
        private Type05HuntMind _hunt;
        // The head looks at the hunted player (PursuitLook and HeadLook, read when the hunt begins).
        private bool _huntLooks;
        // A chase start waits for the hunt's first leg.
        private bool _chaseStartPending;
        private Type05Clip _chaseStartClip;
        // A standing hunt routes again from this rule time.
        private double _huntRetryAt;
        // The tolerance hold has the agent stopped and the body turning by hand.
        private bool _huntHeld;
        // A standing or held hunt turns toward the last known point; its final yaw is sent once.
        private bool _huntFacing;
        // The hunted player's feet at the last tick that could read them (seen or within the momentum).
        private bool _huntTargetRead;
        private Vector3 _huntTargetFeet;
        // The hunted player's sight distance this tick, which a retarget compares.
        private float _huntSightDistance;
        // One ready line per approach, one lost and one momentum line per loss.
        private bool _huntReady;
        private bool _huntLossLogged;
        private bool _huntMomentumLogged;
        // The speed branch and personality factor last logged, and the settled line still due.
        private bool _huntSpeedLogged;
        private bool _huntSpeedAway;
        private float _huntSpeedFactor;
        private double _huntSpeedChangedAt;
        private bool _huntSpeedSettlePending;

        // A hunt of the player in slot, held by clientId, seen at feet. Each hunt alternates the chase gait and may queue a
        // chase start for its first leg; with PursuitLook and HeadLook the head looks at the player's eyes. One write
        // starts the hunt with its target slot, then the robot stops for its first leg. A chase begins unrecognised: a
        // recognition the last chase left, whatever ended it, ends here. The chase's clock for a hand-over starts now.
        private void BeginHunt(int slot, ulong clientId, Vector3 feet, string source, double clipNow)
        {
            double ruleNow = RuleNow;
            if (State.SensePhase == Type05SensePhase.Searching)
            {
                EndSearchAction("sight", clipNow, true);
                LogSearchEnd("sight", "hunt", ruleNow);
            }

            _personality.EndRecognition();
            _hunt.Begin(slot, clientId, ToPoint(feet), ruleNow);
            if (source != "catch" && Plugin.ModConfig != null)
                _hunt.TryTriggerSpotBurst(ruleNow, Plugin.ModConfig.FirstSpotBurstSeconds.Value,
                    Plugin.ModConfig.ChaseBurstFactor.Value, Plugin.ModConfig.FirstSpotBurstCooldownSeconds.Value);
            _chaseSince = ruleNow;
            _senses.ChasedSlot = slot;
            _chaseStartPending = _hunt.QueueChaseStart(Plugin.ModConfig.MovementVariants.Value, Planar(agent.velocity), ruleNow,
                out _chaseStartClip);
            _huntLooks = Plugin.ModConfig.PursuitLook.Value && Plugin.ModConfig.HeadLook.Value;
            _huntRetryAt = 0.0;
            _huntHeld = false;
            _huntFacing = false;
            ResetHuntLines();
            ReadNewTarget(slot, clientId, ruleNow);
            WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Hunting, slot, 0.0));
            LogHuntBegin(source, ruleNow, clipNow);
            StopForSense(SenseNext.Hunt, source, clipNow);
        }

        // While hunting another player comes into sight: they become the target when the hunted player was not visible
        // this tick or is farther.
        private bool HuntRetargets(int slot) => !_hunt.Visible || _senses.Sample(slot).Distance < _huntSightDistance;

        // The hunt takes another player as its target, without a new chase start or a stop, and reads them at once; the
        // recognition of the last target ends.
        private void Retarget(int slot, bool identify, double ruleNow)
        {
            ulong clientId = _senses.ClientId(slot);
            Type05Point feet = _senses.Feet(slot);
            _senses.Outcome(slot, true, identify);
            _personality.EndRecognition();
            _hunt.Begin(slot, clientId, feet, ruleNow);
            _senses.ChasedSlot = slot;
            ResetHuntLines();
            ReadNewTarget(slot, clientId, ruleNow);
            WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Hunting, slot, 0.0));
            LogHuntBegin("retarget", ruleNow, ServerNow);
        }

        private void ResetHuntLines()
        {
            _huntTargetRead = false;
            _huntSightDistance = float.PositiveInfinity;
            _huntReady = false;
            _huntLossLogged = false;
            _huntMomentumLogged = false;
            _huntSpeedLogged = false;
            _huntSpeedSettlePending = false;
        }

        // A new target's first read: its feet and aim when read, and with the hunt's look on the head looks at its eyes
        // when the read sees them.
        private void ReadNewTarget(int slot, ulong clientId, double ruleNow)
        {
            bool read = ReadTarget(slot, clientId, out TargetReadout target) == TargetRead.Read;
            if (read)
                ReadHuntTarget(target, transform.position);
            _senseHasLook = _huntLooks && read && Type05Sight.Visible(target.Sample, _sensesSettings);
            if (_senseHasLook)
                _senseLook = target.Eyes;
            _lastLookWrite = ruleNow;
        }

        // Host, every sense tick of a hunt: the target handle's read. A lost handle ends the hunt; a visible target is
        // seen, an actual sighting, and may hand the mind over to a nearer body, which ends the tick. The low grab goes
        // next; when it handles the tick the loss and the ready point are skipped. Else an unseen target runs the loss (the
        // momentum tracks its real position, then the trail, a push, or an end). Then the speed's branch, the look and the
        // hunt's ready point, where a catch may start.
        private void UpdateHunt(Type05SlotChange change, double ruleNow, double clipNow)
        {
            if (change != Type05SlotChange.None)
            {
                EndHunt(Type05HuntEnd.TargetLost, ruleNow, clipNow);
                return;
            }

            TargetRead read = ReadTarget(_hunt.Slot, _hunt.ClientId, out TargetReadout target);
            if (read == TargetRead.Lost)
            {
                EndHunt(Type05HuntEnd.TargetLost, ruleNow, clipNow);
                return;
            }

            Vector3 robot = transform.position;
            bool visible = read == TargetRead.Read && Type05Sight.Visible(target.Sample, _sensesSettings);
            _huntSightDistance = read == TargetRead.Read ? target.Sample.Distance : float.PositiveInfinity;
            bool entitled = visible;
            if (visible)
            {
                _hunt.Sighted(ToPoint(target.Feet), ruleNow);
                ActualSighting(_hunt.Slot, _hunt.ClientId, ToPoint(target.Feet), ruleNow);
                _huntLossLogged = false;
                _huntMomentumLogged = false;
            }

            if (visible && ChaseHandover(target.Feet, ruleNow, clipNow))
                return;

            bool lowGrab = UpdateLowGrab(read == TargetRead.Read, visible, target, ruleNow, clipNow);
            if (lowGrab && !_hunt.Active)
                return;

            if (!visible && !lowGrab)
            {
                float momentum = Plugin.ModConfig.ChaseMomentumSeconds.Value;
                Type05HuntStep step = _hunt.Unseen(ruleNow, momentum, read == TargetRead.Read, ToPoint(robot));
                if (!_huntLossLogged)
                {
                    _huntLossLogged = true;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] hunt lost robot {NetworkObjectId} at {ruleNow:F3} slot {_hunt.Slot} client {_hunt.ClientId}: seen {_hunt.SeenAt:F3}, fresh {_hunt.FreshAt:F3}, momentum until {_hunt.SeenAt + momentum:F3}, {(read == TargetRead.Read ? "targetable" : "not targetable")}"));
                }

                if ((step == Type05HuntStep.Guard || step == Type05HuntStep.Follow || step == Type05HuntStep.Push) && !_huntMomentumLogged)
                {
                    // Untargetable, the loss skips the momentum straight to the guard.
                    _huntMomentumLogged = true;
                    LogTrail("momentum-ended", read == TargetRead.Read ? "momentum" : "not targetable", ruleNow);
                }

                switch (step)
                {
                    case Type05HuntStep.Momentum:
                        entitled = true;
                        if (SnapTrail(target.Feet, out Vector3 tracked))
                            _hunt.Track(ToPoint(tracked), ruleNow);
                        break;
                    case Type05HuntStep.Push:
                        if (!TakePush(ruleNow))
                        {
                            EndHunt(_hunt.EndReason, ruleNow, clipNow);
                            return;
                        }

                        break;
                    case Type05HuntStep.Ended:
                        EndHunt(_hunt.EndReason, ruleNow, clipNow);
                        return;
                }
            }

            _huntTargetRead = entitled;
            if (entitled)
                ReadHuntTarget(target, robot);
            UpdateHuntSpeed(ruleNow);
            UpdateHuntLook(visible, target.Eyes, ruleNow);
            if (!lowGrab)
                UpdateHuntReady(visible, target, robot, ruleNow, clipNow);
        }

        // A read the hunt is entitled to (seen, or within the momentum): the player's feet and their aim's branch.
        private void ReadHuntTarget(in TargetReadout target, Vector3 robot)
        {
            _huntTargetRead = true;
            _huntTargetFeet = target.Feet;
            _hunt.Entitle(target.Aim.x, target.Aim.y, target.Aim.z, ToPoint(target.Feet), ToPoint(robot));
        }

        // The hunt leg's speed: the branch's chase speed (the pursuit's for a player aiming away, or an active burst)
        // times the personality's chase factor, the temper's or, for the recognised hunted player, the recognition's.
        private float HuntLegSpeed(double ruleNow, out float factor)
        {
            bool recognised = PersonalityPart(Plugin.ModConfig.PersonalityRecognition.Value)
                && _personality.Recognized(_hunt.Slot, _hunt.ClientId, ruleNow);
            factor = Type05Personality.ChaseFactor(Temper(), recognised);
            float burst = _hunt.ActiveBurstFactor(ruleNow);
            return Type05HuntMind.ChaseSpeed(Plugin.ModConfig.HuntSpeed.Value, _hunt.AimsAway, factor, burst);
        }

        // The hunt leg's speed follows the branch and the personality's factor; a change of either is logged, and again
        // once settled.
        private void UpdateHuntSpeed(double ruleNow)
        {
            float speed = HuntLegSpeed(ruleNow, out float factor);
            if (_senseMove == SenseMove.Hunt)
                _walkSpeed = speed;
            if (!_huntSpeedLogged || _hunt.AimsAway != _huntSpeedAway || factor != _huntSpeedFactor)
            {
                _huntSpeedLogged = true;
                _huntSpeedAway = _hunt.AimsAway;
                _huntSpeedFactor = factor;
                _huntSpeedChangedAt = ruleNow;
                _huntSpeedSettlePending = true;
                LogHuntSpeed("change", speed, factor, ruleNow);
            }
            else if (_huntSpeedSettlePending && ruleNow - _huntSpeedChangedAt >= Type05HuntTuning.SpeedSettleSeconds)
            {
                _huntSpeedSettlePending = false;
                LogHuntSpeed("settled", speed, factor, ruleNow);
            }
        }

        // With the hunt's look on, the head looks at a visible player's eyes, else along the trail ahead of a moving hunt
        // leg, else nowhere; rewritten when the target drifts, at most every LookWriteMinSeconds.
        private void UpdateHuntLook(bool visible, Vector3 eyes, double ruleNow)
        {
            if (ruleNow - _lastLookWrite < Type05BodyTuning.LookWriteMinSeconds)
                return;

            bool has = false;
            Vector3 point = default;
            if (_huntLooks)
            {
                if (visible)
                {
                    has = true;
                    point = eyes;
                }
                else
                {
                    has = TrailLook(out point);
                }
            }

            Type05State state = State;
            if (has == state.HasLookTarget && (!has || !Type05HeadLook.WriteStale(
                    ToPoint(SightEye.position), new Type05Point(state.LookX, state.LookY, state.LookZ), ToPoint(point))))
                return;

            _senseHasLook = has;
            if (has)
                _senseLook = point;
            WriteLook(state);
            _lastLookWrite = ruleNow;
        }

        // The trail's look: TrailLookUnits along the hunt leg's path at eye height, while the robot moves faster than
        // TrailLookMinSpeedUnits and the point is not too far round.
        private bool TrailLook(out Vector3 point)
        {
            point = default;
            if (_step != MotionStep.Walk || _senseMove != SenseMove.Hunt
                || Planar(agent.velocity) <= Type05BodyTuning.Metres(Type05HuntTuning.TrailLookMinSpeedUnits))
                return false;

            Vector3 eyePosition = SightEye.position;
            Type05Point ahead = Type05Gait.PointAlong(_ahead, Type05BodyTuning.Metres(Type05HuntTuning.TrailLookUnits));
            point = new Vector3(ahead.X, eyePosition.y, ahead.Z);
            Vector3 forward = transform.forward;
            return Type05HeadLook.TargetAllowed(Type05Point.PlanarAngle(forward.x, forward.z, point.x - eyePosition.x, point.z - eyePosition.z));
        }

        // A visible hunted player in reach: one ready line per approach, then a catch attempt at every tick in reach. Out
        // of reach the approach ends, with its ready line and its last logged refusal.
        private void UpdateHuntReady(bool visible, in TargetReadout target, Vector3 robot, double ruleNow, double clipNow)
        {
            float distance = visible ? Vector3.Distance(robot, target.Feet) : float.PositiveInfinity;
            if (!Type05HuntMind.InReach(visible, distance))
            {
                _huntReady = false;
                _catchRefusal = null;
                return;
            }

            if (!_huntReady)
            {
                _huntReady = true;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] hunt ready robot {NetworkObjectId} at {ruleNow:F3} slot {_hunt.Slot} client {_hunt.ClientId}: distance {distance:F2} m, visible true"));
            }

            TryAdmitCatch(visible, distance, clipNow);
        }

        // The hunt ends: the sight history may teach the player's escape, a flight the search keeps counts as an escape
        // for the director, its handle clears, a chase long enough opens the early search's window, and the robot searches
        // at the last known point for the hunted player, listening first when the personality's listening is on.
        private void EndHunt(Type05HuntEnd reason, double ruleNow, double clipNow)
        {
            string text = EndText(reason);
            LogTrail("ended", text, ruleNow);
            Vector3 point = ToVector(_hunt.LastKnown);
            ulong clientId = _hunt.ClientId;
            if (PersonalityPart(Plugin.ModConfig.PersonalityLearning.Value) && _personality.LearnEscape(_world, ruleNow))
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] personality escape robot {NetworkObjectId} at {ruleNow:F3} client {clientId}: learned"));
            if (_hunt.TryFlight(out _, out _))
                DirectorEscape(ruleNow);
            _hunt.ClearHandle();
            _pickupFailure = null;
            Type05HandoverRules.EarlySearchUntil(_chaseSince, true, ruleNow, Plugin.ModConfig.TransferDelay.Value, out _earlySearchUntil);
            BeginSearch(Type05State.NoTarget, clientId, point, text, true, clipNow);
        }

        private static string EndText(Type05HuntEnd reason)
        {
            switch (reason)
            {
                case Type05HuntEnd.TargetLost:
                    return "target lost";
                case Type05HuntEnd.TargetInvalid:
                    return "target invalid";
                case Type05HuntEnd.NoRoute:
                    return "no route";
                case Type05HuntEnd.ColdTrail:
                    return "cold trail";
                case Type05HuntEnd.TrailTooLong:
                    return "trail too long";
                case Type05HuntEnd.EndOfTrail:
                    return "end of trail";
                case Type05HuntEnd.NoPoint:
                    return "no point";
                case Type05HuntEnd.LowGrabGaveUp:
                    return "low grab gave up";
                default:
                    return "none";
            }
        }

        // While hunting, the hearing hands over only the hunted player's noise (their slot and client) heard
        // SoundAfterSightSeconds or more after the last sight; the reason it ignores any other, or null.
        private string HuntIgnores(in Type05Noise noise, double ruleNow)
        {
            if (!_hunt.Active || !noise.HasClient || noise.Slot != _hunt.Slot || noise.ClientId != _hunt.ClientId)
                return "hunting";
            return ruleNow - _hunt.SeenAt < Type05HuntTuning.SoundAfterSightSeconds ? "hunting, seen under 0.3 s ago" : null;
        }

        // The hunted player's noise, past the wall, at its clue snapped to the NavMesh: the last known point, and on a
        // live trail a fresh point that clears the push and the failed route.
        private void HearTrail(in Type05Noise noise, Type05Point clue, double ruleNow, float distance, float range, bool wall)
        {
            if (!SnapTrail(ToVector(clue), out Vector3 point) || !_hunt.Heard(ToPoint(point), ruleNow))
            {
                IgnoreNoise(noise, ruleNow, distance, range, true, wall, "hunting, no NavMesh near the clue");
                return;
            }

            LogNoise(noise, ruleNow, distance, range, true, wall, "Hunt trail");
            LogTrail("sound", noise.Source.ToString(), ruleNow);
        }

        // The trail's end with the target unseen: a point PushLongUnits, PushMiddleUnits or PushShortUnits from the robot
        // along the target's flight, on the NavMesh and reachable, becomes the last known point; a walking hunt leg takes
        // its path at once. False when none is found, which ends the hunt.
        private bool TakePush(double ruleNow)
        {
            Vector3 origin = transform.position;
            Vector3 point = default;
            bool found = _hunt.TryFlight(out float x, out float z)
                && (PushPoint(origin, x, z, Type05HuntTuning.PushLongUnits, out point)
                    || PushPoint(origin, x, z, Type05HuntTuning.PushMiddleUnits, out point)
                    || PushPoint(origin, x, z, Type05HuntTuning.PushShortUnits, out point));
            if (!_hunt.Push(found, ToPoint(point)))
                return false;

            LogTrail("push", "end of trail", ruleNow);
            float distance = Vector3.Distance(origin, point);
            _hunt.PathBuilt(ToPoint(point), distance, ruleNow);
            LogHuntPath("push", point, distance, NavMeshPathStatus.PathComplete, ruleNow);
            _huntRetryAt = 0.0;
            if (_step == MotionStep.Walk && _senseMove == SenseMove.Hunt)
                TakeHuntPath(ruleNow);
            return true;
        }

        private bool PushPoint(Vector3 origin, float x, float z, float units, out Vector3 point)
        {
            return SnapTrail(origin + new Vector3(x, 0f, z) * Type05BodyTuning.Metres(units), out point)
                && RouteTo(point) == NavMeshPathStatus.PathComplete;
        }

        // A trail point on the NavMesh: the nearest within SnapRadiusUnits, refused when it moved too far or rose too much.
        private bool SnapTrail(Vector3 raw, out Vector3 snapped)
        {
            snapped = raw;
            if (!NavMesh.SamplePosition(raw, out NavMeshHit hit, Type05BodyTuning.Metres(Type05HuntTuning.SnapRadiusUnits), agent.areaMask))
                return false;

            snapped = hit.position;
            return Type05HuntMind.SnapAccepted(ToPoint(raw), ToPoint(snapped));
        }

        // The hunt goes on from a stand: a leg to the last known point (the low grab's goal) once the retry time has come,
        // else the stand; a low grab at its goal stands.
        private void HuntFromStand(double clipNow, string reason)
        {
            if (!LowGrabAtGoal && RuleNow >= _huntRetryAt && StartHuntLeg(clipNow, reason))
                return;

            StandForSense(clipNow);
        }

        // Host, every frame a hunt stands: facing the last known point, routing again from the retry time; a low grab at
        // its goal faces its player's feet instead.
        private void StepHuntStand(double clipNow)
        {
            if (LowGrabAtGoal)
            {
                FaceHuntPoint(_lowFeet);
                return;
            }

            FaceHuntPoint(ToVector(_hunt.LastKnown));
            if (RuleNow >= _huntRetryAt)
                StartHuntLeg(clipNow, "retry");
        }

        // A hunt leg to the last known point on a complete route, through the leg's turn: the queued chase start for a
        // player read at its distance or farther, else the hunt's chase gait, at the hunt leg's speed. A partial route
        // stopped by a cuttable door cuts it; without a route the route failed and the robot stands.
        private bool StartHuntLeg(double clipNow, string reason)
        {
            double ruleNow = RuleNow;
            NavMeshPathStatus status = RebuildHuntPath(reason, ruleNow);
            if (status != NavMeshPathStatus.PathComplete)
            {
                if (InterceptRoute(status, ToVector(_hunt.LastKnown), "hunt", false, clipNow))
                    return true;
                HuntRouteFailed(ruleNow);
                return false;
            }

            _legClip = _hunt.GaitClip;
            if (_chaseStartPending)
            {
                _chaseStartPending = false;
                if (Type05HuntMind.ChaseStartAllowed(_huntTargetRead, Vector3.Distance(transform.position, _huntTargetFeet)))
                    _legClip = _chaseStartClip;
            }

            _walkSpeed = HuntLegSpeed(ruleNow, out _);
            _headLook = Plugin.ModConfig.HeadLook.Value;
            _glanced = false;
            _huntHeld = false;
            _huntFacing = false;
            _senseMove = SenseMove.Hunt;
            BeginLegStats(0);
            _wantedYaw = LegHeading();
            ContinueTurn(clipNow);
            return true;
        }

        // A route to the last known point failed: within sight or the momentum the robot retries from the next path time;
        // after it the trail's route is marked failed, which ends the hunt at the next unseen tick.
        private void HuntRouteFailed(double ruleNow)
        {
            if (_hunt.RouteFailed(ruleNow, Plugin.ModConfig.ChaseMomentumSeconds.Value))
                LogTrail("failed", "no route", ruleNow);
            _huntRetryAt = _hunt.NextPathAt;
        }

        // The pursuit's route to the last known point, snapped to the NavMesh; the low grab's goal, already on it, while
        // the low grab owns the hunt. A walking hunt leg takes a complete one at once. Every build sets the next path time.
        private NavMeshPathStatus RebuildHuntPath(string reason, double ruleNow)
        {
            bool lowGrab = LowGrabActive;
            _lowPath = lowGrab;
            Type05Point known = lowGrab ? _lowWatch.Goal : _hunt.LastKnown;
            Vector3 raw = ToVector(known);
            NavMeshPathStatus status = lowGrab ? RouteTo(raw)
                : SnapTrail(raw, out Vector3 goal) ? RouteTo(goal) : NavMeshPathStatus.PathInvalid;
            float distance = Vector3.Distance(transform.position, raw);
            _hunt.PathBuilt(known, distance, ruleNow);
            LogHuntPath(reason, raw, distance, status, ruleNow);
            if (status == NavMeshPathStatus.PathComplete && _step == MotionStep.Walk && _senseMove == SenseMove.Hunt && !TakeHuntPath(ruleNow))
                return NavMeshPathStatus.PathInvalid;
            return status;
        }

        // The walking hunt leg's agent takes the path just routed, from its first corner.
        private bool TakeHuntPath(double ruleNow)
        {
            if (!agent.isOnNavMesh || !agent.SetPath(_path))
                return false;

            _cornerCursor = 1;
            _cornerFactor = 1f;
            _cornerSampleAt = ruleNow;
            return true;
        }

        // Host, every frame of a hunt leg: a chase start's end, then a low grab owning the hunt ends the leg at its goal.
        // The path's refresh (a partial one stopped by a cuttable door cuts it, outside a low grab; another failed one
        // stops the leg; a path still routed to the goal of a low grab that no longer owns the hunt is routed again at
        // once), then the tolerance hold at a seen player, by the distance to their feet that admission measures, or the
        // walk; the low grab never holds.
        private void UpdateHuntLeg(double clipNow)
        {
            double ruleNow = RuleNow;
            Vector3 position = transform.position;
            Type05State state = State;
            if (Type05ClipPlan.IsChaseStart((Type05Clip)state.Clip) && state.Clip == _shownLegClip && state.ClipStartTime == _shownLegStart
                && Type05HuntMind.ChaseStartEnds(_walkPhase, ruleNow - _leg.WalkStart, _huntTargetRead, Vector3.Distance(position, _huntTargetFeet)))
                EndChaseStart(state, clipNow, ruleNow);

            if (LowGrabAtGoal)
            {
                EndWalk("low grab");
                return;
            }

            bool lowGrab = LowGrabActive;
            bool pathUsable = agent.isOnNavMesh && agent.hasPath && agent.pathStatus == NavMeshPathStatus.PathComplete;
            if (!pathUsable || (lowGrab ? _stop != LowGrabGoal : _lowPath || _hunt.RepathDue(_hunt.LastKnown, ruleNow)))
            {
                NavMeshPathStatus status = RebuildHuntPath(!pathUsable ? "path lost" : !lowGrab && _lowPath ? "low grab ended" : "goal moved", ruleNow);
                if (status != NavMeshPathStatus.PathComplete)
                {
                    if (!lowGrab && InterceptRoute(status, ToVector(_hunt.LastKnown), "hunt", true, clipNow))
                        return;
                    HuntRouteFailed(ruleNow);
                    EndWalk("no route");
                    return;
                }
            }

            float feetDistance = Vector3.Distance(position, _huntTargetFeet);
            if (!lowGrab && Type05HuntMind.HoldsAtTolerance(_hunt.Visible, feetDistance, _huntHeld))
            {
                if (!_huntHeld)
                {
                    _huntHeld = true;
                    agent.updateRotation = false;
                    LogApproach("hold", feetDistance);
                }

                this.HoldAgent();
                FaceHuntPoint(ToVector(_hunt.LastKnown));
                return;
            }

            if (_huntHeld)
            {
                _huntHeld = false;
                _huntFacing = false;
                this.ReleaseAgent();
                agent.updateRotation = true;
                LogApproach("release", feetDistance);
            }

            UpdateWalk();
        }

        // The chase start hands over to the hunt's chase gait from the pose it shows, at the robot's own speed.
        private void EndChaseStart(in Type05State state, double clipNow, double ruleNow)
        {
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            Type05Clip gait = _hunt.GaitClip;
            float rate = Planar(agent.velocity) * Time.timeScale / Plugin.WalkStrides[(int)gait];
            _legClip = gait;
            WritePhase(Type05ClipPlan.BeginWalking(state, clipNow, gait, fromClip, fromTime, 0f, rate));
            _lastAnchorWrite = ruleNow;
        }

        // A standing or held hunt turns toward point at the standing rate; the turn's final yaw is sent.
        private void FaceHuntPoint(Vector3 point)
        {
            Vector3 offset = point - transform.position;
            float yaw = transform.eulerAngles.y;
            float wanted = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            if (Planar(offset) > MinDirectionDistance && Mathf.Abs(Mathf.DeltaAngle(yaw, wanted)) >= Type05BodyTuning.SmoothTurnDone)
            {
                _huntFacing = true;
                transform.rotation = Quaternion.Euler(0f, Mathf.MoveTowardsAngle(yaw, wanted, Type05BodyTuning.StandingTurnRate * Time.deltaTime), 0f);
                return;
            }

            if (!_huntFacing)
                return;

            _huntFacing = false;
            ForceTransformSend();
        }

        // Every machine, every frame: the hunted local player who sees the robot grows afraid, as vanilla's Thumper chase
        // does (CrawlerAI.cs:146-151; PlayerControllerB.IncreaseFearLevelOverTime, PlayerControllerB.cs:6564).
        private void UpdateFear()
        {
            if (!IsSpawned || GameNetworkManager.Instance == null)
                return;

            Type05State state = State;
            if (state.SensePhase != Type05SensePhase.Hunting)
                return;

            PlayerControllerB local = GameNetworkManager.Instance.localPlayerController;
            if (local == null || state.TargetSlot != (int)local.playerClientId || !local.isPlayerControlled || local.isPlayerDead)
                return;

            if (local.HasLineOfSightToPosition(transform.position + Vector3.up * 0.25f, 80f, 25, 5f))
                local.IncreaseFearLevelOverTime(0.8f);
        }

        // A hunt or a search ends without a result: the despawn, a flinch, a shutdown or a death.
        private void LogHuntCancel(string reason)
        {
            Type05SensePhase sense = State.SensePhase;
            if (sense != Type05SensePhase.Hunting && sense != Type05SensePhase.Searching)
                return;

            bool routeHeld = agent != null && agent.isOnNavMesh && agent.hasPath;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] hunt cancel robot {NetworkObjectId} at {RuleNow:F3} {sense}: reason {reason}, target cleared {Flag(_hunt.Active)}, route held {Flag(routeHeld)}"));
        }

        // The tolerance hold at the hunted player starts or ends, at the distance to their feet.
        private void LogApproach(string what, float distance)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch approach {what} robot {NetworkObjectId} distance {distance:F2}"));
        }

        private void LogHuntBegin(string source, double ruleNow, double clipNow)
        {
            Type05Point known = _hunt.LastKnown;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] hunt begin robot {NetworkObjectId} at {ruleNow:F3} (server time {clipNow:F3}) slot {_hunt.Slot} client {_hunt.ClientId}: source {source}, known ({known.X:F2}, {known.Y:F2}, {known.Z:F2}), gait {Type05ClipPlan.StateName(_hunt.GaitClip)}, chase start {(_chaseStartPending ? Type05ClipPlan.StateName(_chaseStartClip) : "none")}, look {Flag(_huntLooks)}"));
        }

        private void LogHuntSpeed(string what, float speed, float factor, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] hunt speed robot {NetworkObjectId} at {ruleNow:F3} slot {_hunt.Slot} {what}: aim dot {_hunt.AimDot:F3}, away {Flag(_hunt.AimsAway)}, hunt speed {Plugin.ModConfig.HuntSpeed.Value:F3} m/s, factor {factor:F2}, requested {speed:F3} m/s, actual {Planar(agent.velocity):F2} m/s, on NavMesh {Flag(agent.isOnNavMesh)}, on link {Flag(agent.isOnOffMeshLink)}"));
        }

        private void LogHuntPath(string reason, Vector3 goal, float distance, NavMeshPathStatus status, double ruleNow)
        {
            string route = status == NavMeshPathStatus.PathComplete ? "complete" : status == NavMeshPathStatus.PathPartial ? "partial" : "none";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] hunt path robot {NetworkObjectId} at {ruleNow:F3} slot {_hunt.Slot} ({reason}): goal ({goal.x:F2}, {goal.y:F2}, {goal.z:F2}) {distance:F2} m away, route {route}, next {_hunt.NextPathAt:F3}"));
        }

        // The loss's trail starts with its fresh time at the last sight; before that the fresh time is an earlier loss's.
        private void LogTrail(string what, string reason, double ruleNow)
        {
            Type05Point known = _hunt.LastKnown;
            string fresh = _hunt.FreshAt >= _hunt.SeenAt
                ? FormattableString.Invariant($"fresh {ruleNow - _hunt.FreshAt:F2} s ago")
                : "trail not started";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] hunt trail robot {NetworkObjectId} at {ruleNow:F3} slot {_hunt.Slot} client {_hunt.ClientId} event {what} ({reason}): seen {ruleNow - _hunt.SeenAt:F2} s ago, {fresh}, points {_hunt.TrailCount}, pushes {_hunt.Pushes}, sounds {_hunt.Sounds}, tracked {_hunt.Tracked}, known ({known.X:F2}, {known.Y:F2}, {known.Z:F2})"));
        }
    }
}
