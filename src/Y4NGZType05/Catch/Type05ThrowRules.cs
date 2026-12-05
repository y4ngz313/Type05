using System;

namespace Y4NGZType05
{
    /// <summary>
    /// The throw lane's arithmetic: which headings the planner tries, how a turn is swept, how a flight is sized and
    /// which heading wins. Distances are metres, speeds metres per second, angles degrees, times seconds; the world
    /// queries (hull sweeps and probes) belong to the caller. The flight stops its horizontal motion at landing, so a
    /// throw travels its speed times its airtime.
    /// </summary>
    internal static class Type05ThrowRules
    {
        /// <summary>The yaw offset from the base yaw of heading i: 0, +22.5, -22.5, +45, -45, ... +157.5, -157.5, 180.</summary>
        public static float HeadingOffset(int i)
        {
            if ((uint)i >= Type05CatchTuning.HeadingCount)
            {
                throw new ArgumentOutOfRangeException(nameof(i), i, "The heading index runs 0 to 15.");
            }

            if (i == Type05CatchTuning.HeadingCount - 1)
            {
                return 180f;
            }

            float step = 22.5f * ((i + 1) / 2);
            return (i & 1) == 1 ? step : -step;
        }

        /// <summary>How many sweep steps cover a turn of delta degrees: steps of at most ArcStepDegrees; none for no turn.</summary>
        public static int ArcSteps(float delta) => (int)Math.Ceiling(Math.Abs(delta) / Type05CatchTuning.ArcStepDegrees);

        /// <summary>The turn the long way round delta, true when it is within AlternateTurnLimitDegrees.</summary>
        public static bool TryAlternate(float delta, out float alternate)
        {
            alternate = delta >= 0f ? delta - 360f : delta + 360f;
            return Math.Abs(alternate) <= Type05CatchTuning.AlternateTurnLimitDegrees;
        }

        /// <summary>The yaw one turn step reaches from current toward aim (both unwrapped), at degreesPerSecond with dt capped at TurnStepCapSeconds.</summary>
        public static float TurnToward(float current, float aim, float degreesPerSecond, float dt)
        {
            float step = degreesPerSecond * Math.Min(Type05CatchTuning.TurnStepCapSeconds, Math.Max(0f, dt));
            return current + Math.Max(-step, Math.Min(step, aim - current));
        }

        /// <summary>The upward speed with a ceiling headroom metres over the player: no more than reaches under the ceiling less its margin.</summary>
        public static float CapLift(float lift, float headroom) =>
            Math.Min(lift, (float)Math.Sqrt(2f * Type05CatchTuning.Gravity * Math.Max(0f, headroom - Type05CatchTuning.HeadroomMarginMetres)));

        /// <summary>The time in the air for an upward speed and a fall of fall metres below the launch height, at least MinAirtimeSeconds.</summary>
        public static float Airtime(float lift, float fall)
        {
            float g = Type05CatchTuning.Gravity;
            return Math.Max(Type05CatchTuning.MinAirtimeSeconds, (lift + (float)Math.Sqrt(lift * lift + 2f * g * fall)) / g);
        }

        /// <summary>The horizontal speed that covers range in airtime, no faster than cap.</summary>
        public static float LaunchSpeed(float range, float airtime, float cap) => Math.Min(cap, range / airtime);

        /// <summary>The horizontal distance a throw of speed covers in airtime.</summary>
        public static float Travel(float speed, float airtime) => speed * airtime;

        /// <summary>How long the flight is simulated: its rise and fall plus padding, within MinSimSeconds and MaxSimSeconds.</summary>
        public static float SimDuration(float lift) =>
            Math.Max(Type05CatchTuning.MinSimSeconds, Math.Min(Type05CatchTuning.MaxSimSeconds, 2f * lift / Type05CatchTuning.Gravity + Type05CatchTuning.SimPaddingSeconds));

        /// <summary>How many samples a flight of duration seconds takes, one per SampleIntervalSeconds, rounded up.</summary>
        public static int SampleCount(float duration) => (int)Math.Ceiling(duration / Type05CatchTuning.SampleIntervalSeconds);

        /// <summary>A flight is full when it lands no more than FullFlightSlackMetres short of the travel it was planned for.</summary>
        public static bool FullFlight(bool landing, float distance, float travel) =>
            landing && distance >= travel - Type05CatchTuning.FullFlightSlackMetres;

        /// <summary>
        /// A heading beats the best so far: a full flight beats one cut short; between full flights the smaller turn wins;
        /// between cut flights the longer clear distance wins, then the smaller turn. A tie keeps the best so far.
        /// </summary>
        public static bool Beats(bool full, float distance, float turn, bool bestFull, float bestDistance, float bestTurn)
        {
            if (full != bestFull)
            {
                return full;
            }

            if (!full && distance != bestDistance)
            {
                return distance > bestDistance;
            }

            return Math.Abs(turn) < Math.Abs(bestTurn);
        }

