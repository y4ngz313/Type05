using System;

namespace Y4NGZType05
{
    /// <summary>The kinds of search lead, in the order the planner gathers them (an equal score keeps this order).</summary>
    internal enum Type05LeadKind : byte
    {
        /// <summary>A corner of a prop the hunted player escaped to before.</summary>
        Flank,
        /// <summary>A branch the robot can reach ahead of the player's route.</summary>
        Intercept,
        /// <summary>An area near the last known point.</summary>
        Branch,
        /// <summary>Where the player's velocity takes them.</summary>
        Prediction,
        /// <summary>A remembered hiding area.</summary>
        HidingArea,
        /// <summary>A corner of a nearby solid prop.</summary>
        PropCover,
        /// <summary>An area that looks like a hiding place.</summary>
        HidingSpot,
        /// <summary>An area joined to the last known point's area.</summary>
        Adjacent,
    }

    /// <summary>Why a ranked lead was not admitted.</summary>
    internal enum Type05LeadReject : byte
    {
        None,
        /// <summary>The point does not snap onto the NavMesh within the limits.</summary>
        NoSnap,
        /// <summary>No complete route.</summary>
        NoRoute,
        /// <summary>Within 1.016 m of a lead already admitted.</summary>
        Duplicate,
        /// <summary>Not over 1.016 m from the search origin.</summary>
        Origin,
        /// <summary>A penalty of 3 or more with investigation memory on.</summary>
        Penalty,
        /// <summary>At a step: not farther than 1.143 m from the robot.</summary>
        Near,
        /// <summary>The robot's hull does not fit at the snapped point.</summary>
        NoFit,
    }

    /// <summary>One lead: where to walk and, for some, what to look at.</summary>
    internal struct Type05Lead
    {
        /// <summary>The kind of lead; it sets the base score.</summary>
        public Type05LeadKind Kind;

        /// <summary>The point to walk to; the point snapped onto the NavMesh once admitted.</summary>
        public Type05Point Point;

        /// <summary>A focus to inspect on arrival; a lead with one always asks for the lidar.</summary>
        public bool HasFocus;
        public Type05Point Focus;

        /// <summary>The hiding kind a spot lead was classified with; Open when HasHide is false.</summary>
        public bool HasHide;
        public Type05HideKind Hide;

        /// <summary>The final score, and the gathering order that breaks a tie.</summary>
        public float Score;
        public int Order;

        /// <summary>The position in the ranking, 0 first.</summary>
        public int Rank;

        /// <summary>Admitted to the queue; otherwise Reject says why.</summary>
        public bool Admitted;
        public Type05LeadReject Reject;

        /// <summary>A complete route was found (RouteLength); a cheaply admitted lead still needs one before it moves the robot.</summary>
        public bool RouteChecked;
        public float RouteLength;
    }

    /// <summary>What the plan reads of the robot and the search at a call.</summary>
    internal struct Type05SearchInput
    {
        /// <summary>A search with no known player scores no hiding kind: no client holds this id.</summary>
        public const ulong NoClient = ulong.MaxValue;

        /// <summary>The search's origin: the last known point at a plan, the goal or last known point at a step.</summary>
        public Type05Point Origin;
        /// <summary>The robot's position.</summary>
        public Type05Point Robot;
        public Type05Point Eye;

        /// <summary>The robot's flat facing, which need not be normalised.</summary>
        public float ForwardX;
        public float ForwardZ;
        public double Now;
        public double SearchUntil;
        public float WalkSpeed;
        public float HuntSpeed;

        /// <summary>The hunted player's client, whose learned hiding kinds score the leads, or NoClient.</summary>
        public ulong TargetClientId;

        public bool InvestigationMemory;
        public bool PredictiveSearch;
        public bool HidingMemory;
        public bool SearchMemory;
        public bool PersonalityLearning;
    }

    /// <summary>What the watch step asks of the robot.</summary>
    internal enum Type05WatchStep : byte
    {
        /// <summary>No watch handles this step.</summary>
        None,
        /// <summary>Walk to the watch point.</summary>
        Walk,
        /// <summary>First arrival: turn toward the watch look point.</summary>
        Turn,
        /// <summary>Stand and look at the watch look point.</summary>
        Hold,
    }

    /// <summary>
    /// The search's lead planner, Unity-free: it gathers leads around the last known point, scores and ranks them,
    /// admits the first twelve against the world, hands them out one at a time, picks the adjacent fallback, runs the
    /// watch step and keeps what an inspection saw. It asks the world for every level fact and the memory and
    /// personality for everything learned, and allocates nothing after construction.
    /// </summary>
    internal sealed class Type05SearchPlan
    {
        private struct Branch
        {
            public int Area;
            public Type05Point Point;
            public float Route;
            public float Ahead;
            public float AheadMetres;
            public float Score;
        }

        private const int DesiredCapacity = 32;

        private readonly IType05SearchWorld _world;
        private readonly Type05SearchMemory _memory;
        private readonly Type05Personality _personality;

        private readonly Type05Lead[] _desired = new Type05Lead[DesiredCapacity];
        private readonly int[] _order = new int[DesiredCapacity];
        private int _desiredCount;
        private readonly Type05Lead[] _considered = new Type05Lead[Type05SearchTuning.RankLimit];
        private int _consideredCount;
        private readonly Type05Lead[] _queue = new Type05Lead[Type05SearchTuning.RankLimit];
        private int _queueHead;
        private int _queueCount;
        private int _admitted;
        private int _pathQueries;
        private readonly int[] _kindCounts = new int[8];

