namespace Y4NGZType05
{
    /// <summary>
    /// The catch's authored numbers and the defaults and bounds of its config keys. Config values are metres, metres per
    /// second and degrees per second. The planner's constants are the addon's values in its units (u, 1 u = 0.0254 m)
    /// converted to metres; times are seconds.
    /// </summary>
    internal static class Type05CatchTuning
    {
        public const int DefaultThrowDamage = 35;
        public const int MinThrowDamage = 0;
        public const int MaxThrowDamage = 100;

        public const int DefaultSlapDamage = 20;
        public const int MinSlapDamage = 0;
        public const int MaxSlapDamage = 100;

        /// <summary>ThrowDistance: how far a throw sends the player, in metres.</summary>
        public const float DefaultThrowDistance = 2.5f;
        public const float MinThrowDistance = 0.25f;
        public const float MaxThrowDistance = 10f;

        /// <summary>ThrowSpeed: the horizontal speed cap of a throw, in metres per second.</summary>
        public const float DefaultThrowSpeed = 8.128f;
        public const float MinThrowSpeed = 2.54f;
        public const float MaxThrowSpeed = 45.72f;

        /// <summary>ThrowLift: the upward speed of a throw, in metres per second.</summary>
        public const float DefaultThrowLift = 4.064f;
        public const float MinThrowLift = 1.27f;
        public const float MaxThrowLift = 12.7f;

        /// <summary>ThrowTurnSpeed: how fast the robot turns toward its throw heading while it holds, in degrees per second.</summary>
        public const float DefaultThrowTurnSpeed = 210f;
        public const float MinThrowTurnSpeed = 60f;
        public const float MaxThrowTurnSpeed = 360f;

        public const bool DefaultContextualAttacks = true;

        public const bool DefaultFatalAttacks = true;
        public const bool DefaultKillOnFirstGrab = false;

        /// <summary>ExecutionHealthPercent: a caught player at or under this health, of vanilla's 100, is executed.</summary>
        public const int DefaultExecutionHealthPercent = 50;
        public const int MinExecutionHealthPercent = 0;
        public const int MaxExecutionHealthPercent = 100;

        public const bool DefaultExecutionAfterThrow = true;
        public const bool DefaultLowGrab = true;

        /// <summary>LowGrabWatchSeconds: how long the low grab watches a covered player it cannot reach, in seconds.</summary>
        public const float DefaultLowGrabWatchSeconds = 10f;
        public const float MinLowGrabWatchSeconds = 2f;
        public const float MaxLowGrabWatchSeconds = 60f;

        /// <summary>A player who lives through an execution is spared this long, in seconds.</summary>
        public const double SpareSeconds = 30.0;

        /// <summary>The BloodFX head crush the execution's kill asks for: its source key and gib kind (2, Partial).</summary>
        public const string HeadCrushKey = "Creature.HeadCrush";
        public const int HeadCrushKind = 2;

        /// <summary>
        /// The execution's punch at contact: the fist's unit direction in the robot root's space (x right, y up, z forward),
        /// forward and about 7 degrees down.
        /// </summary>
        public static readonly (float X, float Y, float Z) KillPunchDirection = (0.0812f, -0.1207f, 0.9894f);

        /// <summary>The fist's speed at contact, in metres per second, given to the executed body: the knob for how far it flies.</summary>
        public const float KillPunchSpeed = 13.2f;

        /// <summary>An attacking robot's root further than this from where its catch was admitted, seen from above, in metres, goes back there.</summary>
        public const float PinToleranceMetres = 0.02f;

        /// <summary>A slap hurts this long after its clip starts.</summary>
        public const float SlapDamageSeconds = 0.13f;

        /// <summary>A slap's victim further than this from the robot at the slap's damage, in metres, takes none: twice the 1.15 m catch reach.</summary>
        public const float SlapReachMetres = 2.3f;

        /// <summary>A thrown player may land once strictly more than this long after the launch.</summary>
        public const double MayLandAfterSeconds = 0.15;

