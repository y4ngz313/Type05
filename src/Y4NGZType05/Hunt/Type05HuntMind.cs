using System;

namespace Y4NGZType05
{
    /// <summary>Why a hunt ended. Every end but None begins a search.</summary>
    internal enum Type05HuntEnd : byte
    {
        None,
        TargetLost,
        TargetInvalid,
        NoRoute,
        ColdTrail,
        TrailTooLong,
        EndOfTrail,
        NoPoint,
        LowGrabGaveUp,
    }

    /// <summary>What the hunt does on a tick that does not see its target.</summary>
    internal enum Type05HuntStep : byte
    {
        /// <summary>Within the momentum: the target's real position feeds the trail.</summary>
        Momentum,
        /// <summary>Within the loss guard: nothing ends yet.</summary>
        Guard,
        /// <summary>The robot follows the trail to the last known point.</summary>
        Follow,
        /// <summary>The robot reached the last known point once: it looks for a push past it (Push).</summary>
        Push,
        /// <summary>The hunt ended (EndReason).</summary>
        Ended,
    }

    /// <summary>
    /// Where a search is: listening, walking to its point, clearing there, inspecting at its point, or taking the
    /// ranked steps after it.
    /// </summary>
    internal enum Type05SearchStage : byte
    {
        Listen,
        Travel,
        Clear,
        /// <summary>The initial inspect, at the search's point or where a failed walk there ended.</summary>
        Inspect,
        /// <summary>With tactics, the ranked steps after the initial inspect.</summary>
        Ranked,
    }

    /// <summary>
    /// The host's hunt and search rules, Unity-free. A hunt follows one target handle (slot and client) and keeps where
    /// it last knew the target to be. While seen the robot pursues the target's feet; after a loss the target's real
    /// position feeds the trail through the momentum, then only the trail it left (momentum points, sounds and one push
    /// momentum. The search walks to a point and inspects there, then clears or, with tactics, takes the ranked steps,
    /// until its time runs out; a clue moves the point and the search inspects again there, except that a clue the robot
    /// cannot reach while an inspect runs waits for the next ranked step. Points are metres, times
    /// rule-clock seconds.
    /// </summary>
    internal sealed class Type05HuntMind
    {
        private readonly Type05Point[] _trailPoints = new Type05Point[Type05HuntTuning.TrailPoints];
        private readonly double[] _trailTimes = new double[Type05HuntTuning.TrailPoints];
        private int _trailStart;
        private int _trailCount;
        // The trail belongs to the loss that began after the sight at _trailSeen.
        private bool _trailLive;
        private double _trailSeen;

        private bool _hasSighting;
        private Type05Point _sightingPoint;
        private double _sightingTime;
        private float _velocityX;
        private float _velocityZ;

        private bool _hasPathGoal;
        private Type05Point _pathGoal;

        private int _chaseStarts;
        private double _nextChaseStartAt;

        // Temporary speed burst (post-grab or first-spot surge): active while now < _burstUntil.
        private double _burstUntil;
        private float _burstFactor;
        private double _spotBurstReadyAt;

        private bool _wasActive;
        private bool _hasLeft;
        private double _leftAt;

        private bool _hasKeptClue;
        private Type05Point _keptClue;

        public Type05HuntMind()
        {
            Clear();
        }

        /// <summary>The hunted player's slot, or Type05State.NoTarget.</summary>
        public int Slot { get; private set; }

        /// <summary>The client that held Slot when the hunt took the target.</summary>
        public ulong ClientId { get; private set; }

        /// <summary>A hunt holds its target handle.</summary>
        public bool Active { get; private set; }

        /// <summary>The last tick saw the target.</summary>
        public bool Visible { get; private set; }

        public double SeenAt { get; private set; }

        public double FreshAt { get; private set; }

        public bool HasKnown { get; private set; }

        /// <summary>Where the hunt last knew the target to be: the feet while seen, then the trail's latest point.</summary>
        public Type05Point LastKnown { get; private set; }

        public bool Pushed { get; private set; }

        public bool Failed { get; private set; }

        public int Pushes { get; private set; }

        public int Sounds { get; private set; }

        public int Tracked { get; private set; }

        public int TrailCount => _trailCount;

        public Type05HuntEnd EndReason { get; private set; }