        private readonly int[] _timeoutX = new int[Type05SearchTuning.TimeoutLimit];
        private readonly int[] _timeoutY = new int[Type05SearchTuning.TimeoutLimit];
        private readonly int[] _timeoutZ = new int[Type05SearchTuning.TimeoutLimit];
        private readonly double[] _timeoutUntil = new double[Type05SearchTuning.TimeoutLimit];
        private int _timeoutCount;

        private readonly int[] _neighbours = new int[Type05SearchTuning.NeighbourLimit];
        private readonly int[] _walkArea = new int[Type05SearchTuning.WalkLimit];
        private readonly float[] _walkRoute = new float[Type05SearchTuning.WalkLimit];
        private readonly int[] _walkDepth = new int[Type05SearchTuning.WalkLimit];
        private readonly Branch[] _branches = new Branch[Type05SearchTuning.WalkLimit];
        private readonly int[] _branchOrder = new int[Type05SearchTuning.WalkLimit];
        private int _branchCount;

        private readonly Type05Cover[] _covers = new Type05Cover[Type05SearchTuning.CoverLimit];
        private readonly Type05Lead[] _flanks = new Type05Lead[Type05SearchTuning.FlankLeads];
        private readonly Type05Point[] _hidingPoints = new Type05Point[Type05SearchTuning.HidingAreaLeads];
        private readonly Type05Point[] _adjacentPoints = new Type05Point[Type05SearchTuning.NeighbourLimit];
        private readonly float[] _adjacentDots = new float[Type05SearchTuning.NeighbourLimit];
        private readonly bool[] _adjacentTaken = new bool[Type05SearchTuning.NeighbourLimit];

        private readonly Type05Point[] _samplePoints = new Type05Point[2 + Type05SearchTuning.SampleCorners];
        private readonly int[] _sampleAreas = new int[2 + Type05SearchTuning.SampleCorners];

        private bool _velocityDirection;
        private float _velocityX;
        private float _velocityZ;

        private bool _watching;
        private bool _watchTurned;
        private double _watchUntil;
        private double _nextWatchAt;
        private Type05Point _watchPoint;
        private Type05Point _watchLook;

        /// <summary>A planner reading the world, the memory and the personality of one robot; the caller keeps all three for the robot's life.</summary>
        public Type05SearchPlan(IType05SearchWorld world, Type05SearchMemory memory, Type05Personality personality)
        {
            _world = world;
            _memory = memory;
            _personality = personality;
            Clear();
        }

        /// <summary>The ranked leads still queued.</summary>
        public int QueueCount => _queueCount;

        /// <summary>How many ranked leads the last plan considered (at most 12).</summary>
        public int ConsideredCount => _consideredCount;

        /// <summary>How many of them were admitted.</summary>
        public int AdmittedCount => _admitted;

        /// <summary>The last plan gathered this many leads of a kind.</summary>
        public int KindCount(Type05LeadKind kind) => _kindCounts[(int)kind];

        /// <summary>The leads the last plan gathered, all kinds.</summary>
        public int GatheredCount => _desiredCount;

        /// <summary>A watch is running.</summary>
        public bool Watching => _watching;

        /// <summary>The watch's point to walk to.</summary>
        public Type05Point WatchPoint => _watchPoint;

        /// <summary>The point the watching robot looks at: the origin 1.27 m up.</summary>
        public Type05Point WatchLook => _watchLook;

        /// <summary>The time the running watch ends.</summary>
        public double WatchUntil => _watchUntil;

        /// <summary>The ranked lead, 0 first, the last plan considered (admitted or not), for the plan's log.</summary>
        public Type05Lead GetConsidered(int rank) => _considered[rank];

        /// <summary>The hiding kind of a ray mask: an up hit is Under; two horizontal hits 90 or 270 degrees apart a Corner; any other hit Covered; none Open.</summary>
        public static Type05HideKind Classify(int rays)
        {
            if ((rays & 0x100) != 0)
            {
                return Type05HideKind.Under;
            }

            for (int i = 0; i < 8; i++)
            {
                if ((rays & (1 << i)) != 0 && (rays & (1 << ((i + 2) & 7))) != 0)
                {
                    return Type05HideKind.Corner;
                }
            }

            return (rays & 0xFF) != 0 ? Type05HideKind.Covered : Type05HideKind.Open;
        }

        /// <summary>The hiding kind at a point: the world's rays with the search's lengths, classified.</summary>
        public static Type05HideKind ClassifyAt(IType05SearchWorld world, Type05Point point) =>
            Classify(world.HideRays(
                point,
                Type05SearchTuning.HideUpStart,
                Type05SearchTuning.HideUpLength,
                Type05SearchTuning.HideSideHeight,
                Type05SearchTuning.HideSideLength));

        /// <summary>A solid prop counts as cover: its longest horizontal span is over 0.635 m and under 6.096 m and its height over 0.7112 m.</summary>
        public static bool IsCoverProp(in Type05Cover cover)
        {
            float span = 2f * MathF.Max(cover.HalfX, cover.HalfZ);
            return span > Type05SearchTuning.PropSpanMin && span < Type05SearchTuning.PropSpanMax
                && 2f * cover.HalfY > Type05SearchTuning.PropHeightMin;
        }