        /// <summary>The host keeps a thrown player's record strictly more than this long after the landing report, so the robot does not catch them again at once.</summary>
        public const double LandedRecordSeconds = 2.85;

        /// <summary>A thrown player is let go, and the host ends their record, strictly more than this long after the launch, landed or not.</summary>
        public const double LaunchCapSeconds = 8.0;

        /// <summary>A thrown player let go at their landing walks hindered this long, in seconds (default config value).</summary>
        public const double LandedSlowSeconds = 6.5;

        public const float DefaultThrowSlowSeconds = 6.5f;
        public const float MinThrowSlowSeconds = 0f;
        public const float MaxThrowSlowSeconds = 15f;

        /// <summary>A slapped player walks hindered this long, in seconds (default config value).</summary>
        public const float DefaultSlapSlowSeconds = 2.5f;
        public const float MinSlapSlowSeconds = 0f;
        public const float MaxSlapSlowSeconds = 10f;

        /// <summary>A failed pickup refuses its victim while their feet and the robot's root each stay this close to where it failed, in metres.</summary>
        public const float PickupRetryMoveMetres = 0.5f;

        /// <summary>A behind-the-back victim's yaw difference is above this: the victim's back half-plane.</summary>
        public const float BehindDegrees = 90f;

        /// <summary>Gravity of a thrown player, in metres per second squared: 600 u/s^2.</summary>
        public const float Gravity = 15.24f;

        /// <summary>The planner tries this many headings round the base yaw, a few per update, and retries after RetrySeconds with no legal lane.</summary>
        public const int HeadingCount = 16;
        public const int HeadingsPerUpdate = 4;
        public const double RetrySeconds = 0.15;

        /// <summary>The held player sweeps the robot's turn in steps of at most this many degrees.</summary>
        public const float ArcStepDegrees = 12f;

        /// <summary>The long way round a heading is allowed up to this many degrees.</summary>
        public const float AlternateTurnLimitDegrees = 270f;

        /// <summary>One turn step counts at most this much time.</summary>
        public const float TurnStepCapSeconds = 0.1f;

        /// <summary>The overhead probe reaches this far (180 u); the lift keeps a margin of 4 u under it.</summary>
        public const float HeadroomMetres = 4.572f;
        public const float HeadroomMarginMetres = 0.1016f;

        /// <summary>The landing probe starts 32 u above the aimed point and reaches 512 u down.</summary>
        public const float LandingProbeRiseMetres = 0.8128f;
        public const float LandingProbeDepthMetres = 13.0048f;

        /// <summary>The flight is sampled this often.</summary>
        public const float SampleIntervalSeconds = 0.075f;

        /// <summary>After landing the player is checked this far ahead (180 u) for room to walk on.</summary>
        public const float EscapeProbeMetres = 4.572f;

        /// <summary>Ground whose normal points up by more than this is a floor.</summary>
        public const float FloorNormalY = 0.55f;

        /// <summary>A hit counts as the landing only after this long in flight.</summary>
        public const float LandingMinSeconds = 0.1f;

        /// <summary>
        /// The room left to fly is the distance to the first hit plus the escape walk less 8 u; a throw that travels more
        /// than 2 u beyond it overshoots.
        /// </summary>
        public const float AvailableMarginMetres = 0.2032f;
        public const float OvershootSlackMetres = 0.0508f;

        /// <summary>A flight that lands no more than this short of the travel it was planned for (8 u) is full.</summary>
        public const float FullFlightSlackMetres = 0.2032f;

        /// <summary>
        /// An origin the raises leave inside the level steps back toward the robot's axis at its own height, 4 u at a time,
        /// at most 24 u and never nearer the axis than the robot's agent radius.
        /// </summary>
        public const float InwardStepMetres = 0.1016f;
        public const float InwardLimitMetres = 0.6096f;