        /// <summary>The dot of the target's aim with the flat direction from the target to the robot, at the last entitled read.</summary>
        public float AimDot { get; private set; }

        /// <summary>The target aimed away at the last entitled read.</summary>
        public bool AimsAway { get; private set; }

        /// <summary>The rule time from which the pursuit's path may be rebuilt for a moved goal.</summary>
        public double NextPathAt { get; private set; }

        /// <summary>The chase gait of this hunt: walk_chase_01, or the alternating variant's.</summary>
        public Type05Clip GaitClip { get; private set; }

        public Type05SearchStage Stage { get; private set; }

        public Type05Point SearchPoint { get; private set; }

        public double Until { get; private set; }

        public double ListenUntil { get; private set; }

        public double ClearAt { get; private set; }

        /// <summary>The search takes the ranked steps after its point: SearchTactics as it was when the search began.</summary>
        public bool Tactics { get; private set; }

        /// <summary>The search action's generation: each new action and each cancel takes the next, so an older action's completion is stale.</summary>
        public int Generation { get; private set; }

        /// <summary>The initial inspect runs at the search's point; false when the walk there failed and it runs where the robot stands.</summary>
        public bool Arrived { get; private set; }

        /// <summary>
        /// The chase speed: huntSpeed times ChaseFactor, times the larger of the look-away PursuitFactor and any active
        /// temporary burstFactor, and the personality's chase factor (Type05Personality.ChaseFactor) on top.
        /// </summary>
        public static float ChaseSpeed(float huntSpeed, bool away, float personality, float burstFactor = 1f)
        {
            float pursuit = MathF.Max(away ? Type05HuntTuning.PursuitFactor : 1f, MathF.Max(1f, burstFactor));
            return huntSpeed * Type05HuntTuning.ChaseFactor * pursuit * personality;
        }

        /// <summary>Arms a post-catch chase speed surge for durationSeconds at factor.</summary>
        public void TriggerCatchBurst(double now, float durationSeconds, float factor)
        {
            if (durationSeconds <= 0f || factor <= 1f)
                return;

            double until = now + durationSeconds;
            if (until > _burstUntil)
                _burstUntil = until;
            if (factor > _burstFactor)
                _burstFactor = factor;
        }

        /// <summary>
        /// Arms a first-spot chase speed surge for durationSeconds at factor if the cooldown has elapsed;
        /// returns true when triggered.
        /// </summary>
        public bool TryTriggerSpotBurst(double now, float durationSeconds, float factor, float cooldownSeconds)
        {
            if (durationSeconds <= 0f || factor <= 1f || now < _spotBurstReadyAt)
                return false;

            _spotBurstReadyAt = now + Math.Max(0f, cooldownSeconds);
            TriggerCatchBurst(now, durationSeconds, factor);
            return true;
        }

        /// <summary>Returns the active burst factor now, or 1 when no burst is running.</summary>
        public float ActiveBurstFactor(double now)
        {
            if (now < _burstUntil && _burstFactor > 1f)
                return _burstFactor;

            _burstFactor = 1f;
            return 1f;
        }

        /// <summary>
        /// The dot of the aim (x, y, z) with the flat direction from target to robot; 0 when they stand on one spot
        /// seen from above.
        /// </summary>
        public static float AimDotToward(float aimX, float aimY, float aimZ, Type05Point target, Type05Point robot)
        {
            float dx = robot.X - target.X;
            float dz = robot.Z - target.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            return length > 0f ? (aimX * dx + aimZ * dz) / length : 0f;
        }

        /// <summary>The seconds before a path to a goal distance metres away may be rebuilt for a moved goal.</summary>
        public static double RepathInterval(float distance)
        {
            double far = (distance - Type05BodyTuning.Metres(Type05HuntTuning.RepathNearUnits))
                / Type05BodyTuning.Metres(Type05HuntTuning.RepathFarSpanUnits);
            return Type05HuntTuning.RepathBaseSeconds + Type05HuntTuning.RepathSpanSeconds * Math.Clamp(far, 0.0, 1.0);
        }

        /// <summary>A NavMesh point found for raw is kept within SnapShiftUnits (straight) and SnapRiseUnits of height.</summary>
        public static bool SnapAccepted(Type05Point raw, Type05Point snapped)
        {
            return Type05Point.Distance(raw, snapped) <= Type05BodyTuning.Metres(Type05HuntTuning.SnapShiftUnits)
                && Math.Abs(snapped.Y - raw.Y) <= Type05BodyTuning.Metres(Type05HuntTuning.SnapRiseUnits);
        }