        /// <summary>The seconds a walk of metres may take: metres / max(0.508, walk speed) + 4, between 5 and 16.</summary>
        public static float ApproachSeconds(float metres, float walkSpeed) =>
            Math.Clamp(
                metres / MathF.Max(Type05SearchTuning.ApproachFloorSpeed, walkSpeed) + Type05SearchTuning.ApproachPadSeconds,
                Type05SearchTuning.ApproachMinSeconds,
                Type05SearchTuning.ApproachMaxSeconds);

        /// <summary>
        /// The half width of the admission fit's box: HullHalfWidth, never wider than the NavMesh's bake radius
        /// (bakeRadius when known and a positive finite number, else FallbackBakeRadius).
        /// </summary>
        public static float FitHalfWidth(float bakeRadius, bool known) =>
            MathF.Min(
                Type05SearchTuning.HullHalfWidth,
                known && float.IsFinite(bakeRadius) && bakeRadius > 0f ? bakeRadius : Type05SearchTuning.FallbackBakeRadius);

        /// <summary>A lead with a focus always asks for the lidar; a plain lead asks when its roll is under 0.5.</summary>
        public static bool LidarRequested(bool focus, double roll) => focus || roll < Type05SearchTuning.LidarRoll;

        /// <summary>The lidar runs when asked for, with the scan and the search lidar on and no scan already running.</summary>
        public static bool LidarRuns(bool requested, bool scan, bool searchLidar, bool scanActive) =>
            requested && scan && searchLidar && !scanActive;

        /// <summary>
        /// A sample is seen when its aim point (the sample 1.016 m up) is under visionRange from the eye, in the view
        /// (the flat direction dots the flat facing over 0.34; straight above or below counts as in view) and nothing
        /// solid lies on the line.
        /// </summary>
        public static bool SampleSeen(IType05SearchWorld world, Type05Point eye, float forwardX, float forwardZ, Type05Point sample, float visionRange)
        {
            Type05Point aim = new Type05Point(sample.X, sample.Y + Type05SearchTuning.SampleAim, sample.Z);
            if (!(Type05Point.Distance(eye, aim) < visionRange))
            {
                return false;
            }

            float dx = aim.X - eye.X;
            float dz = aim.Z - eye.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            float facing = MathF.Sqrt(forwardX * forwardX + forwardZ * forwardZ);
            if (length > 1e-4f && facing > 0f && (dx * forwardX + dz * forwardZ) / (length * facing) <= Type05SearchTuning.SampleViewDot)
            {
                return false;
            }

            return world.Clear(eye, aim);
        }

        /// <summary>A new search begins: the queue, the watch and its pause, and the memory's visited areas go.</summary>
        public void Begin()
        {
            ResetPlan();
            _watching = false;
            _watchTurned = false;
            _nextWatchAt = double.NegativeInfinity;
            _memory.ClearVisited();
        }

        /// <summary>Everything the plan holds goes.</summary>
        public void Clear()
        {
            ResetPlan();
            _watching = false;
            _watchTurned = false;
            _nextWatchAt = double.NegativeInfinity;
        }

        /// <summary>A clue or sighting ends the watch.</summary>
        public void CancelWatch()
        {
            _watching = false;
        }

        /// <summary>
        /// Plans the search from input.Origin: gathers the leads, ranks them and admits the first twelve; returns how
        /// many are queued. The old queue, the timeout exclusions and the statistics are replaced.
        /// </summary>
        public int Plan(in Type05SearchInput input)
        {
            ResetPlan();
            SetObservationDirection(in input);
            int start = AreaOf(input.Origin);
            bool tracked = input.InvestigationMemory;

            if (input.PersonalityLearning)
            {
                int flanks = _personality.Flanks(_world, input.Origin, input.Robot, input.Now, _flanks);
                for (int i = 0; i < flanks; i++)
                {
                    Add(in _flanks[i]);
                }
            }

            _branchCount = 0;
            if (tracked && start >= 0)
            {
                CollectBranches(in input, start);
            }

            if (tracked && input.PredictiveSearch && TryIntercept(in input, out Type05Lead intercept))
            {
                Add(in intercept);
            }

            for (int i = 0; i < _branchCount && i < Type05SearchTuning.BranchLeads; i++)
            {
                Add(Type05LeadKind.Branch, _branches[_branchOrder[i]].Point);
            }

            if (input.PredictiveSearch && TryPrediction(in input, out Type05Point predicted))
            {
                Add(Type05LeadKind.Prediction, predicted);
            }

            if (input.HidingMemory)
            {
                int hiding = _memory.RememberedHiding(input.Origin, input.Now, Type05SearchTuning.HidingAreaLeads, _hidingPoints);
                for (int i = 0; i < hiding; i++)
                {
                    Add(Type05LeadKind.HidingArea, _hidingPoints[i]);
                }

                AddCovers(in input);
            }

            if (start >= 0)
            {
                AddSpots(in input, start);
                AddAdjacent(in input, start);
            }

            Rank(in input);
            AdmitRanked(in input);
            return _queueCount;
        }

        /// <summary>
        /// Takes the next admitted lead whose point is not excluded by a timed-out approach (20 s, per search).
        /// False when the queue is empty.
        /// </summary>
        public bool NextLead(double now, out Type05Lead lead)
        {
            while (_queueCount > 0)
            {
                Type05Lead head = _queue[_queueHead++];
                _queueCount--;
                if (!TimedOut(head.Point, now))
                {
                    lead = head;
                    return true;
                }
            }

            lead = default;
            return false;
        }

