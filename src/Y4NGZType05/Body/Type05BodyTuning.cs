namespace Y4NGZType05
{
    /// <summary>
    /// The body's authored numbers. Distances and speeds are the addon's values in its units (u, 1 u = 0.0254 m),
    /// converted through Metres where they are used; angles are degrees, times seconds.
    /// </summary>
    internal static class Type05BodyTuning
    {
        /// <summary>One addon unit in metres.</summary>
        public const float MetresPerUnit = 0.0254f;

        /// <summary>The default WalkSpeed key, 2.5 m/s, in u/s.</summary>
        public const float WalkSpeedUnits = 250f / 2.54f;

        /// <summary>The agent's angular speed while walking.</summary>
        public const float PathTurnRate = 220f;

        /// <summary>The smooth turn rate while standing.</summary>
        public const float StandingTurnRate = 180f;

        /// <summary>The near corner sample's distance along the path.</summary>
        public const float CornerNearUnits = 35f;

        /// <summary>The far corner sample lies speed x CornerFarSeconds along the path, clamped to these.</summary>
        public const float CornerFarMinUnits = 90f;
        public const float CornerFarMaxUnits = 180f;
        public const float CornerFarSeconds = 0.65f;

        /// <summary>A path leg shorter than this gives no corner.</summary>
        public const float CornerMinLegUnits = 8f;

        /// <summary>Corner factor = clamp(1 - angle / CornerAngleDivisor, CornerFloor, 1).</summary>
        public const float CornerAngleDivisor = 160f;
        public const float CornerFloor = 0.5f;

        /// <summary>How often the corner factor is resampled.</summary>
        public const float CornerInterval = 0.15f;

        /// <summary>Heading factor = clamp(1 - heading error / HeadingDivisor, HeadingFloor, 1).</summary>
        public const float HeadingDivisor = 120f;
        public const float HeadingFloor = 0.15f;

        /// <summary>The addon's path-following acceleration in u/s^2; braking comes from the arrival cap.</summary>
        public const float AccelerationUnits = 700f;

        /// <summary>Inside this remaining path length the speed is capped at max(ArrivalMinSpeedUnits, remaining x ArrivalSlowRate).</summary>
        public const float ArrivalSlowUnits = 40f;
        public const float ArrivalMinSpeedUnits = 15f;
        public const float ArrivalSlowRate = 5f;

        /// <summary>A stop is reached within this remaining path length.</summary>
        public const float ArrivalRadiusUnits = 24f;

        /// <summary>The stops per loop, drawn uniformly from these inclusive bounds.</summary>
        public const int StopCountMin = 1;
        public const int StopCountMax = 4;

        /// <summary>The least distance between a stop and the robot or another stop of the loop.</summary>
        public const float StopSpacingUnits = 250f;

        /// <summary>The candidate radius around the robot, also the longest path to a stop.</summary>
        public const float StopSearchUnits = 1200f;

        /// <summary>Candidates tested per pick.</summary>
        public const int StopSamples = 12;

        /// <summary>Stop positions remembered for the score.</summary>
        public const int TrailLength = 6;

        /// <summary>A candidate whose flat direction from the robot has a dot with its forward below this scores half.</summary>
        public const float BackwardDot = -0.2f;

        /// <summary>A timed-out stop and points within SkipRadiusUnits of it are refused for SkipSeconds.</summary>
        public const float SkipSeconds = 60f;
        public const float SkipRadiusUnits = 64f;

        /// <summary>How long the robot idles before a new loop when its first pick finds no stop.</summary>
        public const float NoStopRetrySeconds = 0.5f;

        /// <summary>Approach deadline = clamp(DeadlineDistanceFactor x d / max(DeadlineMinSpeedUnits, speed) + DeadlineExtraSeconds, DeadlineMinSeconds, DeadlineMaxSeconds).</summary>
        public const float DeadlineDistanceFactor = 2f;
        public const float DeadlineMinSpeedUnits = 20f;
        public const float DeadlineExtraSeconds = 6f;
        public const float DeadlineMinSeconds = 8f;
        public const float DeadlineMaxSeconds = 40f;

        /// <summary>A remaining turn from this angle plays turn clips.</summary>
        public const float TurnClipThreshold = 55f;

        /// <summary>One turn clip turns at most this.</summary>
        public const float TurnClipMaxStep = 90f;

        /// <summary>A remaining turn above GlanceAbove first turns the head for GlanceSeconds.</summary>
        public const float GlanceAbove = 15f;
        public const float GlanceSeconds = 0.35f;

        /// <summary>The standing smooth turn after the clips ends within SmoothTurnDone or after SmoothTurnMaxSeconds.</summary>
        public const float SmoothTurnDone = 2f;
        public const float SmoothTurnMaxSeconds = 1.2f;

        /// <summary>Turning slower than this, in degrees per second, gives no walk phase step.</summary>
        public const float TurnStepFloorRate = 25f;

        /// <summary>Turning this many degrees advances the walk phase one cycle.</summary>
        public const float TurnStepDegreesPerCycle = 90f;

        /// <summary>The turning step is capped at TurnStepCycleScale x dt / clip length.</summary>
        public const float TurnStepCycleScale = 1.25f;

        /// <summary>1 / 0.2 s: the addon looks for a door on its path every 0.2 s and opens it at once.</summary>
        public const float DoorSpeedMultiplier = 5f;

        /// <summary>The head looks at the path this far ahead.</summary>
        public const float LookAheadUnits = 120f;

        /// <summary>The look weight ramps over the full 0 to 1 range in this time.</summary>
        public const float LookWeightSeconds = 0.5f;

        /// <summary>The tracked look point eases over LookTrackSeconds and restarts when its target moves more than LookRetargetUnits.</summary>
        public const float LookTrackSeconds = 1f;
        public const float LookRetargetUnits = 2f;

        /// <summary>The largest head correction.</summary>
        public const float LookCorrectionCap = 40f;

        /// <summary>A target further round from the body's forward than this is not looked at.</summary>
        public const float LookMaxYaw = 80f;

        /// <summary>The host rewrites the written look target past LookWriteAngle, at most every LookWriteMinSeconds.</summary>
        public const float LookWriteAngle = 5f;
        public const float LookWriteMinSeconds = 0.25f;

        /// <summary>The written look target lies this many metres along the look direction.</summary>
        public const float LookWriteReach = 10f;

        /// <summary>The host rewrites the walk anchor when the phase is off by more than WalkAnchorTolerance cycles, at most every WalkAnchorMinSeconds.</summary>
        public const float WalkAnchorTolerance = 0.05f;
        public const float WalkAnchorMinSeconds = 0.25f;

        /// <summary>Addon units in metres.</summary>
        public static float Metres(float units) => units * MetresPerUnit;
    }
}