        /// <summary>A queued chase start plays on the first leg only for a player read (seen or within the momentum) at ChaseStartSkipUnits or farther.</summary>
        public static bool ChaseStartAllowed(bool targetRead, float distance) =>
            targetRead && distance >= Type05BodyTuning.Metres(Type05HuntTuning.ChaseStartSkipUnits);

        /// <summary>A chase start ends at its last frame, after ChaseStartMaxSeconds, or for a player read as nearer than ChaseStartSkipUnits.</summary>
        public static bool ChaseStartEnds(float walkPhase, double elapsed, bool targetRead, float distance) =>
            walkPhase >= 1f || elapsed >= Type05HuntTuning.ChaseStartMaxSeconds
            || (targetRead && distance < Type05BodyTuning.Metres(Type05HuntTuning.ChaseStartSkipUnits));

        /// <summary>
        /// A seen player whose feet are within CatchStopMetres holds the chase; a held chase lets go only beyond
        /// CatchResumeMetres. distance is the straight-line distance admission measures, robot to feet.
        /// </summary>
        public static bool HoldsAtTolerance(bool seen, float distance, bool held)
        {
            return seen && distance <= (held ? Type05HuntTuning.CatchResumeMetres : Type05HuntTuning.CatchStopMetres);
        }

        /// <summary>A visible player nearer than ReadyReachUnits is in reach.</summary>
        public static bool InReach(bool visible, float distance) =>
            visible && distance < Type05BodyTuning.Metres(Type05HuntTuning.ReadyReachUnits);

        /// <summary>The listen after a lost hunt happens with the personality and its listening on.</summary>
        public static bool ListenAllowed(bool personality, bool listening) => personality && listening;

        /// <summary>The hunt takes a target handle seen at feet now: a new trail, no aim read yet, no path goal.</summary>
        public void Begin(int slot, ulong clientId, Type05Point feet, double now)
        {
            Slot = slot;
            ClientId = clientId;
            Active = true;
            EndReason = Type05HuntEnd.None;
            _trailLive = false;
            _trailCount = 0;
            _trailStart = 0;
            Pushed = false;
            Failed = false;
            Pushes = 0;
            Sounds = 0;
            Tracked = 0;
            _hasSighting = false;
            _velocityX = 0f;
            _velocityZ = 0f;
            AimDot = 0f;
            AimsAway = false;
            _hasPathGoal = false;
            NextPathAt = now;
            Sighted(feet, now);
        }

        /// <summary>
        /// The target is seen at feet now: it is the last known point, and the next loss starts a new trail. The observed
        /// velocity comes from the last sighting when it is under ObservationSeconds old, capped; else it is zero.
        /// </summary>
        public void Sighted(Type05Point feet, double now)
        {
            if (_hasSighting && now > _sightingTime && now - _sightingTime < Type05HuntTuning.ObservationSeconds)
            {
                float dt = (float)(now - _sightingTime);
                _velocityX = (feet.X - _sightingPoint.X) / dt;
                _velocityZ = (feet.Z - _sightingPoint.Z) / dt;
                float speed = MathF.Sqrt(_velocityX * _velocityX + _velocityZ * _velocityZ);
                float cap = Type05BodyTuning.Metres(Type05HuntTuning.ObservationMaxSpeedUnits);
                if (speed > cap)
                {
                    _velocityX *= cap / speed;
                    _velocityZ *= cap / speed;
                }
            }
            else
            {
                _velocityX = 0f;
                _velocityZ = 0f;
            }

            _hasSighting = true;
            _sightingPoint = feet;
            _sightingTime = now;
            LastKnown = feet;
            HasKnown = true;
            SeenAt = now;
            Visible = true;
            _trailLive = false;
        }

        /// <summary>The target's aim and both feet, read while seen or within the momentum, set the speed's branch.</summary>
        public void Entitle(float aimX, float aimY, float aimZ, Type05Point target, Type05Point robot)
        {
            AimDot = AimDotToward(aimX, aimY, aimZ, target, robot);
            AimsAway = Type05Point.PlanarDistance(target, robot) > 0f && AimDot <= Type05HuntTuning.AimAwayDot;
        }