        /// <summary>
        /// Whether a step may walk the robot to point: Near within StepMinMetres, NoRoute without a complete route, else
        /// None with the route's length in metres. Every lead needs this before it moves the robot, a cheaply admitted
        /// one too.
        /// </summary>
        public Type05LeadReject Walkable(Type05Point robot, Type05Point point, out float metres)
        {
            metres = 0f;
            if (!(Type05Point.Distance(robot, point) > Type05SearchTuning.StepMinMetres))
            {
                return Type05LeadReject.Near;
            }

            return _world.PathLength(robot, point, out metres) ? Type05LeadReject.None : Type05LeadReject.NoRoute;
        }

        /// <summary>
        /// An approach to point ended without arriving (never an interrupted one): with investigation memory on its
        /// area fails for 8 s, and a ranked lead whose walk ran out of time is excluded for 20 s.
        /// </summary>
        public void ApproachFailed(Type05Point point, bool investigationMemory, bool timedOut, double now)
        {
            if (investigationMemory)
            {
                _memory.Failed(_world, point, now);
            }

            if (timedOut)
            {
                MarkTimeout(point, now);
            }
        }

        /// <summary>An approach to a point timed out: the point is excluded for 20 s.</summary>
        public void MarkTimeout(Type05Point point, double now)
        {
            Key(point, out int x, out int y, out int z);
            int index = -1;
            for (int i = 0; i < _timeoutCount; i++)
            {
                if (_timeoutX[i] == x && _timeoutY[i] == y && _timeoutZ[i] == z)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                if (_timeoutCount < _timeoutX.Length)
                {
                    index = _timeoutCount++;
                }
                else
                {
                    index = 0;
                    for (int i = 1; i < _timeoutCount; i++)
                    {
                        if (_timeoutUntil[i] < _timeoutUntil[index])
                        {
                            index = i;
                        }
                    }
                }
            }

            _timeoutX[index] = x;
            _timeoutY[index] = y;
            _timeoutZ[index] = z;
            _timeoutUntil[index] = now + Type05SearchTuning.TimeoutSeconds;
        }

