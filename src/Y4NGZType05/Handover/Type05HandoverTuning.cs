namespace Y4NGZType05
{
    /// <summary>
    /// The handover's numbers: the defaults and bounds of its config keys and the authored rules between the dormant
    /// bodies. Distances are the addon's units (u) converted at 0.0254 m per unit; times are seconds.
    /// </summary>
    internal static class Type05HandoverTuning
    {
        // Config keys.

        /// <summary>TakeoverDistance: 403.149606 u, how far from a hunted player another body may take over.</summary>
        public const float TakeoverDefault = 10.24f;
        public const float TakeoverMin = 1.016f;
        public const float TakeoverMax = 101.6f;

        /// <summary>TransferDelay: 3 s, the shortest chase or search before another body may take over.</summary>
        public const float TransferDelayDefault = 3f;
        public const float TransferDelayMin = 3f;
        public const float TransferDelayMax = 60f;

        /// <summary>ProximityWake: 360 u, how close a player must come to a sleeping body for it to wake.</summary>
        public const float ProximityWakeDefault = 9.144f;
        public const float ProximityWakeMin = 1.016f;
        public const float ProximityWakeMax = 30.48f;

        /// <summary>Ambush: on, a sleeping body ahead of a fleeing player takes over and waits for them.</summary>
        public const bool AmbushDefault = true;

        // Pursuit and the shared path-check clock.

        /// <summary>A chase or search must be older than this (3 s) and than TransferDelay, strictly, before another body may take over.</summary>
        public const double MinPursuit = 3.0;

        /// <summary>The path-check deadline after each chase or early-search check (0.5 s).</summary>
        public const double CheckSeconds = 0.5;

        /// <summary>The early-search window after a long enough chase ends in a search (3 s), its end inclusive.</summary>
        public const double EarlySearchWindow = 3.0;

        // Proximity wake.

        /// <summary>The dormant proximity check runs this often (0.2 s).</summary>
        public const double ProximityTick = 0.2;

        /// <summary>The same body and player pair must hold this long (0.15 s), inclusive, before the body wakes.</summary>
        public const double Dwell = 0.15;

        /// <summary>A body wakes this long after the last transfer at the earliest (1.25 s), inclusive.</summary>
        public const double TransferGap = 1.25;

        /// <summary>A body takes over only when its squared distance is under this share (0.65) of the leader's squared distance.</summary>
        public const float Advantage = 0.65f;

        /// <summary>A hunted player's noise reaches this many times the proximity radius (1.4).</summary>
        public const float HuntedNoiseScale = 1.4f;

        /// <summary>A player nearer than this (120 u) is noticed whatever they do.</summary>
        public const float NoticeClose = 3.048f;

        /// <summary>A standing player moving faster than this (60 u/s) on the flat is noticed.</summary>
        public const float NoticeSpeed = 1.524f;

        // Work stint and depletion.

        /// <summary>A finished work stint hands over this long afterwards (0.5 s).</summary>
        public const double WorkDelay = 0.5;

        /// <summary>A depleted or destroyed body hands over once it has settled this long (0.5 s), inclusive.</summary>
        public const double DepletionSettle = 0.5;

        // Power-down presentation.

        /// <summary>The old body's chatter plays at this volume (0.65).</summary>
        public const float ChatterVolume = 0.65f;

        /// <summary>The chatter plays only on a change into Resting younger than this (0.5 s).</summary>
        public const double ChatterFresh = 0.5;

        // A melee hit on a dormant body.

        /// <summary>A reported hit point counts only at most this far (2 m) from the body's centre.</summary>
        public const float ImpactPointReach = 2f;

        /// <summary>The hitting player stands at most this far (4 m) from the body's centre.</summary>
        public const float ImpactPlayerReach = 4f;

        /// <summary>One hit on a body is relayed at most this often (0.25 s), inclusive.</summary>
        public const double ImpactRelaySeconds = 0.25;

        // The retire spot.

        /// <summary>A body parked within this flat distance (85 u) of a door origin is in the doorway.</summary>
        public const float DoorPlanar = 2.159f;

        /// <summary>A body parked within this vertical distance (100 u) of a door origin is in the doorway.</summary>
        public const float DoorVertical = 2.54f;

        // Ambush.

        /// <summary>An ambush needs this long (3 s), inclusive, since the last transfer.</summary>
        public const double AmbushMinSinceTransfer = 3.0;

        /// <summary>An observation older than this (8 s) predicts nothing; exactly this old still does.</summary>
        public const double AmbushObservationAge = 8.0;

        /// <summary>The observed speed must be at least this (20 u/s), inclusive.</summary>
        public const float AmbushMinSpeed = 0.508f;

        /// <summary>The prediction leads the observation by this many seconds of its velocity (0.8 s).</summary>
        public const float AmbushLeadSeconds = 0.8f;

        /// <summary>The lead is at most this long on the flat (140 u).</summary>
        public const float AmbushLeadCap = 3.556f;

        /// <summary>A body takes the ambush only strictly within this distance (240 u) of the predicted point.</summary>
        public const float AmbushRadius = 6.096f;

        /// <summary>A body takes the ambush only strictly within this height (80 u) of the predicted point.</summary>
        public const float AmbushHeight = 2.032f;

        /// <summary>A body must lie strictly more than this far (20 u) ahead of the observed player along their run.</summary>
        public const float AmbushAhead = 0.508f;

        /// <summary>Only this many of the nearest bodies are weighed (4).</summary>
        public const int AmbushCandidates = 4;

        /// <summary>The body's path must be strictly more than this much (30 u) shorter than the current body's.</summary>
        public const float AmbushSaving = 0.762f;

        /// <summary>The ambush waits this long (10 s) for the player.</summary>
        public const double AmbushWait = 10.0;

        /// <summary>No new ambush starts for this long (12 s) after one.</summary>
        public const double AmbushCooldown = 12.0;

        /// <summary>The waiting body turns to the watched point only when it is strictly farther than this (30 u) on the flat...</summary>
        public const float AmbushTurnDistance = 0.762f;

        /// <summary>...and strictly more than this many degrees off its heading (15).</summary>
        public const float AmbushTurnYaw = 15f;

        /// <summary>The waiting body looks at the watched point lifted by this (48 u).</summary>
        public const float AmbushLookHeight = 1.2192f;
    }
}