        /// <summary>
        /// A tick that does not see the target. An untargetable target feeds nothing and ends the hunt past the loss
        /// guard. Otherwise the loss's trail starts with the last known point at the last sight; within the momentum the
        /// caller tracks the real position; within the guard nothing ends; then a failed route, a cold trail, a trail too
        /// long or no point ends the hunt, and the robot at the last known point (robot's feet) asks once for a push,
        /// ending at the trail's end the second time.
        /// </summary>
        public Type05HuntStep Unseen(double now, float momentum, bool targetable, Type05Point robot)
        {
            Visible = false;
            double lost = now - SeenAt;
            if (!targetable)
            {
                _trailLive = false;
                return lost > Type05HuntTuning.LossGuardSeconds ? End(Type05HuntEnd.TargetInvalid) : Type05HuntStep.Guard;
            }

            if (!_trailLive || _trailSeen != SeenAt)
            {
                _trailLive = true;
                _trailSeen = SeenAt;
                FreshAt = SeenAt;
                _trailStart = 0;
                _trailCount = 0;
                Pushed = false;
                Failed = false;
                Pushes = 0;
                Sounds = 0;
                Tracked = 0;
                if (HasKnown)
                    Remember(LastKnown, SeenAt);
            }

            if (lost <= momentum)
                return Type05HuntStep.Momentum;
            if (lost <= Type05HuntTuning.LossGuardSeconds)
                return Type05HuntStep.Guard;
            if (Failed)
                return End(Type05HuntEnd.NoRoute);
            if (now - FreshAt > Type05HuntTuning.FreshSeconds)
                return End(Type05HuntEnd.ColdTrail);
            if (lost > Type05HuntTuning.LongestSeconds)
                return End(Type05HuntEnd.TrailTooLong);
            if (!HasKnown)
                return End(Type05HuntEnd.NoPoint);
            if (TrailEndReached(robot))
                return Pushed ? End(Type05HuntEnd.EndOfTrail) : Type05HuntStep.Push;
            return Type05HuntStep.Follow;
        }

        /// <summary>The target's real position, snapped, within the momentum: the last known point and a fresh trail point.</summary>
        public void Track(Type05Point point, double now)
        {
            LastKnown = point;
            HasKnown = true;
            FreshAt = now;
            Tracked++;
            Remember(point, now);
        }

        /// <summary>
        /// A sound of the target, admitted by the caller's hearing and snapped: refused under SoundAfterSightSeconds after
        /// the last sight; else it is the last known point and, on the loss's live trail, a fresh point that clears the
        /// push and the failed route.
        /// </summary>
        public bool Heard(Type05Point point, double now)
        {
            if (!Active || now - SeenAt < Type05HuntTuning.SoundAfterSightSeconds)
                return false;

            LastKnown = point;
            HasKnown = true;
            if (_trailLive && _trailSeen == SeenAt && EndReason == Type05HuntEnd.None)
            {
                FreshAt = now;
                Sounds++;
                Pushed = false;
                Failed = false;
                Remember(point, now);
            }

            return true;
        }

        /// <summary>The robot's feet are at the last known point: under TrailReachHeightUnits of height and within TrailReachUnits seen from above.</summary>
        public bool TrailEndReached(Type05Point robot)
        {
            float reach = Type05BodyTuning.Metres(Type05HuntTuning.TrailReachUnits);
            return Math.Abs(LastKnown.Y - robot.Y) < Type05BodyTuning.Metres(Type05HuntTuning.TrailReachHeightUnits)
                && Type05Point.PlanarDistance(LastKnown, robot) < reach;
        }

        /// <summary>The push's result: a found point becomes the last known point (not a trail point); none ends the hunt at the trail's end.</summary>
        public bool Push(bool found, Type05Point point)
        {
            Pushed = true;
            if (!found)
            {
                End(Type05HuntEnd.EndOfTrail);
                return false;
            }

            LastKnown = point;
            Pushes++;
            return true;
        }