        /// <summary>The range a landing leaves to fly: the clear distance and the escape walk, less AvailableMarginMetres.</summary>
        public static float AvailableRange(float distance, float escape) =>
            Math.Max(0f, distance + escape - Type05CatchTuning.AvailableMarginMetres);

        /// <summary>A throw travelling further than the available range and OvershootSlackMetres overshoots its landing.</summary>
        public static bool Overshoots(float travel, float available) => travel > available + Type05CatchTuning.OvershootSlackMetres;

        /// <summary>
        /// How far an origin toAxis metres from the robot's axis may step back toward it: at most InwardLimitMetres, never
        /// nearer the axis than agentRadius.
        /// </summary>
        public static float InwardReach(float toAxis, float agentRadius) =>
            Math.Min(Type05CatchTuning.InwardLimitMetres, Math.Max(0f, toAxis - agentRadius));

        /// <summary>How many inward steps of InwardStepMetres cover reach, the last one ending at reach; none without reach.</summary>
        public static int InwardSteps(float reach) => (int)Math.Ceiling(reach / Type05CatchTuning.InwardStepMetres);

        /// <summary>How far inward step i (from 1) lies from the origin: i steps, never past reach.</summary>
        public static float InwardOffset(int i, float reach) => Math.Min(i * Type05CatchTuning.InwardStepMetres, reach);
    }

    /// <summary>
    /// The incremental search for a throw heading. Begin takes the yaw the robot holds at; each update TakeHeadings hands
    /// out up to HeadingsPerUpdate heading indices in order and the caller Considers each reachable one's lane; Settle,
    /// called after the update's last Consider, picks the heading Beats ranks first once all HeadingCount are out, or
    /// schedules a retry when none had a lane. TryRestart starts the search again from the then-current yaw when the
    /// retry is due.
    /// </summary>
    internal struct Type05ThrowPlan
    {
        private float _baseYaw;
        private int _next;
        private bool _hasBest;
        private int _bestHeading;
        private bool _bestFull;
        private float _bestDistance;
        private float _bestTurn;
        private bool _settled;
        private bool _waiting;
        private double _retryAt;

        /// <summary>A heading was chosen: AimYaw is the yaw to turn to.</summary>
        public bool HasAim { get; private set; }

        /// <summary>The chosen heading's index, or -1 before the aim.</summary>
        public int AimHeading => HasAim ? _bestHeading : -1;

        /// <summary>The chosen yaw, unwrapped: the base yaw plus the turn the robot takes.</summary>
        public float AimYaw => _baseYaw + _bestTurn;

        /// <summary>Every heading is out and none had a lane: the search waits for RetryAt.</summary>
        public bool Waiting => _waiting;

        /// <summary>When the waiting search restarts.</summary>
        public double RetryAt => _retryAt;

        /// <summary>The yaw the headings are offset from.</summary>
        public float BaseYaw => _baseYaw;

        public void Begin(float baseYaw)
        {
            this = default;
            _baseYaw = baseYaw;
            _bestHeading = -1;
        }

        /// <summary>The next up to HeadingsPerUpdate heading indices, first .. first + count - 1; 0 once every heading is out.</summary>
        public int TakeHeadings(out int first)
        {
            first = _next;
            int count = Math.Min(Type05CatchTuning.HeadingsPerUpdate, Type05CatchTuning.HeadingCount - _next);
            _next += count;
            return count;
        }

        /// <summary>
        /// Offers a heading's lane: whether one was planned, whether its flight is full, its clear distance and the turn in
        /// degrees the robot takes to face it. A heading that Beats the best so far takes its place, so a tie keeps the
        /// earlier heading.
        /// </summary>
        public void Consider(int heading, bool planned, bool full, float distance, float turn)
        {
            if (!planned || float.IsNaN(distance))
            {
                return;
            }

            if (!_hasBest || Type05ThrowRules.Beats(full, distance, turn, _bestFull, _bestDistance, _bestTurn))
            {
                _hasBest = true;
                _bestHeading = heading;
                _bestFull = full;
                _bestDistance = distance;
                _bestTurn = turn;
            }
        }

        /// <summary>Once every heading is out: with a best lane the aim is chosen; with none a retry is scheduled RetrySeconds after now.</summary>
        public void Settle(double now)
        {
            if (_settled || _next < Type05CatchTuning.HeadingCount)
            {
                return;
            }

            _settled = true;
            if (_hasBest)
            {
                HasAim = true;
                return;
            }

            _waiting = true;
            _retryAt = now + Type05CatchTuning.RetrySeconds;
        }

        /// <summary>When the waiting search is due (now at or past RetryAt) it begins again from currentYaw.</summary>
        public bool TryRestart(double now, float currentYaw)
        {
            if (!_waiting || now < _retryAt)
            {
                return false;
            }

            Begin(currentYaw);
            return true;
        }
    }
}