        /// <summary>
        /// The adjacent fallback: marks the area nearest origin visited and picks a joined area, the best by age since
        /// visited, heading and height with search memory on (the earlier on a tie), a random one with it off. False
        /// with point = origin when there is no area or no joined one.
        /// </summary>
        public bool Fallback(in Type05SearchInput input, Type05Point origin, Random random, out Type05Point point)
        {
            point = origin;
            int area = AreaOf(origin);
            if (area < 0)
            {
                return false;
            }

            int count = Math.Min(_world.Neighbours(area, _neighbours), _neighbours.Length);
            if (count == 0)
            {
                return false;
            }

            if (!input.SearchMemory)
            {
                point = _world.AreaPoint(_neighbours[random.Next(count)]);
                return true;
            }

            _memory.Visit(area, input.Now);
            Direction(in input, double.PositiveInfinity, out float headingX, out float headingZ);
            Type05Point here = _world.AreaPoint(area);
            int best = -1;
            float bestScore = 0f;
            for (int i = 0; i < count; i++)
            {
                Type05Point candidate = _world.AreaPoint(_neighbours[i]);
                double age = Math.Min(Type05SearchTuning.FallbackAgeCap, input.Now - _memory.VisitedAt(_neighbours[i]));
                float score = Type05SearchTuning.FallbackAgeWeight * (float)age
                    + Type05SearchTuning.FallbackHeadingWeight * FlatDot(origin, candidate, headingX, headingZ)
                    - Type05SearchTuning.FallbackHeightWeight * MathF.Abs(candidate.Y - here.Y);
                if (best < 0 || score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            point = _world.AreaPoint(_neighbours[best]);
            return true;
        }

        /// <summary>
        /// The watch step: with investigation memory and predictive search on, the robot may walk to one of the first
        /// four branches with two or more exits and stand looking at the origin. A new watch needs the pause over and
        /// more than 3 s of search left, and a branch that snaps with a complete route; it ends 9 s after it began or,
        /// from arrival, 5 s after the arrival, never past the search's end, and the next waits 15 s (0.75 s when none
        /// was found).
        /// </summary>
        public Type05WatchStep WatchStep(in Type05SearchInput input)
        {
            if (!input.InvestigationMemory || !input.PredictiveSearch)
            {
                return Type05WatchStep.None;
            }

            double now = input.Now;
            if (_watching && now >= _watchUntil)
            {
                _watching = false;
                _nextWatchAt = now + Type05SearchTuning.WatchPauseSeconds;
                return Type05WatchStep.None;
            }

            if (!_watching)
            {
                if (now < _nextWatchAt || !(now + Type05SearchTuning.WatchMinLeft < input.SearchUntil))
                {
                    return Type05WatchStep.None;
                }

                if (!TryStartWatch(in input))
                {
                    _nextWatchAt = now + Type05SearchTuning.WatchRetrySeconds;
                    return Type05WatchStep.None;
                }
            }

            if (Type05Point.PlanarDistance(input.Robot, _watchPoint) > Type05SearchTuning.WatchArrival)
            {
                return Type05WatchStep.Walk;
            }

            if (!_watchTurned)
            {
                _watchTurned = true;
                _watchUntil = Math.Min(input.SearchUntil, now + Type05SearchTuning.WatchStandSeconds);
                return Type05WatchStep.Turn;
            }

            return Type05WatchStep.Hold;
        }

        /// <summary>
        /// Takes in what an inspection at a lead saw: the lead point, its area's point and up to four joined areas'
        /// points are samples; each one seen from the eye (range, view, clear line) is recorded in the memory, the rest
        /// are blocked. Returns the seen count. Call it only for an inspection that completed.
        /// </summary>
        public int RecordInspection(in Type05SearchInput input, Type05Point leadPoint, float visionRange, out int blocked)
        {
            int origin = AreaOf(leadPoint);
            int count = 0;
            _samplePoints[count] = leadPoint;
            _sampleAreas[count++] = origin;
            if (origin >= 0)
            {
                _samplePoints[count] = _world.AreaPoint(origin);
                _sampleAreas[count++] = origin;
                int joined = Math.Min(_world.Neighbours(origin, _neighbours), _neighbours.Length);
                for (int i = 0; i < joined && i < Type05SearchTuning.SampleCorners; i++)
                {
                    _samplePoints[count] = _world.AreaPoint(_neighbours[i]);
                    _sampleAreas[count++] = _neighbours[i];
                }
            }

            int seen = 0;
            blocked = 0;
            for (int i = 0; i < count; i++)
            {
                if (SampleSeen(_world, input.Eye, input.ForwardX, input.ForwardZ, _samplePoints[i], visionRange))
                {
                    _memory.RecordSeen(origin, _sampleAreas[i], _samplePoints[i], input.Now);
                    seen++;
                }
                else
                {
                    blocked++;
                }
            }

            return seen;
        }

        private void ResetPlan()
        {
            _desiredCount = 0;
            _consideredCount = 0;
            _queueHead = 0;
            _queueCount = 0;
            _admitted = 0;
            _pathQueries = 0;
            _timeoutCount = 0;
            _branchCount = 0;
            for (int i = 0; i < _kindCounts.Length; i++)
            {
                _kindCounts[i] = 0;
            }
        }

        private int AreaOf(Type05Point point) =>
            _world.NearestArea(point, Type05SearchTuning.AreaRadius, Type05SearchTuning.AreaRise);

        private void Add(in Type05Lead lead)
        {
            if (_desiredCount == DesiredCapacity)
            {
                return;
            }

            _desired[_desiredCount] = lead;
            _desired[_desiredCount].Order = _desiredCount;
            _desiredCount++;
            _kindCounts[(int)lead.Kind]++;
        }

        private void Add(Type05LeadKind kind, Type05Point point)
        {
            Add(new Type05Lead { Kind = kind, Point = point });
        }

        private static float BaseScore(Type05LeadKind kind)
        {
            switch (kind)
            {
                case Type05LeadKind.Flank: return Type05SearchTuning.FlankBase;
                case Type05LeadKind.Intercept: return Type05SearchTuning.InterceptBase;
                case Type05LeadKind.Branch: return Type05SearchTuning.BranchBase;
                case Type05LeadKind.Prediction: return Type05SearchTuning.PredictionBase;
                case Type05LeadKind.HidingArea: return Type05SearchTuning.HidingAreaBase;
                case Type05LeadKind.PropCover: return Type05SearchTuning.PropCoverBase;
                case Type05LeadKind.HidingSpot: return Type05SearchTuning.HidingSpotBase;
                default: return Type05SearchTuning.AdjacentBase;
            }
        }

        // The flat dot of the direction from one point to another with a flat direction; 0 when the points share a spot.
        private static float FlatDot(Type05Point from, Type05Point to, float dirX, float dirZ)
        {
            float dx = to.X - from.X;
            float dz = to.Z - from.Z;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            return length > 0f ? (dx * dirX + dz * dirZ) / length : 0f;
        }

        // The observed velocity's direction for the direction bonus: a measured observation under 20 s old moving over 0.508 m/s.
        private void SetObservationDirection(in Type05SearchInput input)
        {
            _velocityDirection = false;
            if (_memory.HasObservationVelocity && input.Now - _memory.ObservationTime < Type05SearchTuning.DirectionSeconds)
            {
                float speed = _memory.ObservationSpeed;
                if (speed > Type05SearchTuning.PredictionSpeed)
                {
                    _velocityDirection = true;
                    _velocityX = _memory.ObservationVelocityX / speed;
                    _velocityZ = _memory.ObservationVelocityZ / speed;
                }
            }
        }

        // The direction leads are measured against: the observation's measured velocity when under maxAge old and moving, else the robot's facing.
        private void Direction(in Type05SearchInput input, double maxAge, out float dirX, out float dirZ)
        {
            if (_memory.HasObservationVelocity && input.Now - _memory.ObservationTime < maxAge)
            {
                float speed = _memory.ObservationSpeed;
                if (speed > 0f)
                {
                    dirX = _memory.ObservationVelocityX / speed;
                    dirZ = _memory.ObservationVelocityZ / speed;
                    return;
                }
            }

            float length = MathF.Sqrt(input.ForwardX * input.ForwardX + input.ForwardZ * input.ForwardZ);
            dirX = length > 0f ? input.ForwardX / length : 0f;
            dirZ = length > 0f ? input.ForwardZ / length : 0f;
        }

        // Breadth-first over the joined areas from start: queue and depth limits, within radius of origin, each step under the rise limit. Returns the count; index 0 is start.
        private int Walk(int start, Type05Point origin, int maxDepth, float radius)
        {
            int count = 0;
            _walkArea[count] = start;
            _walkRoute[count] = 0f;
            _walkDepth[count] = 0;
            count++;
            for (int head = 0; head < count; head++)
            {
                if (_walkDepth[head] >= maxDepth)
                {
                    continue;
                }

                Type05Point here = _world.AreaPoint(_walkArea[head]);
                int joined = Math.Min(_world.Neighbours(_walkArea[head], _neighbours), _neighbours.Length);
                for (int i = 0; i < joined && count < Type05SearchTuning.WalkLimit; i++)
                {
                    int next = _neighbours[i];
                    bool seen = false;
                    for (int j = 0; j < count; j++)
                    {
                        if (_walkArea[j] == next)
                        {
                            seen = true;
                            break;
                        }
                    }

                    if (seen)
                    {
                        continue;
                    }

                    Type05Point there = _world.AreaPoint(next);
                    if (Type05Point.Distance(origin, there) >= radius || MathF.Abs(there.Y - here.Y) >= Type05SearchTuning.AreaRise)
                    {
                        continue;
                    }

                    _walkArea[count] = next;
                    _walkRoute[count] = _walkRoute[head] + Type05Point.Distance(here, there);
                    _walkDepth[count] = _walkDepth[head] + 1;
                    count++;
                }
            }

            return count;
        }

        // The branches around the origin's area, sorted by score (the earlier gathered first on a tie).
        private void CollectBranches(in Type05SearchInput input, int start)
        {
            int walked = Walk(start, input.Origin, Type05SearchTuning.BranchDepth, Type05SearchTuning.BranchRadius);
            Direction(in input, Type05SearchTuning.DirectionSeconds, out float dirX, out float dirZ);
            _branchCount = 0;
            for (int i = 1; i < walked; i++)
            {
                Type05Point point = _world.AreaPoint(_walkArea[i]);
                float dx = point.X - input.Origin.X;
                float dz = point.Z - input.Origin.Z;
                float length = MathF.Sqrt(dx * dx + dz * dz);
                float along = dx * dirX + dz * dirZ;
                float ahead = length > 0f ? MathF.Max(0f, along / length) : 0f;
                float evidence = _memory.Evidence(_walkArea[i], input.Now);
                float penalty = _memory.Penalty(_walkArea[i], point, input.Now);
                _branches[_branchCount] = new Branch
                {
                    Area = _walkArea[i],
                    Point = point,
                    Route = _walkRoute[i],
                    Ahead = ahead,
                    AheadMetres = along,
                    Score = Type05SearchTuning.BranchAheadWeight * ahead + Type05SearchTuning.BranchEvidenceWeight * evidence
                        - penalty - _walkRoute[i] / Type05SearchTuning.BranchRouteScale,
                };
                _branchCount++;
            }

            for (int i = 0; i < _branchCount; i++)
            {
                int j = i;
                while (j > 0 && _branches[_branchOrder[j - 1]].Score < _branches[i].Score)
                {
                    _branchOrder[j] = _branchOrder[j - 1];
                    j--;
                }

                _branchOrder[j] = i;
            }
        }

        // The best branch among the first six to cut the observed route off, if any saves enough; it needs a measured velocity.
        private bool TryIntercept(in Type05SearchInput input, out Type05Lead lead)
        {
            lead = default;
            if (!_memory.HasObservationVelocity || _branchCount == 0)
            {
                return false;
            }

            double age = input.Now - _memory.ObservationTime;
            float observedSpeed = _memory.ObservationSpeed;
            if (age < 0.0 || age > Type05SearchTuning.FreshSeconds || observedSpeed < Type05SearchTuning.InterceptSpeed
                || !_world.PathLength(input.Robot, _memory.ObservationPoint, out float approach))
            {
                return false;
            }

            float robotSpeed = MathF.Max(Type05SearchTuning.RobotSpeedFloor, input.HuntSpeed);
            float targetSpeed = MathF.Max(Type05SearchTuning.ObservedSpeedFloor, observedSpeed);
            int best = -1;
            float bestValue = 0f;
            for (int i = 0; i < _branchCount && i < Type05SearchTuning.InterceptBranches; i++)
            {
                Branch branch = _branches[_branchOrder[i]];
                if (branch.AheadMetres <= Type05SearchTuning.InterceptAhead
                    || _memory.Penalty(branch.Area, branch.Point, input.Now) >= Type05SearchTuning.InterceptPenaltyMax
                    || !_world.PathLength(input.Robot, branch.Point, out float length)
                    || !(length + Type05SearchTuning.InterceptSaving < approach + branch.Route)
                    || !(length / robotSpeed < branch.Route / targetSpeed + Type05SearchTuning.InterceptEtaSlack))
                {
                    continue;
                }

                float value = approach + branch.Route - length + branch.Score * Type05SearchTuning.InterceptBranchWeight;
                if (best < 0 || value > bestValue)
                {
                    best = i;
                    bestValue = value;
                }
            }

            if (best < 0)
            {
                return false;
            }

            lead = new Type05Lead { Kind = Type05LeadKind.Intercept, Point = _branches[_branchOrder[best]].Point };
            return true;
        }

        // The observed position plus 0.8 s of its measured velocity, at most 3.556 m away.
        private bool TryPrediction(in Type05SearchInput input, out Type05Point point)
        {
            point = default;
            if (!_memory.HasObservationVelocity)
            {
                return false;
            }

            double age = input.Now - _memory.ObservationTime;
            float speed = _memory.ObservationSpeed;
            if (age < 0.0 || age > Type05SearchTuning.FreshSeconds || speed < Type05SearchTuning.PredictionSpeed)
            {
                return false;
            }

            float dx = _memory.ObservationVelocityX * Type05SearchTuning.PredictionSeconds;
            float dz = _memory.ObservationVelocityZ * Type05SearchTuning.PredictionSeconds;
            float length = MathF.Sqrt(dx * dx + dz * dz);
            if (length > Type05SearchTuning.PredictionReach)
            {
                dx *= Type05SearchTuning.PredictionReach / length;
                dz *= Type05SearchTuning.PredictionReach / length;
            }

            Type05Point seen = _memory.ObservationPoint;
            point = new Type05Point(seen.X + dx, seen.Y, seen.Z + dz);
            return true;
        }

        // Corners of the nearest solid props, at most eight in all, each focused on its prop.
        private void AddCovers(in Type05SearchInput input)
        {
            int count = Math.Min(_world.Covers(input.Origin, Type05SearchTuning.CoverRadius, _covers), _covers.Length);
            int emitted = 0;
            float pad = Type05SearchTuning.HullHalfWidth + Type05SearchTuning.PropPad;
            for (int i = 0; i < count && emitted < Type05SearchTuning.CoverLeads; i++)
            {
                Type05Cover cover = _covers[i];
                if (!IsCoverProp(in cover))
                {
                    continue;
                }

                bool low = 2f * cover.HalfY < Type05SearchTuning.PropLowHeight
                    && 2f * MathF.Min(cover.HalfX, cover.HalfZ) >= Type05SearchTuning.PropLowSpan;
                Type05Point focus = new Type05Point(
                    cover.Centre.X,
                    input.Origin.Y + (low ? Type05SearchTuning.PropLowFocusHeight : Type05SearchTuning.PropFocusHeight),
                    cover.Centre.Z);
                for (int sx = -1; sx <= 1 && emitted < Type05SearchTuning.CoverLeads; sx += 2)
                {
                    for (int sz = -1; sz <= 1 && emitted < Type05SearchTuning.CoverLeads; sz += 2)
                    {
                        Add(new Type05Lead
                        {
                            Kind = Type05LeadKind.PropCover,
                            Point = new Type05Point(
                                cover.Centre.X + sx * (cover.HalfX + pad),
                                input.Origin.Y,
                                cover.Centre.Z + sz * (cover.HalfZ + pad)),
                            HasFocus = true,
                            Focus = focus,
                        });
                        emitted++;
                    }
                }
            }
        }

        // Areas within 12.7 m of the origin that classify as hiding places, at most six, approached from the origin's side.
        private void AddSpots(in Type05SearchInput input, int start)
        {
            int walked = Walk(start, input.Origin, Type05SearchTuning.WalkLimit, Type05SearchTuning.SpotRadius);
            int emitted = 0;
            for (int i = 0; i < walked && emitted < Type05SearchTuning.SpotLeads; i++)
            {
                Type05Point spot = _world.AreaPoint(_walkArea[i]);
                Type05HideKind kind = ClassifyAt(_world, spot);
                if (kind == Type05HideKind.Open)
                {
                    continue;
                }

                Type05Point approach = spot;
                float gap = Type05Point.PlanarDistance(spot, input.Origin);
                if (gap > Type05SearchTuning.SpotShift)
                {
                    float scale = Type05SearchTuning.SpotShift / gap;
                    approach = new Type05Point(
                        spot.X + (input.Origin.X - spot.X) * scale,
                        spot.Y,
                        spot.Z + (input.Origin.Z - spot.Z) * scale);
                }

                Add(new Type05Lead
                {
                    Kind = Type05LeadKind.HidingSpot,
                    Point = approach,
                    HasFocus = true,
                    Focus = new Type05Point(spot.X, spot.Y + Type05SearchTuning.SpotFocus, spot.Z),
                    HasHide = true,
                    Hide = kind,
                });
                emitted++;
            }
        }

        // The first three areas joined to the origin's, the most toward the observed velocity (else the facing) first.
        private void AddAdjacent(in Type05SearchInput input, int start)
        {
            int joined = Math.Min(_world.Neighbours(start, _neighbours), _neighbours.Length);
            Direction(in input, double.PositiveInfinity, out float dirX, out float dirZ);
            for (int i = 0; i < joined; i++)
            {
                _adjacentPoints[i] = _world.AreaPoint(_neighbours[i]);
                _adjacentDots[i] = FlatDot(input.Origin, _adjacentPoints[i], dirX, dirZ);
                _adjacentTaken[i] = false;
            }

            for (int taken = 0; taken < Type05SearchTuning.AdjacentLeads && taken < joined; taken++)
            {
                int best = -1;
                for (int i = 0; i < joined; i++)
                {
                    if (!_adjacentTaken[i] && (best < 0 || _adjacentDots[i] > _adjacentDots[best]))
                    {
                        best = i;
                    }
                }

                _adjacentTaken[best] = true;
                Add(Type05LeadKind.Adjacent, _adjacentPoints[best]);
            }
        }

        private float ScoreOf(in Type05Lead lead, in Type05SearchInput input)
        {
            float score = BaseScore(lead.Kind) - Type05Point.Distance(input.Robot, lead.Point) / Type05SearchTuning.ScoreDistanceScale;
            if (input.InvestigationMemory)
            {
                int area = AreaOf(lead.Point);
                if (area >= 0)
                {
                    score += Type05SearchTuning.ScoreEvidenceWeight * _memory.Evidence(area, input.Now)
                        - Type05SearchTuning.ScorePenaltyWeight * _memory.Penalty(area, lead.Point, input.Now);
                }
            }

            if (_velocityDirection)
            {
                score += Type05SearchTuning.ScoreDirectionWeight
                    * MathF.Max(0f, FlatDot(input.Origin, lead.Point, _velocityX, _velocityZ));
            }

            if (lead.HasFocus)
            {
                Type05HideKind kind = lead.HasHide ? lead.Hide : ClassifyAt(_world, lead.Point);
                score += Type05SearchTuning.ScoreHidingWeight * _memory.Preference(input.TargetClientId, kind, input.Now);
            }

            return score;
        }

        // Descending score; an equal score keeps the gathering order.
        private void Rank(in Type05SearchInput input)
        {
            for (int i = 0; i < _desiredCount; i++)
            {
                _desired[i].Score = ScoreOf(in _desired[i], in input);
            }

            for (int i = 0; i < _desiredCount; i++)
            {
                int j = i;
                while (j > 0 && _desired[_order[j - 1]].Score < _desired[i].Score)
                {
                    _order[j] = _order[j - 1];
                    j--;
                }

                _order[j] = i;
            }
        }

        // Only the first twelve ranked are considered; a rejected one is not replaced from rank 13.
        private void AdmitRanked(in Type05SearchInput input)
        {
            _consideredCount = Math.Min(Type05SearchTuning.RankLimit, _desiredCount);
            for (int rank = 0; rank < _consideredCount; rank++)
            {
                Type05Lead lead = _desired[_order[rank]];
                lead.Rank = rank;
                lead.RouteChecked = false;
                lead.RouteLength = 0f;
                lead.Reject = _world.Admit(lead.Point, Type05SearchTuning.AdmitRadius, Type05SearchTuning.AdmitShift, Type05SearchTuning.AdmitRise, out Type05Point snapped);
                if (lead.Reject == Type05LeadReject.None && _pathQueries < Type05SearchTuning.PathQueries)
                {
                    _pathQueries++;
                    if (_world.PathLength(input.Robot, snapped, out float length))
                    {
                        lead.RouteChecked = true;
                        lead.RouteLength = length;
                    }
                    else
                    {
                        lead.Reject = Type05LeadReject.NoRoute;
                    }
                }

                if (lead.Reject == Type05LeadReject.None)
                {
                    lead.Reject = Refuse(in input, snapped);
                }

                if (lead.Reject == Type05LeadReject.None)
                {
                    lead.Point = snapped;
                    lead.Admitted = true;
                    _queue[_queueCount++] = lead;
                    _admitted++;
                }
                else
                {
                    lead.Admitted = false;
                }

                _considered[rank] = lead;
            }
        }

        // Duplicate, origin and penalty checks of a snapped point.
        private Type05LeadReject Refuse(in Type05SearchInput input, Type05Point snapped)
        {
            for (int i = 0; i < _queueCount; i++)
            {
                if (Type05Point.Distance(snapped, _queue[i].Point) < Type05SearchTuning.DuplicateMetres)
                {
                    return Type05LeadReject.Duplicate;
                }
            }

            if (!(Type05Point.Distance(snapped, input.Origin) > Type05SearchTuning.OriginMetres))
            {
                return Type05LeadReject.Origin;
            }

            if (input.InvestigationMemory)
            {
                int area = AreaOf(snapped);
                if (area >= 0 && _memory.Penalty(area, snapped, input.Now) >= Type05SearchTuning.AdmitPenaltyMax)
                {
                    return Type05LeadReject.Penalty;
                }
            }

            return Type05LeadReject.None;
        }

        private bool TryStartWatch(in Type05SearchInput input)
        {
            int start = AreaOf(input.Origin);
            if (start < 0)
            {
                return false;
            }

            CollectBranches(in input, start);
            for (int i = 0; i < _branchCount && i < Type05SearchTuning.WatchBranches; i++)
            {
                Branch branch = _branches[_branchOrder[i]];
                int exits = Math.Min(_world.Neighbours(branch.Area, _neighbours), _neighbours.Length);
                if (exits < Type05SearchTuning.WatchExits
                    || _world.Admit(branch.Point, Type05SearchTuning.AdmitRadius, Type05SearchTuning.AdmitShift, Type05SearchTuning.AdmitRise, out Type05Point snapped) != Type05LeadReject.None
                    || !_world.PathLength(input.Robot, snapped, out float _))
                {
                    continue;
                }

                _watching = true;
                _watchTurned = false;
                _watchPoint = snapped;
                _watchLook = new Type05Point(input.Origin.X, input.Origin.Y + Type05SearchTuning.WatchLookHeight, input.Origin.Z);
                _watchUntil = Math.Min(input.SearchUntil, input.Now + Type05SearchTuning.WatchApproachSeconds);
                return true;
            }

            return false;
        }

        private static void Key(Type05Point point, out int x, out int y, out int z)
        {
            x = (int)MathF.Floor(point.X / Type05SearchTuning.KeyCell);
            y = (int)MathF.Floor(point.Y / Type05SearchTuning.KeyCell);
            z = (int)MathF.Floor(point.Z / Type05SearchTuning.KeyCell);
        }

        private bool TimedOut(Type05Point point, double now)
        {
            Key(point, out int x, out int y, out int z);
            for (int i = 0; i < _timeoutCount; i++)
            {
                if (_timeoutX[i] == x && _timeoutY[i] == y && _timeoutZ[i] == z && now < _timeoutUntil[i])
                {
                    return true;
                }
            }

            return false;
        }
    }
}