        /// <summary>
        /// The flat direction the target fled: from the oldest trail point within FlightWindowSeconds of the newest to the
        /// newest, when FlightMinUnits or longer; else the observed velocity at FlightMinSpeedUnits or faster.
        /// </summary>
        public bool TryFlight(out float x, out float z)
        {
            x = 0f;
            z = 0f;
            if (_trailCount > 0)
            {
                int newest = (_trailStart + _trailCount - 1) % _trailPoints.Length;
                for (int i = 0; i < _trailCount - 1; i++)
                {
                    int index = (_trailStart + i) % _trailPoints.Length;
                    if (_trailTimes[newest] - _trailTimes[index] > Type05HuntTuning.FlightWindowSeconds)
                        continue;

                    float dx = _trailPoints[newest].X - _trailPoints[index].X;
                    float dz = _trailPoints[newest].Z - _trailPoints[index].Z;
                    float length = MathF.Sqrt(dx * dx + dz * dz);
                    if (length >= Type05BodyTuning.Metres(Type05HuntTuning.FlightMinUnits))
                    {
                        x = dx / length;
                        z = dz / length;
                        return true;
                    }

                    break;
                }
            }

            float speed = MathF.Sqrt(_velocityX * _velocityX + _velocityZ * _velocityZ);
            if (speed > 0f && speed >= Type05BodyTuning.Metres(Type05HuntTuning.FlightMinSpeedUnits))
            {
                x = _velocityX / speed;
                z = _velocityZ / speed;
                return true;
            }

            return false;
        }

        /// <summary>
        /// The flat direction the listen looks: the flight (TryFlight); without one, from robot toward point when point
        /// lies farther than minDistance on the flat; else none.
        /// </summary>
        public bool TryListenDirection(Type05Point robot, Type05Point point, float minDistance, out float x, out float z)
        {
            if (TryFlight(out x, out z))
                return true;

            float length = Type05Point.PlanarDistance(robot, point);
            if (length <= minDistance)
                return false;

            x = (point.X - robot.X) / length;
            z = (point.Z - robot.Z) / length;
            return true;
        }

        /// <summary>
        /// The route to the last known point failed now. While seen or within the momentum the caller stands and retries;
        /// after it the route is marked failed, which ends the hunt at the next unseen tick. True when this marked it.
        /// </summary>
        public bool RouteFailed(double now, float momentum)
        {
            if (Visible || now - SeenAt <= momentum || Failed)
                return false;

            Failed = true;
            return true;
        }

        /// <summary>The pursuit's path is due for a goal that moved more than RepathMoveUnits since the last build, from NextPathAt.</summary>
        public bool RepathDue(Type05Point goal, double now)
        {
            return !_hasPathGoal
                || (now >= NextPathAt && Type05Point.Distance(goal, _pathGoal) > Type05BodyTuning.Metres(Type05HuntTuning.RepathMoveUnits));
        }

        /// <summary>A path to goal, distance metres from the robot, was built (or tried) now.</summary>
        public void PathBuilt(Type05Point goal, float distance, double now)
        {
            _pathGoal = goal;
            _hasPathGoal = true;
            NextPathAt = now + RepathInterval(distance);
        }

        /// <summary>
        /// A hunt begins with the robot at robotSpeed m/s. With variants on, each hunt alternates the chase gait, and a
        /// chase start (its variant's) is queued when the robot is slow enough and the last one was ChaseStartCooldownSeconds
        /// ago or more. With variants off the gait is walk_chase_01 and nothing is queued.
        /// </summary>
        public bool QueueChaseStart(bool variants, float robotSpeed, double now, out Type05Clip start)
        {
            start = Type05Clip.ChaseStart1;
            if (!variants)
            {
                GaitClip = Type05Clip.WalkChase1;
                return false;
            }

            _chaseStarts++;
            bool second = (_chaseStarts - 1) % 2 == 1;
            GaitClip = second ? Type05Clip.WalkChase2 : Type05Clip.WalkChase1;
            start = second ? Type05Clip.ChaseStart2 : Type05Clip.ChaseStart1;
            if (now < _nextChaseStartAt || robotSpeed > Type05BodyTuning.Metres(Type05HuntTuning.ChaseStartMaxSpeedUnits))
                return false;

            _nextChaseStartAt = now + Type05HuntTuning.ChaseStartCooldownSeconds;
            return true;
        }

        /// <summary>
        /// Whether a hunt is recent at now: one runs (active: verifying, hunting or searching), or the last one stopped
        /// running under RecentHuntSeconds ago, as first sampled inactive.
        /// </summary>
        public bool RecentHunt(bool active, double now)
        {
            if (active)
            {
                _wasActive = true;
                return true;
            }

            if (_wasActive)
            {
                _wasActive = false;
                _hasLeft = true;
                _leftAt = now;
            }

            return _hasLeft && now - _leftAt < Type05HuntTuning.RecentHuntSeconds;
        }

