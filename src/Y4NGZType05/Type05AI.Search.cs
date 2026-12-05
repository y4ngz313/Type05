using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // What a search past its point does while the robot stands: the next step, a turn's follow-up, an inspect clip
        // or a hold.
        private enum SearchAct : byte
        {
            None,
            // Turning to a focus lead's focus; then the lidar inspect or the hold.
            FocusTurn,
            // An inspect clip until _searchActEnd on the clip clock.
            Inspect,
            // The hold at a focus without the lidar, until _searchActEnd on the rule clock.
            FocusHold,
            // The turn after the initial inspect; then the next step.
            GlanceTurn,
            // The watch's turn to its origin; then its hold.
            WatchTurn,
            // The watch's hold until its end, or a failed walk's wait for that end.
            WatchHold,
            // No step to take: the turn to the right; then the pause.
            PauseTurn,
            // The pause until _searchActEnd on the rule clock; then the next step.
            Pause,
        }

        // The search walk that runs: to the search's point, a ranked lead, the adjacent fallback's point or the watch point.
        private enum SearchWalk : byte
        {
            Travel,
            Lead,
            Fallback,
            Watch,
        }

        // The inspect that runs: the initial one at the search's point, or one at a focus or a plain lead.
        private enum SearchInspect : byte
        {
            Initial,
            Focus,
            Lead,
        }

        // A search walk a door cut stands in for: the cut runs; once it commits the walk is tried again; once it ends
        // unfinished the walk fails as one without a route.
        private enum SearchCut : byte
        {
            None,
            Running,
            Retry,
            Failed,
        }

        // Host only, from the first wake to despawn: the level's queries for this robot and the ranked plan of the
        // running search, which a search end and a reboot clear.
        private Type05SearchWorld _world;
        private Type05SearchPlan _plan;

        // The running search's length, read from the config when it begins, and its player's client.
        private float _searchSeconds;
        private ulong _searchClientId;

        // What began the running search. An order's search has the approach as its first deadline and restarts it at
        // SearchSeconds once, when its walk to the point ends (restart due). The cold trail a real search leaves at its
        // deadline belongs to its trail owner: its player while the director keeps their record, none once it goes.
        private Type05SearchSource _searchSource;
        private bool _searchRestartDue;
        private ulong _searchTrailOwner = Type05DirectorMind.NoOwner;

        // The search's action: what runs, its generation in the hunt mind, and when a clip or hold ends.
        private SearchAct _searchAct;
        private SearchInspect _searchInspect;
        private int _searchGeneration;
        private double _searchActEnd;

        // The search walk: its kind, the point it ends within its radius of, and a step walk's deadline (rule clock).
        private SearchWalk _searchWalk;
        private Vector3 _searchWalkGoal;
        private float _searchWalkRadius;
        private double _searchWalkUntil;

        // The lead walked to or inspected: a ranked lead, or a plain one at the fallback's point.
        private Type05Lead _searchLead;

        // The search walk (its kind, goal and lead above) a door cut stands in for, and how that cut went.
        private SearchCut _searchCut;

        // The last step's goal, the origin of the next fallback and watch; the search's point without one.
        private bool _searchHasGoal;
        private Vector3 _searchGoal;

        // A search scan's sound waits for the scan's start (due), then may play to the window's end (sent).
        private bool _scanCueDue;
        private bool _scanCueSent;
        private byte _scanCueMovie;
        private double _scanCueStart;

        // A real search at point for the holder clientId (Type05SearchInput.NoClient for none) for SearchSeconds.
        private void BeginSearch(int slot, ulong clientId, Vector3 point, string reason, bool afterHunt, double clipNow) =>
            BeginSearch(slot, clientId, point, reason, afterHunt, clipNow, Type05SearchSource.Real, Plugin.ModConfig.SearchSeconds.Value);

        // A search at point for the holder clientId (Type05SearchInput.NoClient for none), begun by source, that runs out
        // firstSeconds from now unless a clue restarts it. After a hunt, with Personality and PersonalityListening on, it
        // listens first, looking along the player's flight, else toward the point, else nowhere; then the robot walks
        // there looking just above it and inspects. With SearchTactics on, read once here, the plan ranks its leads now
        // and the ranked steps follow the inspect; off, the robot clears. It ends at the clear's end or the deadline. A
        // search result while searching is a clue for the running search.
        private void BeginSearch(int slot, ulong clientId, Vector3 point, string reason, bool afterHunt, double clipNow,
            Type05SearchSource source, float firstSeconds)
        {
            bool hasClient = slot != Type05State.NoTarget;
            if (State.SensePhase == Type05SensePhase.Searching)
            {
                SearchClue(reason, slot, hasClient, clientId, ToPoint(point), clipNow);
                return;
            }

            double ruleNow = RuleNow;
            Type05Config config = Plugin.ModConfig;
            float listen = afterHunt && Type05HuntMind.ListenAllowed(config.Personality.Value, config.PersonalityListening.Value)
                ? Type05Personality.ListenSeconds(config.PersonalityListenSeconds.Value, Temper())
                : 0f;
            bool tactics = config.SearchTactics.Value;
            _searchSeconds = config.SearchSeconds.Value;
            _searchClientId = clientId;
            _searchTrailOwner = TrailOwner(clientId);
            _searchSource = source;
            _searchRestartDue = source != Type05SearchSource.Real;
            _hunt.BeginSearch(ToPoint(point), ruleNow, firstSeconds, listen, afterHunt, tactics);
            _searchPause.Reset(Type05DoorRules.ClampWorkSeconds(config.DoorWorkSeconds.Value));
            ResetSearchAction();
            _searchHasGoal = false;
            _plan.Begin();
            _senses.EndChase();
            _senses.Searching = true;
            if (listen <= 0f)
            {
                _senseLook = SearchLook(point);
                _senseHasLook = true;
            }
            else
            {
                _senseHasLook = _hunt.TryListenDirection(ToPoint(transform.position), ToPoint(point), MinDirectionDistance, out float x, out float z);
                if (_senseHasLook)
                    _senseLook = FlightLook(x, z);
            }

            _lastLookWrite = ruleNow;
            WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Searching, Type05State.NoTarget, 0.0));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search begin robot {NetworkObjectId} at {ruleNow:F3} ({reason}): point ({point.x:F2}, {point.y:F2}, {point.z:F2}), until {_hunt.Until:F3}, after a hunt {Flag(afterHunt)}, trail points {_hunt.TrailCount}, tactics {Flag(tactics)}"));
            if (tactics)
                PlanSearch(ruleNow);
            if (listen > 0f)
                LogListen("begin", reason, ruleNow);
            StopForSense(SenseNext.Stand, reason, clipNow);
        }

        // The plan ranks its leads from the search's point: its line, and a line for each lead it turned away.
        private void PlanSearch(double ruleNow)
        {
            Type05Point origin = _hunt.SearchPoint;
            Type05SearchInput input = SearchInput(origin, ruleNow);
            _plan.Plan(in input);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search plan robot {NetworkObjectId} at {ruleNow:F3} origin ({origin.X:F2}, {origin.Y:F2}, {origin.Z:F2}) flank {_plan.KindCount(Type05LeadKind.Flank)} intercept {_plan.KindCount(Type05LeadKind.Intercept)} branch {_plan.KindCount(Type05LeadKind.Branch)} predict {_plan.KindCount(Type05LeadKind.Prediction)} hiding {_plan.KindCount(Type05LeadKind.HidingArea)} cover {_plan.KindCount(Type05LeadKind.PropCover)} spot {_plan.KindCount(Type05LeadKind.HidingSpot)} adjacent {_plan.KindCount(Type05LeadKind.Adjacent)} considered {_plan.ConsideredCount} admitted {_plan.AdmittedCount}"));
            for (int rank = 0; rank < _plan.ConsideredCount; rank++)
            {
                Type05Lead lead = _plan.GetConsidered(rank);
                if (!lead.Admitted)
                    LogLead(lead, lead.Reject, 0f, ruleNow);
            }
        }

        // What the plan reads now: origin, the robot as it stands, and the search's keys as they are now.
        private Type05SearchInput SearchInput(Type05Point origin, double ruleNow)
        {
            Type05Config config = Plugin.ModConfig;
            Vector3 forward = transform.forward;
            return new Type05SearchInput
            {
                Origin = origin,
                Robot = ToPoint(transform.position),
                Eye = ToPoint(SightEye.position),
                ForwardX = forward.x,
                ForwardZ = forward.z,
                Now = ruleNow,
                SearchUntil = _hunt.Until,
                WalkSpeed = config.WalkSpeed.Value,
                HuntSpeed = config.HuntSpeed.Value,
                TargetClientId = _searchClientId,
                InvestigationMemory = config.InvestigationMemory.Value,
                PredictiveSearch = config.PredictiveSearch.Value,
                HidingMemory = config.HidingMemory.Value,
                SearchMemory = config.SearchMemory.Value,
                PersonalityLearning = PersonalityPart(config.PersonalityLearning.Value),
            };
        }

        // Host, every sense tick of a search: it ends at its deadline.
        private void UpdateSearch(double ruleNow, double clipNow)
        {
            if (_hunt.SearchExpired(ruleNow))
                EndSearch("deadline", clipNow);
        }

        // Host, every frame a search stands: a search walk whose door cut ended unfinished fails, the listen ends into the
        // walk, the walk starts, the clear ends the search, or the action past the point goes on.
        private void StepSearch(double clipNow)
        {
            double ruleNow = RuleNow;
            if (_searchCut == SearchCut.Failed)
            {
                _searchCut = SearchCut.None;
                if (_searchWalk == SearchWalk.Lead || _searchWalk == SearchWalk.Fallback)
                    _searchHasGoal = false;
                SearchWalkEnded("route none", clipNow);
                return;
            }

            switch (_hunt.Stage)
            {
                case Type05SearchStage.Listen:
                    if (!_hunt.ListenDone(ruleNow))
                        return;

                    _hunt.EndListen();
                    LogListen("end", "done", ruleNow);
                    LookAtSearchPoint(ruleNow);
                    return;
                case Type05SearchStage.Travel:
                    StartSearchWalk(clipNow);
                    return;
                case Type05SearchStage.Clear:
                    if (_hunt.Cleared(ruleNow))
                        EndSearch("cleared", clipNow);
                    return;
                default:
                    StepSearchAct(clipNow, ruleNow);
                    return;
            }
        }

        // The running action's end, else the next ranked step.
        private void StepSearchAct(double clipNow, double ruleNow)
        {
            switch (_searchAct)
            {
                case SearchAct.Inspect:
                    PlayDueScanCue(clipNow);
                    if (clipNow >= _searchActEnd)
                        EndInspect();
                    return;
                case SearchAct.FocusTurn:
                    InspectFocus(clipNow);
                    return;
                case SearchAct.FocusHold:
                    if (ruleNow >= _searchActEnd)
                        LeadInspected(clipNow);
                    return;
                case SearchAct.WatchTurn:
                    _searchAct = SearchAct.WatchHold;
                    return;
                case SearchAct.WatchHold:
                    if (ruleNow >= _plan.WatchUntil)
                        StepRanked(clipNow);
                    return;
                case SearchAct.PauseTurn:
                    _searchAct = SearchAct.Pause;
                    _searchActEnd = ruleNow + Type05SearchTuning.PauseSeconds;
                    return;
                case SearchAct.Pause:
                    if (ruleNow >= _searchActEnd)
                        StepRanked(clipNow);
                    return;
                default:
                    StepRanked(clipNow);
                    return;
            }
        }

        // The walk to the search's point at the walk speed, through the leg's turn. Within SearchArrivalUnits the robot
        // has arrived; a partial route stopped by a cuttable door cuts it; without a complete route the walk failed, and
        // the initial inspect runs where the robot stands.
        private void StartSearchWalk(double clipNow)
        {
            _searchCut = SearchCut.None;
            Vector3 point = ToVector(_hunt.SearchPoint);
            float distance = Vector3.Distance(transform.position, point);
            float radius = Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits);
            bool arrived = distance <= radius;
            NavMeshPathStatus route = arrived ? NavMeshPathStatus.PathInvalid : RouteSearch(point);
            bool routed = route == NavMeshPathStatus.PathComplete;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search walk robot {NetworkObjectId} at {RuleNow:F3}: point ({point.x:F2}, {point.y:F2}, {point.z:F2}) {distance:F2} m away, route {(arrived ? "arrived" : routed ? "complete" : route == NavMeshPathStatus.PathPartial ? "partial" : "none")}"));
            if (routed)
            {
                GoSearch(SearchWalk.Travel, point, radius, double.NaN, clipNow);
                return;
            }

            if (CutTowardSearch(SearchWalk.Travel, point, radius, double.NaN, route, false, clipNow))
                return;
            AimSearchWalk(SearchWalk.Travel, point, radius, double.NaN);
            SearchWalkEnded(arrived ? null : "route none", clipNow);
        }

        // A route to point's NavMesh spot, in the walk's path.
        private NavMeshPathStatus RouteSearch(Vector3 point) => RouteTo(SearchGoal(point));

        // A routed search walk at the walk speed, through the leg's turn, the head just above the goal. A step walk ends
        // at until; the walk to the search's point at its approach deadline.
        private void GoSearch(SearchWalk kind, Vector3 goal, float radius, double until, double clipNow)
        {
            AimSearchWalk(kind, goal, radius, until);
            _senseLook = SearchLook(goal);
            _senseHasLook = true;
            _walkSpeed = Plugin.ModConfig.WalkSpeed.Value;
            _headLook = Plugin.ModConfig.HeadLook.Value;
            _glanced = false;
            _legClip = Type05Clip.Walk;
            _senseMove = SenseMove.Search;
            BeginLegStats(0);
            _wantedYaw = LegHeading();
            ContinueTurn(clipNow);
        }

        private void AimSearchWalk(SearchWalk kind, Vector3 goal, float radius, double until)
        {
            _searchAct = SearchAct.None;
            _searchWalk = kind;
            _searchWalkGoal = goal;
            _searchWalkRadius = radius;
            _searchWalkUntil = until;
            _searchGeneration = _hunt.NextAction();
        }

        // The search's point on the NavMesh within NodeSnapUnits, for its route.
        private Vector3 SearchGoal(Vector3 point)
        {
            return NavMesh.SamplePosition(point, out NavMeshHit hit, Type05BodyTuning.Metres(NodeSnapUnits), agent.areaMask) ? hit.position : point;
        }

        // Host, every frame of a search walk: it ends within its radius of its goal.
        private void UpdateSearchWalk()
        {
            if (Vector3.Distance(transform.position, _searchWalkGoal) <= _searchWalkRadius)
            {
                EndWalk(null);
                return;
            }

            UpdateWalk();
        }

        // A search walk ended without a sense taking the robot: at its goal (end null) the walk's arrival, else a failed
        // approach. The walk to the search's point ends in the initial inspect either way, where the robot stands; a failed
        // one records nothing it saw. At a lead or the fallback's point its inspection runs, at the watch point the
        // watch's turn. Otherwise the robot stands and the next frame takes the next step, so walks the agent refuses
        // never chain in one frame.
        private void SearchWalkEnded(string end, double clipNow)
        {
            double ruleNow = RuleNow;
            if (end != null)
                FailedApproach(end, ruleNow);
            switch (_searchWalk)
            {
                case SearchWalk.Travel:
                    _hunt.SearchReached(end == null);
                    if (_searchRestartDue)
                    {
                        _searchRestartDue = false;
                        _hunt.RestartSearch(ruleNow, _searchSeconds);
                    }

                    bool scan = Plugin.ModConfig.Scan.Value;
                    bool project = scan && !ScanActive(clipNow);
                    string reason = LidarReason(true, project, scan, true);
                    StartInspect(SearchInspect.Initial, AheadLook(), project, true,
                        end == null ? reason : "approach failed (" + end + "), " + reason, clipNow);
                    return;
                case SearchWalk.Watch:
                    Type05WatchStep step = end == null ? _plan.WatchStep(SearchInput(StepOrigin(), ruleNow)) : Type05WatchStep.None;
                    if (step == Type05WatchStep.Turn)
                    {
                        StepWatch(step, clipNow);
                        return;
                    }

                    // A watch walk that failed or stopped short waits out the watch where it stands.
                    _searchAct = _plan.Watching ? SearchAct.WatchHold : SearchAct.None;
                    StandForSense(clipNow);
                    return;
                default:
                    if (end == null)
                        InspectLead(clipNow);
                    else
                        StandForSense(clipNow);
                    return;
            }
        }

        // An approach that ended without arriving: the memory's failure for its goal's area (investigation memory on,
        // with tactics) and a ranked lead's 20 s exclusion when its walk ran out of time.
        private void FailedApproach(string end, double ruleNow)
        {
            Vector3 goal = _searchWalkGoal;
            _plan.ApproachFailed(ToPoint(goal), _hunt.Tactics && Plugin.ModConfig.InvestigationMemory.Value,
                _searchWalk == SearchWalk.Lead && end == "deadline", ruleNow);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search memory robot {NetworkObjectId} at {ruleNow:F3} point ({goal.x:F2}, {goal.y:F2}, {goal.z:F2}) failed ({end}), {WalkText(_searchWalk)} walk"));
        }

        // At a lead or the fallback's point: a focus lead turns to its focus first; a plain one rolls for the lidar, which
        // runs its inspect when allowed, else the lead counts as inspected at once.
        private void InspectLead(double clipNow)
        {
            if (_searchLead.HasFocus)
            {
                Vector3 focus = ToVector(_searchLead.Focus);
                _senseLook = focus;
                _senseHasLook = true;
                TurnToward(focus);
                TurnSearch(SearchAct.FocusTurn, clipNow);
                return;
            }

            Type05Config config = Plugin.ModConfig;
            double roll = _random.NextDouble();
            bool requested = Type05SearchPlan.LidarRequested(false, roll);
            bool runs = Type05SearchPlan.LidarRuns(requested, config.Scan.Value, config.SearchLidar.Value, ScanActive(clipNow));
            string reason = FormattableString.Invariant($"roll {roll:F2}, {LidarReason(requested, runs, config.Scan.Value, config.SearchLidar.Value)}");
            if (runs)
            {
                StartInspect(SearchInspect.Lead, AheadLook(), true, true, reason, clipNow);
                return;
            }

            double ruleNow = RuleNow;
            LogInspect(SearchInspect.Lead, "none", ruleNow, ruleNow, requested, false, reason, ruleNow);
            StandForSense(clipNow);
            LeadInspected(clipNow);
        }

        // Facing the focus: the lidar inspect when it runs, else the hold.
        private void InspectFocus(double clipNow)
        {
            Type05Config config = Plugin.ModConfig;
            bool runs = Type05SearchPlan.LidarRuns(true, config.Scan.Value, config.SearchLidar.Value, ScanActive(clipNow));
            string reason = LidarReason(true, runs, config.Scan.Value, config.SearchLidar.Value);
            if (runs)
            {
                StartInspect(SearchInspect.Focus, ToVector(_searchLead.Focus), true, true, reason, clipNow);
                return;
            }

            double ruleNow = RuleNow;
            _searchAct = SearchAct.FocusHold;
            _searchActEnd = ruleNow + Type05SearchTuning.FocusHoldLidar;
            _searchGeneration = _hunt.NextAction();
            LogInspect(SearchInspect.Focus, "none", ruleNow, _searchActEnd, true, false, reason, ruleNow);
        }

        // An inspect: one of the three clips from start, the head on look, projecting the search scan when project holds
        // with its sound waiting for the scan's start.
        private void StartInspect(SearchInspect kind, Vector3 look, bool project, bool requested, string reason, double start)
        {
            Type05Clip clip = Type05ClipPlan.PickInspect(_random);
            _senseLook = look;
            _senseHasLook = true;
            Type05State state = State;
            ShownPose(state, start, out Type05Clip fromClip, out float fromTime);
            Type05State inspecting = Type05ClipPlan.BeginInspecting(state, start, clip, fromClip, fromTime);
            _scanCueDue = project;
            _scanCueSent = false;
            if (project)
            {
                _scanCueMovie = Type05ScanPlan.PickMovie(_random);
                _scanCueStart = start + Type05ScanPlan.SearchStartOffset(clip);
                inspecting = Type05ClipPlan.WithSearchScan(inspecting, _scanCueMovie, Plugin.ModConfig.SearchScanBrightness.Value, _scanCueStart);
            }
            else
            {
                inspecting = Type05ClipPlan.WithSearchScan(inspecting, 0, 0f, 0.0);
            }

            WritePhase(inspecting);
            _searchInspect = kind;
            _searchAct = SearchAct.Inspect;
            _searchActEnd = start + Plugin.ClipLengths[(int)clip];
            _searchGeneration = _hunt.NextAction();
            _step = MotionStep.SenseStand;
            LogInspect(kind, Type05ClipPlan.StateName(clip), start, _searchActEnd, requested, project, reason, RuleNow);
        }

        // The scan's sound plays once when the clip clock reaches the scan's start, never after its window.
        private void PlayDueScanCue(double clipNow)
        {
            if (!_scanCueDue || clipNow < _scanCueStart)
                return;

            _scanCueDue = false;
            if (clipNow >= _scanCueStart + Type05ScanPlan.SearchScanSeconds)
                return;

            _scanCueSent = true;
            PlayCueHost(Type05ScanPlan.CueName(_scanCueMovie), group: Type05CueGroup.Scanner);
        }

        // The inspect clip ended: back to idle without its scan. The initial inspect advances the search once (the turn
        // with tactics, recording what it saw only at the search's point; the clear without); a lead's counts as
        // inspected.
        private void EndInspect()
        {
            double end = _searchActEnd;
            _searchAct = SearchAct.None;
            _scanCueDue = false;
            _scanCueSent = false;
            Type05State state = Type05ClipPlan.WithSearchScan(State, 0, 0f, 0.0);
            ShownPose(state, end, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.BeginIdle(state, end, fromClip, fromTime));
            if (_searchInspect != SearchInspect.Initial)
            {
                LeadInspected(end);
                return;
            }

            double ruleNow = RuleNow;
            if (!_hunt.InspectDone(_searchGeneration, ruleNow, _random.NextDouble()))
                return;

            if (_hunt.Stage == Type05SearchStage.Clear)
            {
                ShowClear(end);
                return;
            }

            if (_hunt.Arrived)
                RecordInspection(_hunt.SearchPoint, ruleNow);
            Glance(end);
        }

        // A lead's inspection finished (its clip, its hold, or at once): what the robot saw is recorded, then the next step.
        private void LeadInspected(double start)
        {
            if (!_hunt.Current(_searchGeneration))
                return;

            _searchAct = SearchAct.None;
            RecordInspection(_searchLead.Point, RuleNow);
            StepRanked(start);
        }

        // With tactics and investigation memory on, the samples around point the robot saw from its eye and facing are
        // recorded; the line counts seen and blocked ones.
        private void RecordInspection(Type05Point point, double ruleNow)
        {
            if (!_hunt.Tactics || !Plugin.ModConfig.InvestigationMemory.Value)
                return;

            Type05SearchInput input = SearchInput(point, ruleNow);
            int seen = _plan.RecordInspection(in input, point, _sensesSettings.SightRange, out int blocked);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search memory robot {NetworkObjectId} at {ruleNow:F3} visible samples {seen} blocked samples {blocked}"));
        }

        // After the initial inspect the robot turns GlanceMinDegrees to GlanceMaxDegrees to a random side, looking
        // LookMetres along the new heading at eye height.
        private void Glance(double start)
        {
            float angle = Type05SearchTuning.GlanceMinDegrees
                + (Type05SearchTuning.GlanceMaxDegrees - Type05SearchTuning.GlanceMinDegrees) * (float)_random.NextDouble();
            _wantedYaw = transform.eulerAngles.y + (_random.Next(2) == 0 ? -angle : angle);
            LookAlongWantedYaw();
            TurnSearch(SearchAct.GlanceTurn, start);
        }

        // Nowhere to step: the robot turns to its right, looking LookMetres that way at eye height, and pauses.
        private void PauseRight(double start)
        {
            _wantedYaw = transform.eulerAngles.y + Type05SearchTuning.PauseTurnDegrees;
            LookAlongWantedYaw();
            TurnSearch(SearchAct.PauseTurn, start);
        }

        private void LookAlongWantedYaw()
        {
            _senseLook = SightEye.position + Quaternion.Euler(0f, _wantedYaw, 0f) * Vector3.forward * Type05SearchTuning.LookMetres;
            _senseHasLook = true;
        }

        // The heading to target, or the robot's own when target is too near to give one.
        private void TurnToward(Vector3 target)
        {
            Vector3 offset = target - transform.position;
            _wantedYaw = Planar(offset) < MinDirectionDistance ? transform.eulerAngles.y : Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
        }

        // A search turn to _wantedYaw with the sense's look written; the stand follows it, then act.
        private void TurnSearch(SearchAct act, double start)
        {
            _searchAct = act;
            _searchGeneration = _hunt.NextAction();
            WriteLook(State);
            _lastLookWrite = RuleNow;
            _senseMove = SenseMove.Turn;
            ContinueTurn(start);
        }

        // The ranked step, past its deadline the search's end: a clue kept during the inspect becomes the search's point
        // and the plan ranks again from it; then the lead a door cut opened the way to; then a running watch first; with
        // the queue empty a new watch; else the next lead, or the adjacent fallback with the queue empty, farther than
        // StepMinMetres with a complete route, one more lead when that fails; a cuttable door on a lead's partial route
        // is cut first, keeping the lead; else a watch, else the turn to the right and a pause.
        private void StepRanked(double clipNow)
        {
            double ruleNow = RuleNow;
            _searchAct = SearchAct.None;
            bool retry = _searchCut == SearchCut.Retry && (_searchWalk == SearchWalk.Lead || _searchWalk == SearchWalk.Fallback);
            _searchCut = SearchCut.None;
            if (_hunt.SearchExpired(ruleNow))
            {
                EndSearch("deadline", clipNow);
                return;
            }

            if (_hunt.TakeKeptClue())
            {
                retry = false;
                _plan.CancelWatch();
                _searchHasGoal = false;
                PlanSearch(ruleNow);
            }

            Type05Point origin = StepOrigin();
            Type05SearchInput input = SearchInput(origin, ruleNow);
            if (!retry && _plan.Watching && StepWatch(_plan.WatchStep(in input), clipNow))
                return;
            if (!retry && _plan.QueueCount == 0 && StepWatch(_plan.WatchStep(in input), clipNow))
                return;

            Type05Lead lead;
            bool ranked;
            if (retry)
            {
                lead = _searchLead;
                ranked = _searchWalk == SearchWalk.Lead;
            }
            else
            {
                ranked = _plan.NextLead(ruleNow, out lead);
                if (!ranked)
                {
                    _plan.Fallback(in input, origin, _random, out Type05Point fallback);
                    lead = default;
                    lead.Point = fallback;
                }
            }

            Type05LeadReject reject = _plan.Walkable(input.Robot, lead.Point, out float metres);
            if (LeadChecked(lead, ranked, reject, metres, input, clipNow, ruleNow))
                return;
            if (reject != Type05LeadReject.None && _plan.NextLead(ruleNow, out lead))
            {
                ranked = true;
                reject = _plan.Walkable(input.Robot, lead.Point, out metres);
                if (LeadChecked(lead, true, reject, metres, input, clipNow, ruleNow))
                    return;
            }

            if (reject == Type05LeadReject.None)
            {
                Vector3 point = ToVector(lead.Point);
                _searchLead = lead;
                _searchHasGoal = true;
                _searchGoal = point;
                if (!ranked)
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] search fallback robot {NetworkObjectId} at {ruleNow:F3} point ({point.x:F2}, {point.y:F2}, {point.z:F2})"));
                NavMeshPathStatus route = RouteSearch(point);
                if (route == NavMeshPathStatus.PathComplete)
                {
                    GoSearch(ranked ? SearchWalk.Lead : SearchWalk.Fallback, point, Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits),
                        ruleNow + Type05SearchPlan.ApproachSeconds(metres, input.WalkSpeed), clipNow);
                    return;
                }

                if (CutTowardLead(lead, ranked, route, clipNow, ruleNow))
                    return;
                AimSearchWalk(ranked ? SearchWalk.Lead : SearchWalk.Fallback, point, 0f, ruleNow);
                FailedApproach("route none", ruleNow);
            }

            _searchHasGoal = false;
            if (StepWatch(_plan.WatchStep(in input), clipNow))
                return;

            PauseRight(clipNow);
        }

        // A lead's check before it moves the robot: a ranked lead's line; a lead with no complete route is cut toward
        // when a cuttable door stops its route (true), else a ranked one fails in the memory.
        private bool LeadChecked(in Type05Lead lead, bool ranked, Type05LeadReject reject, float metres, in Type05SearchInput input,
            double clipNow, double ruleNow)
        {
            if (ranked)
                LogLead(lead, reject, metres, ruleNow);
            if (reject != Type05LeadReject.NoRoute)
                return false;
            if (RouteCutAllowed && CutTowardLead(lead, ranked, RouteSearch(ToVector(lead.Point)), clipNow, ruleNow))
                return true;
            if (ranked)
                _plan.ApproachFailed(lead.Point, input.InvestigationMemory, false, ruleNow);
            return false;
        }

        // A lead's route came back partial: a cuttable door that stops it is cut in the walk's place (CutTowardSearch),
        // the lead kept for the ranked step after the cut.
        private bool CutTowardLead(in Type05Lead lead, bool ranked, NavMeshPathStatus route, double clipNow, double ruleNow)
        {
            Vector3 point = ToVector(lead.Point);
            if (!CutTowardSearch(ranked ? SearchWalk.Lead : SearchWalk.Fallback, point, Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits),
                    ruleNow, route, false, clipNow))
                return false;

            _searchLead = lead;
            _searchHasGoal = true;
            _searchGoal = point;
            return true;
        }

        // A search walk's route came back partial: a cuttable door that stops it is cut in the walk's place. Once the cut
        // commits the walk is tried again: the search's point and a watch through their own steps, a lead by the ranked
        // step. Once it ends unfinished the walk fails as one without a route (StepSearch).
        private bool CutTowardSearch(SearchWalk kind, Vector3 goal, float radius, double until, NavMeshPathStatus route, bool walking,
            double clipNow)
        {
            if (!InterceptRoute(route, goal, "search", walking, clipNow))
                return false;

            AimSearchWalk(kind, goal, radius, until);
            _searchCut = DoorBusy ? SearchCut.Running : SearchCut.Failed;
            return true;
        }

        // Host, when door work ends: the cut a search walk waited for committed (cut) or ended unfinished.
        private void SearchCutEnded(bool cut)
        {
            if (_searchCut == SearchCut.Running)
                _searchCut = cut ? SearchCut.Retry : SearchCut.Failed;
        }

        // A step's origin for the fallback and the watch: the last step's goal, else the search's point.
        private Type05Point StepOrigin() => _searchHasGoal ? ToPoint(_searchGoal) : _hunt.SearchPoint;

        // The watch's step: the walk to its point (deadline the watch's end), the turn to its origin, or the hold looking
        // over the origin. False when no watch takes the step.
        private bool StepWatch(Type05WatchStep step, double clipNow)
        {
            double ruleNow = RuleNow;
            Type05Point point = _plan.WatchPoint;
            Type05Point look = _plan.WatchLook;
            switch (step)
            {
                case Type05WatchStep.Walk:
                    LogWatch(ruleNow);
                    Vector3 goal = ToVector(point);
                    NavMeshPathStatus route = RouteSearch(goal);
                    if (route == NavMeshPathStatus.PathComplete)
                    {
                        GoSearch(SearchWalk.Watch, goal, Type05SearchTuning.WatchArrival, _plan.WatchUntil, clipNow);
                        return true;
                    }

                    if (CutTowardSearch(SearchWalk.Watch, goal, Type05SearchTuning.WatchArrival, _plan.WatchUntil, route, false, clipNow))
                        return true;
                    AimSearchWalk(SearchWalk.Watch, goal, 0f, _plan.WatchUntil);
                    FailedApproach("route none", ruleNow);
                    _searchAct = SearchAct.WatchHold;
                    StandForSense(clipNow);
                    return true;
                case Type05WatchStep.Turn:
                    LogWatch(ruleNow);
                    _senseLook = ToVector(look);
                    _senseHasLook = true;
                    TurnToward(_senseLook);
                    TurnSearch(SearchAct.WatchTurn, clipNow);
                    return true;
                case Type05WatchStep.Hold:
                    _senseLook = ToVector(look);
                    _senseHasLook = true;
                    WriteLook(State);
                    _lastLookWrite = ruleNow;
                    _searchAct = SearchAct.WatchHold;
                    StandForSense(clipNow);
                    return true;
                default:
                    return false;
            }
        }

        // The clear after the initial inspect with tactics off: with a flight the trail kept, the robot turns to look
        // ClearLookUnits along it; else it stands.
        private void ShowClear(double clipNow)
        {
            double ruleNow = RuleNow;
            bool flight = _hunt.TryFlight(out float x, out float z);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search clear robot {NetworkObjectId} at {ruleNow:F3}: until {_hunt.ClearAt:F3}, flight {(flight ? FormattableString.Invariant($"({x:F2}, {z:F2})") : "none")}"));
            if (!flight)
            {
                StandForSense(clipNow);
                return;
            }

            _senseLook = FlightLook(x, z);
            _senseHasLook = true;
            WriteLook(State);
            _lastLookWrite = ruleNow;
            _wantedYaw = Mathf.Atan2(x, z) * Mathf.Rad2Deg;
            _senseMove = SenseMove.Turn;
            ContinueTurn(clipNow);
        }

        // A clue for the running search, from a glimpse, a noise or a sight: the point moves and the time restarts, the
        // running action and the watch end, the plan ranks again from the clue with tactics, a listen ends, the head
        // looks above the new point and the robot walks there to inspect it. During an inspect, a clue the robot has no
        // complete route to only restarts the time and is kept: the inspect runs on and the next ranked step plans from it.
        // A routed search walk keeps its goal the same way, and a clue with a route replaces it. One path query per clue,
        // only while inspecting or on a routed search walk.
        // An accepted clue makes an order's search a real one for the clue's player.
        private void SearchClue(string source, int slot, bool hasClient, ulong clientId, Type05Point clue, double clipNow)
        {
            double ruleNow = RuleNow;
            double before = _hunt.Until;
            bool listening = _hunt.Stage == Type05SearchStage.Listen;
            bool keep = Type05Hearing.KeepsRunningSearch(Inspecting, RoutedSearchWalk, _world, ToPoint(transform.position), _hunt.SearchPoint, clue);
            bool accepted = keep ? _hunt.KeepClue(clue, ruleNow, _searchSeconds) : _hunt.SearchClue(clue, ruleNow, _searchSeconds);
            _senses.Searching = true;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search clue robot {NetworkObjectId} at {ruleNow:F3} slot {slot} client {(hasClient ? clientId.ToString(CultureInfo.InvariantCulture) : "none")}: source {source}, accepted {Flag(accepted)}{(keep && accepted ? (Inspecting ? ", inspect kept" : ", walk kept") : "")}, point ({clue.X:F2}, {clue.Y:F2}, {clue.Z:F2}), until {before:F3} -> {_hunt.Until:F3}"));
            if (accepted && _searchSource != Type05SearchSource.Real)
                PromoteOrder(hasClient ? clientId : Type05SearchInput.NoClient, source, ruleNow);

            if (!accepted || keep)
                return;

            CancelSearchAction("clue", clipNow, true);
            _plan.CancelWatch();
            _searchHasGoal = false;
            if (_hunt.Tactics)
                PlanSearch(ruleNow);
            if (listening)
                LogListen("end", source == "sight" ? "sight" : "clue", ruleNow);
            LookAtSearchPoint(ruleNow);
            RedirectSearch(clipNow);
        }

        // The search's point moved. A walk there takes the new route, cuts a door that stops it, or ends without one;
        // settling or holding, FinishWalk walks on; standing, the next step walks; any other step stops for the stand,
        // which walks.
        private void RedirectSearch(double clipNow)
        {
            if (_walkDropped != SenseNext.None || _step == MotionStep.SenseStand)
                return;

            if (_senseMove == SenseMove.Search)
            {
                if (_step == MotionStep.Settle || _step == MotionStep.Hold)
                {
                    _clueMoved = true;
                    return;
                }

                if (_step == MotionStep.Walk)
                {
                    Vector3 point = ToVector(_hunt.SearchPoint);
                    AimSearchWalk(SearchWalk.Travel, point, Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits), double.NaN);
                    NavMeshPathStatus route = RouteSearch(point);
                    if (route == NavMeshPathStatus.PathComplete && agent.isOnNavMesh && agent.SetPath(_path))
                    {
                        double ruleNow = RuleNow;
                        _cornerCursor = 1;
                        _cornerFactor = 1f;
                        _cornerSampleAt = ruleNow;
                        _deadline = ruleNow + Type05Gait.ApproachDeadline(Vector3.Distance(transform.position, _stop), _walkSpeed);
                        return;
                    }

                    if (CutTowardSearch(SearchWalk.Travel, point, Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits), double.NaN,
                            route, true, clipNow))
                        return;
                    EndWalk("route none");
                    return;
                }
            }

            StopForSense(SenseNext.Stand, "search clue", clipNow);
        }

        // The search ends: a real search that ran out at its deadline, a withdrawal's shortened one included, first leaves
        // a cold trail at its point; then its action and plan end, the minds end the sense, one write ends it, and the
        // work loop takes a fresh stop.
        private void EndSearch(string reason, double clipNow)
        {
            if (reason == "deadline" && _searchSource == Type05SearchSource.Real)
                RecordColdTrail(RuleNow);
            EndSearchAction(reason, clipNow, true);
            _senses.Outcome(Type05State.NoTarget, false, false);
            WriteSense(Type05ClipPlan.EndSense(State));
            LogSearchEnd(reason, "work", RuleNow);
            StopForSense(SenseNext.FreshStop, reason, clipNow);
        }

        // Something other than the search's own end takes the robot from a search: a sight, a scan, damage. The
        // running action and the plan end; with idle an inspect returns to idle, which the damage phases do themselves.
        private void EndSearchAction(string reason, double clipNow, bool idle)
        {
            CancelSearchAction(reason, clipNow, idle);
            _plan.Clear();
            _searchHasGoal = false;
        }

        // The search's running action ends unfinished and records nothing: a new generation, the search scan's sound
        // stops while its window lasts (or never starts), and with idle an inspect returns to idle without its scan.
        private void CancelSearchAction(string reason, double clipNow, bool idle)
        {
            _hunt.NextAction();
            if (_scanCueSent && clipNow < _scanCueStart + Type05ScanPlan.SearchScanSeconds)
                StopCueGroupHost(Type05CueGroup.Scanner);
            if (Inspecting)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] search inspect robot {NetworkObjectId} at {RuleNow:F3} interrupted ({reason})"));
            ResetSearchAction();
            Type05State state = State;
            if (!idle || state.Phase != Type05Phase.Inspecting)
                return;

            state = Type05ClipPlan.WithSearchScan(state, 0, 0f, 0.0);
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.BeginIdle(state, clipNow, fromClip, fromTime));
        }

        // Also forgets a search walk kept for its door cut: a search that begins, ends or takes a clue never walks it.
        private void ResetSearchAction()
        {
            _searchAct = SearchAct.None;
            _scanCueDue = false;
            _scanCueSent = false;
            _searchCut = SearchCut.None;
        }

        // An inspect clip or a focus hold runs.
        private bool Inspecting => _searchAct == SearchAct.Inspect || _searchAct == SearchAct.FocusHold;

        // A search walk whose route was found complete runs: GoSearch sets the move, the walk's end and every other
        // stop clear it, and a door cut or a failed route never sets it.
        private bool RoutedSearchWalk => _senseMove == SenseMove.Search;

        // A scan the state holds that shows now or starts later.
        private bool ScanActive(double clipNow)
        {
            Type05State state = State;
            return Type05ScanPlan.MovieTime(state, IsSpawned, clipNow, out _) || Type05ScanPlan.Ahead(state, IsSpawned, clipNow);
        }

        private void LookAtSearchPoint(double ruleNow)
        {
            _senseLook = SearchLook(ToVector(_hunt.SearchPoint));
            _senseHasLook = true;
            WriteLook(State);
            _lastLookWrite = ruleNow;
        }

        private static Vector3 SearchLook(Vector3 point) => point + Vector3.up * Type05BodyTuning.Metres(Type05SenseMind.ClueLookUnits);

        // An inspect without a focus looks LookMetres ahead on the floor, raised as the search's point look is.
        private Vector3 AheadLook() => SearchLook(transform.position + transform.forward * Type05SearchTuning.LookMetres);

        // ClearLookUnits from the eye along the flat direction (x, z), at eye height.
        private Vector3 FlightLook(float x, float z) => SightEye.position + new Vector3(x, 0f, z) * Type05BodyTuning.Metres(Type05HuntTuning.ClearLookUnits);

        // Why the lidar does or does not run, for the inspect line.
        private static string LidarReason(bool requested, bool runs, bool scan, bool searchLidar) =>
            runs ? "runs" : !requested ? "not requested" : !scan ? "scan off" : !searchLidar ? "search lidar off" : "scan running";

        private void LogInspect(SearchInspect kind, string clip, double start, double end, bool requested, bool allowed, string reason, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search inspect robot {NetworkObjectId} at {ruleNow:F3} {InspectText(kind)} clip {clip} start {start:F3} end {end:F3} lidar requested {Flag(requested)} allowed {Flag(allowed)} ({reason})"));
        }

        private void LogLead(in Type05Lead lead, Type05LeadReject reject, float metres, double ruleNow)
        {
            Type05Point p = lead.Point;
            string route = reject == Type05LeadReject.None
                ? FormattableString.Invariant($"complete ({metres:F2} m)")
                : "rejected (" + RejectText(reject) + ")";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search lead robot {NetworkObjectId} at {ruleNow:F3} rank {lead.Rank} kind {KindText(lead.Kind)} score {lead.Score:F2} point ({p.X:F2}, {p.Y:F2}, {p.Z:F2}) route {route}"));
        }

        private void LogWatch(double ruleNow)
        {
            Type05Point p = _plan.WatchPoint;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search watch robot {NetworkObjectId} at {ruleNow:F3} point ({p.X:F2}, {p.Y:F2}, {p.Z:F2}) until {_plan.WatchUntil:F3}"));
        }

        private void LogSearchEnd(string reason, string next, double ruleNow)
        {
            if (_hunt.Stage == Type05SearchStage.Listen)
                LogListen("end", reason, ruleNow);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search end robot {NetworkObjectId} at {ruleNow:F3} ({reason}): point ({_hunt.SearchPoint.X:F2}, {_hunt.SearchPoint.Y:F2}, {_hunt.SearchPoint.Z:F2}), next {next}"));
        }

        private void LogListen(string what, string reason, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search listen robot {NetworkObjectId} at {ruleNow:F3} {what} ({reason}): until {_hunt.ListenUntil:F3}"));
        }

        private static string InspectText(SearchInspect kind) =>
            kind == SearchInspect.Initial ? "initial" : kind == SearchInspect.Focus ? "focus" : "lead";

        private static string WalkText(SearchWalk kind)
        {
            switch (kind)
            {
                case SearchWalk.Travel:
                    return "point";
                case SearchWalk.Lead:
                    return "lead";
                case SearchWalk.Fallback:
                    return "fallback";
                default:
                    return "watch";
            }
        }

        private static string KindText(Type05LeadKind kind)
        {
            switch (kind)
            {
                case Type05LeadKind.Flank:
                    return "flank";
                case Type05LeadKind.Intercept:
                    return "intercept";
                case Type05LeadKind.Branch:
                    return "branch";
                case Type05LeadKind.Prediction:
                    return "predict";
                case Type05LeadKind.HidingArea:
                    return "hiding";
                case Type05LeadKind.PropCover:
                    return "cover";
                case Type05LeadKind.HidingSpot:
                    return "spot";
                default:
                    return "adjacent";
            }
        }

        private static string RejectText(Type05LeadReject reject)
        {
            switch (reject)
            {
                case Type05LeadReject.NoSnap:
                    return "no snap";
                case Type05LeadReject.NoRoute:
                    return "no route";
                case Type05LeadReject.Duplicate:
                    return "duplicate";
                case Type05LeadReject.Origin:
                    return "origin";
                case Type05LeadReject.Penalty:
                    return "penalty";
                case Type05LeadReject.Near:
                    return "too near";
                case Type05LeadReject.NoFit:
                    return "no fit";
                default:
                    return "none";
            }
        }
    }
}
