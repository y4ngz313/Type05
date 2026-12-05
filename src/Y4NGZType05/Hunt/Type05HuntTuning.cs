namespace Y4NGZType05
{
    /// <summary>
    /// The hunt's and the search's authored numbers and the defaults and bounds of their config keys. Constants that are
    /// distances or speeds are the addon's values in its units (u, 1 u = 0.0254 m), converted through
    /// Type05BodyTuning.Metres where they are used; config defaults and bounds are metres. Times are seconds.
    /// </summary>
    internal static class Type05HuntTuning
    {
        /// <summary>HuntSpeed, metres per second before the chase's factor (hunt_speed).</summary>
        public const float DefaultHuntSpeed = 2.5f;
        public const float MinHuntSpeed = 0.254f;
        public const float MaxHuntSpeed = 12.7f;

        /// <summary>ChaseMomentumSeconds: how long after the last sight the real position still feeds the trail (chase_momentum).</summary>
        public const float DefaultChaseMomentumSeconds = 0.8f;
        public const float MinChaseMomentumSeconds = 0f;
        public const float MaxChaseMomentumSeconds = 2f;

        /// <summary>SearchSeconds: a search's length from its start or its last clue (search_time).</summary>
        public const float DefaultSearchSeconds = 35f;
        public const float MinSearchSeconds = 2f;
        public const float MaxSearchSeconds = 120f;

        public const bool DefaultScan = true;
        public const bool DefaultPursuitLook = true;
        public const bool DefaultPersonality = true;
        public const bool DefaultPersonalityListening = true;

        /// <summary>PersonalityListenSeconds: the listen after a lost hunt (personality_listen_time).</summary>
        public const float DefaultPersonalityListenSeconds = 1.15f;
        public const float MinPersonalityListenSeconds = 0.3f;
        public const float MaxPersonalityListenSeconds = 2f;

        /// <summary>The chase runs at HuntSpeed times ChaseFactor, and PursuitFactor times that while the player aims away.</summary>
        public const float ChaseFactor = 1.1f;
        public const float PursuitFactor = 1.5f;

        /// <summary>
        /// Temporary chase speed burst defaults and bounds: ChaseBurstFactor overrides PursuitFactor while active
        /// (1.85 * 1.1 * 2.5 = 5.0875 m/s at default HuntSpeed).
        /// </summary>
        public const float DefaultChaseBurstFactor = 1.85f;
        public const float MinChaseBurstFactor = 1f;
        public const float MaxChaseBurstFactor = 2.5f;
        public const float DefaultPostGrabBurstSeconds = 5f;
        public const float MaxPostGrabBurstSeconds = 15f;
        public const float DefaultFirstSpotBurstSeconds = 3f;
        public const float MaxFirstSpotBurstSeconds = 10f;
        public const float DefaultFirstSpotBurstCooldownSeconds = 18f;
        public const float MaxFirstSpotBurstCooldownSeconds = 120f;

        /// <summary>The player aims away when their aim's dot with the flat direction from them to the robot is at most this.</summary>
        public const float AimAwayDot = -0.2f;

        /// <summary>A seen player whose feet are at or within this distance of the robot, in metres, holds the chase in place, facing them: just inside the ready reach.</summary>
        public const float CatchStopMetres = 1.10f;

        /// <summary>A held chase lets go once the player's feet are beyond this distance, in metres, so the hold does not flicker at its edge.</summary>
        public const float CatchResumeMetres = 1.15f;

        /// <summary>A visible player nearer than this is in reach: 115 cm.</summary>
        public const float ReadyReachUnits = 115f / 2.54f;

        /// <summary>After the last sight the trail's ends wait this long; an untargetable player ends the hunt past it.</summary>
        public const double LossGuardSeconds = 0.5;

        /// <summary>The trail goes cold this long after its freshest point.</summary>
        public const double FreshSeconds = 8.0;

        /// <summary>The trail is too long this long after the last sight.</summary>
        public const double LongestSeconds = 25.0;

        /// <summary>The trail keeps its latest points, timed.</summary>
        public const int TrailPoints = 12;

        /// <summary>The last known point is reached within this planar distance and under TrailReachHeightUnits of height.</summary>
        public const float TrailReachUnits = 40f;
        public const float TrailReachHeightUnits = 50f;

        /// <summary>The push past the trail's end tries these distances along the flight, longest first.</summary>
        public const float PushLongUnits = 140f;
        public const float PushMiddleUnits = 100f;
        public const float PushShortUnits = 60f;

        /// <summary>
        /// The flight: the oldest trail point within FlightWindowSeconds of the newest, at least FlightMinUnits away from it;
        /// else the observed velocity at FlightMinSpeedUnits or faster.
        /// </summary>
        public const double FlightWindowSeconds = 2.0;
        public const float FlightMinUnits = 24f;
        public const float FlightMinSpeedUnits = 40f;

        /// <summary>A trail point snaps to the NavMesh within SnapRadiusUnits, kept only within SnapShiftUnits and SnapRiseUnits of height.</summary>
        public const float SnapRadiusUnits = 100f;
        public const float SnapShiftUnits = 80f;
        public const float SnapRiseUnits = 48f;

        /// <summary>A sound feeds the trail only this long after the last sight.</summary>
        public const double SoundAfterSightSeconds = 0.3;

        /// <summary>The head looks this far ahead along the trail's path while the robot moves faster than TrailLookMinSpeedUnits.</summary>
        public const float TrailLookUnits = 120f;
        public const float TrailLookMinSpeedUnits = 5f;

        /// <summary>
        /// The pursuit's path is rebuilt when its goal moved more than RepathMoveUnits, no sooner than RepathBaseSeconds
        /// after the last build, plus RepathSpanSeconds scaled by how far beyond RepathNearUnits the goal is, over
        /// RepathFarSpanUnits.
        /// </summary>
        public const float RepathMoveUnits = 32f;
        public const double RepathBaseSeconds = 0.35;
        public const double RepathSpanSeconds = 0.65;
        public const float RepathNearUnits = 1000f;
        public const float RepathFarSpanUnits = 2000f;

        /// <summary>
        /// A chase start plays when the robot moves no faster than ChaseStartMaxSpeedUnits, at most once per
        /// ChaseStartCooldownSeconds; it is skipped for a player nearer than ChaseStartSkipUnits and lasts at most
        /// ChaseStartMaxSeconds.
        /// </summary>
        public const float ChaseStartMaxSpeedUnits = 15f;
        public const double ChaseStartCooldownSeconds = 6.0;
        public const float ChaseStartSkipUnits = 65f;
        public const double ChaseStartMaxSeconds = 2.0;

        /// <summary>A hunt that ended less than this long ago still counts as recent.</summary>
        public const double RecentHuntSeconds = 5.0;

        /// <summary>A search's walk arrives within this distance: 100 cm.</summary>
        public const float SearchArrivalUnits = 100f / 2.54f;

        /// <summary>At the search's point the robot clears for a time picked between these, looking ClearLookUnits along the flight when it knows one.</summary>
        public const double ClearMinSeconds = 2.0;
        public const double ClearMaxSeconds = 6.0;
        public const float ClearLookUnits = 120f;

        /// <summary>A change of the chase speed's branch is logged, and again as settled this long after.</summary>
        public const double SpeedSettleSeconds = 1.0;

        /// <summary>A sighting's velocity comes from the last one within ObservationSeconds, capped at ObservationMaxSpeedUnits.</summary>
        public const double ObservationSeconds = 1.0;
        public const float ObservationMaxSpeedUnits = 600f;
    }
}