        /// <summary>The target handle ends; the last known point and the trail stay as the search's evidence.</summary>
        public void ClearHandle()
        {
            Slot = Type05State.NoTarget;
            ClientId = 0UL;
            Active = false;
            Visible = false;
        }

        /// <summary>
        /// The mind moved to another body: what the old body read and planned goes (the trail, the push, a failed route,
        /// the path goal and its rebuild time, the aim read), while the handle, the last known point, the sight and
        /// fresh times, the target's flight and the search stay.
        /// </summary>
        public void DropTrail()
        {
            _trailLive = false;
            _trailStart = 0;
            _trailCount = 0;
            _trailSeen = 0.0;
            Pushed = false;
            Failed = false;
            _hasPathGoal = false;
            NextPathAt = 0.0;
            AimDot = 0f;
            AimsAway = false;
        }

        /// <summary>
        /// The search goes on from another body: an initial inspect the old body began walks to the search's point
        /// again; every other stage, the point, the times, the tactics and the generation stay.
        /// </summary>
        public void ResumeSearch()
        {
            if (Stage != Type05SearchStage.Inspect)
                return;

            Stage = Type05SearchStage.Travel;
            Arrived = false;
        }

        /// <summary>
        /// A search of searchSeconds at point from now: a listen of listenSeconds first when that is above 0, else the walk.
        /// A search after a hunt keeps the hunt's trail for its flight; any other forgets it. With tactics the ranked
        /// steps follow the point. Any running action is stale and a kept clue goes.
        /// </summary>
        public void BeginSearch(Type05Point point, double now, float searchSeconds, float listenSeconds, bool afterHunt, bool tactics)
        {
            ClearHandle();
            if (!afterHunt)
                ForgetTrail();
            SearchPoint = point;
            Until = now + searchSeconds;
            ListenUntil = listenSeconds > 0f ? now + listenSeconds : now;
            Stage = listenSeconds > 0f ? Type05SearchStage.Listen : Type05SearchStage.Travel;
            ClearAt = 0.0;
            Tactics = tactics;
            Arrived = false;
            _hasKeptClue = false;
            Generation++;
        }

        /// <summary>
        /// A clue moves the search's point and restarts its time; it ends a listen, a clear, an inspect or the ranked
        /// steps, and the robot walks again to inspect at the new point. Any running action is stale and a kept clue goes.
        /// A point that is not finite changes nothing: false.
        /// </summary>
        public bool SearchClue(Type05Point point, double now, float searchSeconds)
        {
            if (!Type05SightObservation.Finite(point))
                return false;

            SearchPoint = point;
            Until = now + searchSeconds;
            Stage = Type05SearchStage.Travel;
            ClearAt = 0.0;
            Arrived = false;
            _hasKeptClue = false;
            Generation++;
            return true;
        }

        /// <summary>
        /// A clue heard while an inspect runs, at a point the robot has no complete route to: the time restarts as for
        /// SearchClue, the point waits as the kept clue (the newest replaces an older one) for TakeKeptClue, and the
        /// search's point, its stage and the running action stay. A point that is not finite changes nothing: false.
        /// </summary>
        public bool KeepClue(Type05Point point, double now, float searchSeconds)
        {
            if (!Type05SightObservation.Finite(point))
                return false;

            _keptClue = point;
            _hasKeptClue = true;
            Until = now + searchSeconds;
            return true;
        }

        /// <summary>The kept clue, when there is one, becomes the search's point: true when it did.</summary>
        public bool TakeKeptClue()
        {
            if (!_hasKeptClue)
                return false;

            SearchPoint = _keptClue;
            _hasKeptClue = false;
            return true;
        }

        /// <summary>
        /// Door work paused the search: its time runs seconds longer. A hunt in progress (a held target handle) or
        /// seconds of 0 or less changes nothing.
        /// </summary>
        public void ExtendSearch(double seconds)
        {
            if (seconds > 0.0 && !Active)
                Until += seconds;
        }

        /// <summary>The search's time ran out.</summary>
        public bool SearchExpired(double now) => now > Until;

