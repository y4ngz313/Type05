namespace Y4NGZType05
{
    /// <summary>
    /// The door work's authored numbers: sealing a one-exit room, breaking a weld, cutting a locked or welded door, and
    /// the defaults and bounds of the Doors config keys. Distances are metres (the addon's value in units, 1 u = 0.0254 m,
    /// is named beside each) and times are seconds on the rule clock.
    /// </summary>
    internal static class Type05DoorTuning
    {
        // Sealing.

        /// <summary>A real sighting older than this seals nothing; exactly this old still does.</summary>
        public const double SealSightMaxAge = 20.0;

        /// <summary>After players break a weld the robot starts no seal on that door for this long; not in the Lua.</summary>
        public const double SealBreakGrace = 30.0;

        /// <summary>A door seals only when its centre is strictly nearer the robot than this (350 u).</summary>
        public const float SealRadius = 8.89f;

        /// <summary>At most this many doors are weighed per seal check, nearest first.</summary>
        public const int SealCandidates = 2;

        /// <summary>One seal check each this many seconds.</summary>
        public const double SealCheckInterval = 0.3;

        /// <summary>The observed player must stand strictly farther than this (45 u) from the door plane, on the room side.</summary>
        public const float ObservationPlaneMin = 1.143f;

        /// <summary>The robot must stand at least this deep (40 u) inside the room, or its radius plus half the door's thickness plus EntryClearance when that is more.</summary>
        public const float RobotPlaneMin = 1.016f;

        /// <summary>The clearance (2 u) added to the robot's radius and half the door's thickness.</summary>
        public const float EntryClearance = 0.0508f;

        /// <summary>A refused seal is remembered per cell of this size (32 u) of the observation and of the robot.</summary>
        public const float RefusalCell = 0.8128f;

        /// <summary>The refusal memory is dropped each this many seconds.</summary>
        public const double RefusalReset = 20.0;

        /// <summary>A refused seal blocks the same cells for this long.</summary>
        public const double RefusalBlock = 4.0;

        /// <summary>A seal that ended unfinished is not tried on the same door again for this long.</summary>
        public const double SealRetryBackoff = 1.0;

        /// <summary>The seal that ends unfinished this many times in a row on one door refuses that door instead (RefusalBlock).</summary>
        public const int SealRetryAttempts = 3;

        // The operation's stages.

        /// <summary>The robot stands this far (24 u) from the door face.</summary>
        public const float StandDistance = 0.6096f;

        public const double ApproachLimit = 12.0;

        /// <summary>Closing an open door: 6 s plus 1 s margin.</summary>
        public const double CloseLimit = 7.0;

        /// <summary>Once the door reads shut, the close waits at most this long (strictly more times out) for its leaf to stop moving.</summary>
        public const double CloseSettleLimit = 2.0;

        /// <summary>A leaf that reads absent this long without a break is gone; a shorter absence is a moving leaf.</summary>
        public const double LeafGoneHold = 2.5;

        public const double PositionLimit = 8.0;

        /// <summary>The work stage may run this long beyond its duration.</summary>
        public const double WorkMargin = 1.0;

        /// <summary>A cut retreats this far (42 u) to the stand side, or RetreatFallback (30 u) when that is blocked.</summary>
        public const float RetreatPreferred = 1.0668f;
        public const float RetreatFallback = 0.762f;

        public const double RetreatLimit = 8.0;

        // Work length.

        /// <summary>DoorWorkSeconds: the length of a seal or a cut.</summary>
        public const float WorkSecondsDefault = 10.666667f;
        public const float WorkSecondsMin = 8f;
        public const float WorkSecondsMax = 30f;

        /// <summary>The unweld clip's own length; the runtime plays the loaded clip's length.</summary>
        public const float UnweldNativeSeconds = 5.3333335f;

        /// <summary>The weld cue starts this long before the work ends.</summary>
        public const double CueLead = 7.83;

        // The weld.

        /// <summary>WeldIntegrity: the weld's strength, and PressDamage of it goes with each press.</summary>
        public const int WeldIntegrityDefault = 200;
        public const int WeldIntegrityMin = 25;
        public const int WeldIntegrityMax = 1000;
        public const int PressDamage = 25;

        /// <summary>A player's presses are at least this far apart; exactly this far apart is accepted.</summary>
        public const double PressCooldown = 0.28;

        /// <summary>A press must come from within this reach (85 u) of the weld.</summary>
        public const float PressReach = 2.159f;

        /// <summary>What the host allows on top: its copy of a joined player stands a little behind the player's own.</summary>
        public const float PressReachSlack = 0.5f;

        /// <summary>DoorStrikeVolume: how loud a press sounds.</summary>
        public const float StrikeVolumeDefault = 1f;
        public const float StrikeVolumeMin = 0f;
        public const float StrikeVolumeMax = 1f;

        // The trap.

        /// <summary>A weld's trap holds this long after the weld completes, and after each refreshing sighting.</summary>
        public const double TrapHold = 45.0;

        /// <summary>A sighting of the trapped player under this many seconds old (strictly) restarts the hold.</summary>
        public const double TrapSightRefresh = 8.0;

        // Passing a closed door.

        public const double DoorWaitLimit = 6.0;
        public const double DoorRetryInterval = 0.8;
        public const double DoorMotionQuiet = 0.7;

        /// <summary>A search that door work paused is given at most its work seconds plus this much back, once per search.</summary>
        public const double SearchPauseExtra = 8.0;

        /// <summary>A route door must lie within this (120 u) of where the partial path ends.</summary>
        public const float RouteDoorReach = 3.048f;

        // The map.

        /// <summary>A door group matches a doorway pair within this flat and this vertical distance.</summary>
        public const float DoorwayMatchHorizontal = 1.25f;
        public const float DoorwayMatchVertical = 2f;
    }
}