        /// <summary>The shortest airtime, the shortest and longest simulated flight, and the flight padding on top of the rise.</summary>
        public const float MinAirtimeSeconds = 0.2f;
        public const float MinSimSeconds = 0.35f;
        public const float MaxSimSeconds = 2f;
        public const float SimPaddingSeconds = 0.35f;

        /// <summary>
        /// The low grab, in metres and seconds (the addon's units in brackets). It goes for a hunted player under cover within
        /// LowGrabRangeMetres (320 u); it senses them seen, seen within the chase momentum plus LowGrabRecentSeconds, or nearer
        /// than LowGrabSenseMetres (260 u) with its low reach line clear, and stays committed LowGrabCommitSeconds after.
        /// </summary>
        public const float LowGrabRangeMetres = 8.128f;
        public const float LowGrabSenseMetres = 6.604f;
        public const double LowGrabRecentSeconds = 0.5;
        public const double LowGrabCommitSeconds = 3.0;

        /// <summary>
        /// The low reach: feet within LowReachMetres (66 u) seen from above and LowReachRiseMetres (24 u) of height. Its line
        /// runs from the robot's root raised LowLineFromMetres (30 u) to the feet raised LowLineToMetres (16 u).
        /// </summary>
        public const float LowReachMetres = 1.6764f;
        public const float LowReachRiseMetres = 0.6096f;
        public const float LowLineFromMetres = 0.762f;
        public const float LowLineToMetres = 0.4064f;

        /// <summary>
        /// The goal's candidates: LowGrabDirections directions round the feet at each approach radius (36, 43, 50 u), else at
        /// each post radius (72, 100, 140, 200 u), snapped to the NavMesh within LowSnapMetres (64 u) where the robot fits.
        /// One stands within LowReachRiseMetres of the feet's height and LowGoalMinMetres (24 u) or farther from them seen
        /// from above; an approach point also within LowApproachMaxMetres (50 u), with its low reach line clear, and not
        /// nearer than LowFailedNearMetres (24 u) to the failed approach point, which is remembered LowFailedSeconds.
        /// </summary>
        public const int LowGrabDirections = 16;
        public static readonly float[] LowApproachRadii = { 0.9144f, 1.0922f, 1.27f };
        public static readonly float[] LowPostRadii = { 1.8288f, 2.54f, 3.556f, 5.08f };
        public const float LowSnapMetres = 1.6256f;
        public const float LowGoalMinMetres = 0.6096f;
        public const float LowApproachMaxMetres = 1.27f;
        public const float LowFailedNearMetres = 0.6096f;
        public const double LowFailedSeconds = 8.0;

        /// <summary>A post scores its distance to the feet plus this share of its distance to the robot; an approach point scores its distance to the robot.</summary>
        public const float LowPostRobotShare = 0.5f;

        /// <summary>
        /// The goal is searched again at most every LowGoalRecomputeSeconds; until LowGoalHoldSeconds pass it is kept while
        /// the feet moved less than LowApproachMovedMetres (16 u), or LowPostMovedMetres (48 u) for a post.
        /// </summary>
        public const double LowGoalRecomputeSeconds = 0.4;
        public const double LowGoalHoldSeconds = 1.5;
        public const float LowApproachMovedMetres = 0.4064f;
        public const float LowPostMovedMetres = 1.2192f;

        /// <summary>
        /// The watch: a goal moved more than LowGoalShiftMetres (24 u) starts it again, and the robot is at its goal within
        /// LowArriveMetres (12 u). An approach fails after walking LowApproachWalkSeconds or waiting LowApproachWaitSeconds; a
        /// post gives up after LowGrabWatchSeconds, and the player is then left to the hunt for LowGiveUpSeconds.
        /// </summary>
        public const float LowGoalShiftMetres = 0.6096f;
        public const float LowArriveMetres = 0.3048f;
        public const double LowApproachWalkSeconds = 10.0;
        public const double LowApproachWaitSeconds = 1.5;
        public const double LowGiveUpSeconds = 20.0;
    }
}
