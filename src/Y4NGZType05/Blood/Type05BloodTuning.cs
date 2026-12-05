namespace Y4NGZType05
{
    /// <summary>
    /// The blood's numbers: the coat levels, the drip, the footprints and the drops. Distances are the addon's units (u)
    /// converted at 0.0254 m per unit; times are seconds.
    /// </summary>
    internal static class Type05BloodTuning
    {
        // Coat and credit.

        /// <summary>The highest coat level; a level is one credited kill and each level has its own sheet.</summary>
        public const byte MaxLevel = 3;

        /// <summary>The footprints a credited kill allows.</summary>
        public const int PrintsPerKill = 8;

        /// <summary>The coat fades from the old level to the new one over this long (2 s).</summary>
        public const double CoatFadeSeconds = 2.0;

        // Drip.

        /// <summary>The drip runs this long after a credited kill (12 s).</summary>
        public const double DripSeconds = 12.0;

        /// <summary>The time between two drops when the drip starts (0.14 s).</summary>
        public const float DripIntervalStart = 0.14f;

        /// <summary>The time between two drops when the drip ends (0.58 s).</summary>
        public const float DripIntervalEnd = 0.58f;

        // Footprints.

        /// <summary>A footprint lives this long (45 s).</summary>
        public const float PrintLifetime = 45f;

        /// <summary>A footprint fades out over the last this many seconds of its life (10 s).</summary>
        public const float PrintFadeSeconds = 10f;

        /// <summary>The same foot leaves no new print within this distance of its live one: 6 u.</summary>
        public const float PrintSpacing = 0.1524f;

        /// <summary>The side of a footprint's square: 2 x 5.99 u.</summary>
        public const float PrintWidth = 0.304292f;

        /// <summary>A footprint floats this far above the floor: 0.12 u.</summary>
        public const float PrintLift = 0.003048f;

        /// <summary>The floor under a print leans at most this far: its normal's y is at least this.</summary>
        public const float FloorMinNormalY = 0.65f;

        /// <summary>The footprints one robot keeps; the oldest is reused.</summary>
        public const int PrintPoolSize = 32;

        /// <summary>The footprint frames in the sheet.</summary>
        public const int PrintFrames = 4;

        /// <summary>A print's strength follows the remaining budget raised to this power.</summary>
        public const float PrintStrengthExponent = 0.7f;

        /// <summary>The weakest footfall pressure.</summary>
        public const float PressureMin = 0.75f;

        /// <summary>The firmest footfall pressure.</summary>
        public const float PressureMax = 1f;

        /// <summary>The footprints fade on this tick (0.125 s, 8 Hz).</summary>
        public const float PrintFadeInterval = 0.125f;

        // Foot probe.

        /// <summary>A print lands this far ahead of the foot bone: 3.694 u.</summary>
        public const float FootForward = 0.0938276f;

        /// <summary>A print lands this far to its own side of the foot bone: 0.38 u.</summary>
        public const float FootLateral = 0.009652f;

        /// <summary>The floor ray starts this far above the print's anchor: 10 u.</summary>
        public const float ProbeAboveFoot = 0.254f;

        /// <summary>The floor ray starts at least this far above the robot's root: 20 u.</summary>
        public const float ProbeAboveRoot = 0.508f;

        /// <summary>The floor ray ends this far below the robot's root: 24 u.</summary>
        public const float ProbeBelowRoot = 0.6096f;

        // Drops.

        /// <summary>A drop lives this long (1.45 s).</summary>
        public const float DropLifetime = 1.45f;

        /// <summary>A drop's size when it leaves the hand: 0.55 u.</summary>
        public const float DropStartSize = 0.01397f;

        /// <summary>A drop's size when it dies: 0.28 u.</summary>
        public const float DropEndSize = 0.007112f;

        /// <summary>A drop's downward acceleration: 600 u/s^2.</summary>
        public const float DropGravity = 15.24f;

        /// <summary>A drop's downward speed when it leaves the hand: 16 u/s.</summary>
        public const float DropFallSpeed = 0.4064f;

        /// <summary>The share of the hand's velocity a drop keeps.</summary>
        public const float DropInheritVelocity = 0.65f;
    }
}