        /// <summary>The search's time restarts: it runs out searchSeconds after now.</summary>
        public void RestartSearch(double now, float searchSeconds) => Until = now + searchSeconds;

        /// <summary>The search runs out no later than until.</summary>
        public void ShortenSearch(double until) => Until = Math.Min(Until, until);

        /// <summary>The listen is over at now.</summary>
        public bool ListenDone(double now) => Stage == Type05SearchStage.Listen && now >= ListenUntil;

        /// <summary>The listen ends; the robot walks to the point.</summary>
        public void EndListen() => Stage = Type05SearchStage.Travel;

        /// <summary>After the initial inspect without tactics: the clear lasts ClearMinSeconds to ClearMaxSeconds, fraction (0 to 1) of the way.</summary>
        public void SearchArrived(double now, double fraction)
        {
            Stage = Type05SearchStage.Clear;
            ClearAt = now + Type05HuntTuning.ClearMinSeconds + (Type05HuntTuning.ClearMaxSeconds - Type05HuntTuning.ClearMinSeconds) * fraction;
        }

        /// <summary>The clear is over at now.</summary>
        public bool Cleared(double now) => Stage == Type05SearchStage.Clear && now >= ClearAt;

        /// <summary>A new search action, or the cancel of the running one: the next generation.</summary>
        public int NextAction() => ++Generation;

        /// <summary>The action of generation is still the search's running one.</summary>
        public bool Current(int generation) => generation == Generation;

        /// <summary>
        /// The walk to the search's point ended: the initial inspect follows, at the point when arrived, else where the
        /// robot stands; an inspect away from the point records nothing it saw.
        /// </summary>
        public void SearchReached(bool arrived)
        {
            Stage = Type05SearchStage.Inspect;
            Arrived = arrived;
        }

        /// <summary>
        /// The initial inspect of generation ended: true once, while it is the search's running action; then the ranked
        /// steps with tactics, else the clear (fraction as in SearchArrived). A stale generation or another stage
        /// changes nothing.
        /// </summary>
        public bool InspectDone(int generation, double now, double fraction)
        {
            if (Stage != Type05SearchStage.Inspect || generation != Generation)
                return false;

            if (Tactics)
                Stage = Type05SearchStage.Ranked;
            else
                SearchArrived(now, fraction);
            return true;
        }

        /// <summary>The despawn and round reset: no handle, trail, chase start count, recent hunt or search.</summary>
        public void Clear()
        {
            ClearHandle();
            EndReason = Type05HuntEnd.None;
            ForgetTrail();
            LastKnown = default;
            HasKnown = false;
            SeenAt = 0.0;
            FreshAt = 0.0;
            AimDot = 0f;
            AimsAway = false;
            _hasPathGoal = false;
            NextPathAt = 0.0;
            _chaseStarts = 0;
            _nextChaseStartAt = 0.0;
            _burstUntil = double.NegativeInfinity;
            _burstFactor = 1f;
            _spotBurstReadyAt = double.NegativeInfinity;
            GaitClip = Type05Clip.WalkChase1;
            _wasActive = false;
            _hasLeft = false;
            _leftAt = 0.0;
            Stage = Type05SearchStage.Travel;
            SearchPoint = default;
            Until = 0.0;
            ListenUntil = 0.0;
            ClearAt = 0.0;
            Tactics = false;
            Arrived = false;
            _hasKeptClue = false;
            _keptClue = default;
            Generation++;
        }

        private Type05HuntStep End(Type05HuntEnd reason)
        {
            EndReason = reason;
            return Type05HuntStep.Ended;
        }

        private void Remember(Type05Point point, double now)
        {
            if (_trailCount == _trailPoints.Length)
            {
                _trailStart = (_trailStart + 1) % _trailPoints.Length;
                _trailCount--;
            }

            int index = (_trailStart + _trailCount) % _trailPoints.Length;
            _trailPoints[index] = point;
            _trailTimes[index] = now;
            _trailCount++;
        }

        private void ForgetTrail()
        {
            _trailLive = false;
            _trailStart = 0;
            _trailCount = 0;
            Pushed = false;
            Failed = false;
            Pushes = 0;
            Sounds = 0;
            Tracked = 0;
            _hasSighting = false;
            _velocityX = 0f;
            _velocityZ = 0f;
        }
    }
}
