using System;

namespace Y4NGZType05
{
    /// <summary>
    /// One strength's pacing profile: the pressure at which a player is released, how long pressure may last, how long a
    /// release rests, and the multipliers on the search radius and the hint interval.
    /// </summary>
    internal readonly struct Type05DirectorProfile
    {
        /// <summary>Pressure points at which the phase turns to release.</summary>
        public readonly double Release;

        /// <summary>Seconds in the pressure phase after which a pressure above the time-release floor releases.</summary>
        public readonly double PressureSeconds;

        /// <summary>The rest's shortest length in seconds.</summary>
        public readonly double RestMin;

        /// <summary>The rest's longest length in seconds.</summary>
        public readonly double RestMax;

        /// <summary>Pressure must be below this for a rest to end.</summary>
        public readonly double RestCeiling;

        /// <summary>Seconds since the last contact after which the search radius shrinks.</summary>
        public readonly double QuietSeconds;

        /// <summary>The search radius multiplier.</summary>
        public readonly double Reach;

        /// <summary>The hint interval multiplier.</summary>
        public readonly double Interval;

        public Type05DirectorProfile(double release, double pressureSeconds, double restMin, double restMax,
            double restCeiling, double quietSeconds, double reach, double interval)
        {
            Release = release;
            PressureSeconds = pressureSeconds;
            RestMin = restMin;
            RestMax = restMax;
            RestCeiling = restCeiling;
            QuietSeconds = quietSeconds;
            Reach = reach;
            Interval = interval;
        }
    }

    /// <summary>
    /// The director's authored numbers and the defaults and bounds of its config keys. Distances are metres (the addon's
    /// Source units, 1 u = 0.0254 m, are noted where a constant is a distance); times are rule-clock seconds.
    /// </summary>
    internal static class Type05DirectorTuning
    {
        public const bool DefaultEnabled = true;

        /// <summary>DirectorStrength: the profile, 1 (gentle) to 4 (relentless).</summary>
        public const int DefaultStrength = 2;
        public const int MinStrength = 1;
        public const int MaxStrength = 4;

        /// <summary>DirectorIntervalSeconds: the base seconds between hints.</summary>
        public const float DefaultIntervalSeconds = 12f;
        public const float MinIntervalSeconds = 5f;
        public const float MaxIntervalSeconds = 60f;

        /// <summary>DirectorRadius: the base hint radius, metres (420 u).</summary>
        public const float DefaultRadius = 10.668f;
        public const float MinRadius = 4.572f;
        public const float MaxRadius = 22.86f;

        /// <summary>DirectorReliefSeconds: the longest reprieve after a sustained pursuit.</summary>
        public const float DefaultReliefSeconds = 8f;
        public const float MinReliefSeconds = 0f;
        public const float MaxReliefSeconds = 20f;

        public const bool DefaultAdaptivePressure = true;
        public const bool DefaultColdTrails = true;

        private static readonly Type05DirectorProfile[] Profiles =
        {
            new Type05DirectorProfile(70, 120, 45, 70, 35, 150, 1.25, 1.3),
            new Type05DirectorProfile(85, 100, 30, 50, 45, 110, 1.0, 1.0),
            new Type05DirectorProfile(92, 85, 20, 35, 55, 80, 0.85, 0.8),
            new Type05DirectorProfile(98, 70, 12, 22, 65, 55, 0.7, 0.65),
        };

        /// <summary>The profile of a strength; a strength outside 1 to 4 clamps to the nearest.</summary>
        public static Type05DirectorProfile Profile(int strength) =>
            Profiles[(strength < MinStrength ? MinStrength : strength > MaxStrength ? MaxStrength : strength) - 1];

        /// <summary>The pacing tick's cadence.</summary>
        public const double TickSeconds = 1.0;

        /// <summary>The first hint attempt comes this long after the director starts, and after a new player arrives.</summary>
        public const double FirstAttemptSeconds = 3.0;

        /// <summary>The longest elapsed time one tick counts.</summary>
        public const double MaxElapsedSeconds = 1.5;

        /// <summary>Within this distance a player adds proximity intensity (1000 u).</summary>
        public const float ProximityMetres = 25.4f;

        /// <summary>The proximity intensity at distance 0.</summary>
        public const double ProximityGain = 1.2;

        /// <summary>Intensity added while the robot hunts, verifies or attacks the player.</summary>
        public const double EngagedIntensity = 3.0;

        /// <summary>Intensity added while the player is visible within VisibleMetres.</summary>
        public const double VisibleIntensity = 2.0;

        /// <summary>A visible player within this distance counts as contact (1600 u).</summary>
        public const float VisibleMetres = 40.64f;

        public const double IntensityCap = 8.0;

        /// <summary>Pressure points lost per second at zero intensity.</summary>
        public const double PressureDecay = 1.8;

        public const double PressureMax = 100.0;

        /// <summary>Intensity above this turns build into pressure.</summary>
        public const double PressureIntensity = 1.0;

        /// <summary>A pressure phase ends with no pressure once it has lasted this long.</summary>
        public const double PressureEndSeconds = 20.0;

        /// <summary>The time-driven release needs pressure above this.</summary>
        public const double TimedReleasePressure = 40.0;

        /// <summary>A release becomes rest once the nearest distance exceeds this (1000 u).</summary>
        public const float ReleaseNearestMetres = 25.4f;

        /// <summary>A release becomes rest after this long once the intensity is below ReleaseCalmIntensity.</summary>
        public const double ReleaseSeconds = 35.0;
        public const double ReleaseCalmIntensity = 1.0;

        public const double HeatDecay = 0.15;
        public const double HeatCap = 30.0;
        public const double HeatGunfire = 3.0;
        public const double HeatVoice = 0.1;

        /// <summary>Any other noise adds its unreduced range over this many metres times HeatOtherScale.</summary>
        public const float HeatOtherRangeMetres = 25.4f;
        public const double HeatOtherScale = 0.25;

        /// <summary>A noise moves the anchor only if it added at least this much heat.</summary>
        public const double HeatAnchorMinimum = 0.1;

        /// <summary>A noise is recent for this long.</summary>
        public const double NoiseRecentSeconds = 20.0;

        /// <summary>The noise anchor's grid cell (128 u).</summary>
        public const float NoiseCellMetres = 3.2512f;

        /// <summary>The player anchor's grid cell (256 u).</summary>
        public const float PlayerCellMetres = 6.5024f;

        public const double AnchorRefreshSeconds = 8.0;

        /// <summary>The smallest radius without a recent noise (160 u).</summary>
        public const double RadiusFloorMetres = 4.064;

        /// <summary>The smallest radius with a recent noise (240 u).</summary>
        public const double RadiusNoiseFloorMetres = 6.096;

        /// <summary>The radius loses half of its size at this much heat.</summary>
        public const double RadiusHeatCap = 20.0;

        public const double RadiusHeatCut = 0.5;
        public const double RadiusQuietFactor = 0.7;
        public const double RadiusPressureFactor = 0.85;
        public const double EscapeCut = 0.05;

        /// <summary>The hint point lies at least this fraction of the radius from the anchor.</summary>
        public const float AnnulusInner = 0.25f;

        /// <summary>A hint point is at least this far from the player's feet (96 u).</summary>
        public const float PlayerExclusionMetres = 2.4384f;

        public const int CandidateAttempts = 12;
        public const int PathQueries = 4;
        public const int HintAttempts = 3;

        /// <summary>The radius retry multiplier and its cap (900 u).</summary>
        public const float RadiusRetryFactor = 1.8f;
        public const float RadiusRetryMax = 22.86f;

        /// <summary>The approach deadline is the path over the walk speed plus ApproachPadSeconds, clamped.</summary>
        public const float ApproachMinSpeed = 0.508f;
        public const float ApproachPadSeconds = 15f;
        public const float ApproachMinSeconds = 20f;
        public const float ApproachMaxSeconds = 90f;

        /// <summary>No real stimulus for this long makes the robot quiet.</summary>
        public const double QuietSeconds = 6.0;

        public const double NoPlayerRetrySeconds = 2.0;
        public const double GlobalRetryMax = 30.0;
        public const double ZoneFailureBase = 5.0;
        public const double ZoneFailureMax = 60.0;
        public const double PressureIntervalFactor = 0.7;
        public const double RevisitDelayMax = 6.0;

        /// <summary>A withdrawal lasts the longer of this and the profile's rest maximum.</summary>
        public const double WithdrawalMinSeconds = 20.0;

        /// <summary>The withdrawal's candidate nodes lie within this of the robot (1500 u).</summary>
        public const float WithdrawalRadiusMetres = 38.1f;
        public const int WithdrawalSamples = 12;

        /// <summary>A withdrawal point is farther from the origin than the robot by more than this (300 u).</summary>
        public const float WithdrawalMarginMetres = 7.62f;

        /// <summary>The withdrawal scan stops once a point is this far from the origin (1200 u).</summary>
        public const float WithdrawalEarlyMetres = 30.48f;

        /// <summary>A real search a withdrawal cuts short ends this long after the withdrawal.</summary>
        public const double WithdrawalSearchSeconds = 6.0;

        public const double PursuitHuntRate = 0.035;
        public const double PursuitAttackRate = 0.09;
        public const double PursuitVisibleRate = 0.025;

        /// <summary>The visible bonus fades to nothing at this distance (500 u).</summary>
        public const float PursuitVisibleMetres = 12.7f;

        public const double PursuitDecay = 0.014;
        public const double ExposureDecay = 0.014;
        public const double ExposureGainBase = 0.014;
        public const double PursuitCap = 1.0;

        /// <summary>A pursuit that ends above this pressure leaves a pending relief.</summary>
        public const double PursuitReliefFloor = 0.65;

        public const int EscapeCap = 5;
        public const double EscapeDecaySeconds = 120.0;

        public const int TrailCapacity = 4;

        /// <summary>A trail within this distance of a stored one is a duplicate (200 u).</summary>
        public const float TrailDuplicateMetres = 5.08f;

        public const double TrailDueMinSeconds = 60.0;
        public const double TrailDueSpanSeconds = 60.0;
        public const double TrailExpirySeconds = 300.0;
        public const double TrailRetrySeconds = 20.0;

        /// <summary>A revisit candidate snaps to the NavMesh within this horizontally (80 u) and this vertically (40 u).</summary>
        public const float RevisitSnapMetres = 2.032f;
        public const float RevisitSnapHeightMetres = 1.016f;

        /// <summary>The seconds a withdrawal from a released player lasts.</summary>
        public static double WithdrawalSeconds(in Type05DirectorProfile profile) =>
            profile.RestMax > WithdrawalMinSeconds ? profile.RestMax : WithdrawalMinSeconds;
    }

    /// <summary>The director's stateless rules: intensity, grid snapping, intervals, the approach deadline, withdrawal picks and the hint point test.</summary>
    internal static class Type05DirectorRules
    {
        /// <summary>The pressure a player's proximity and contact add per second: proximity under 25.4 m, +3 when engaged, else +2 when visible within 40.64 m; capped at 8.</summary>
        public static double Intensity(float distance, bool engaged, bool visible)
        {
            double value = distance < Type05DirectorTuning.ProximityMetres
                ? (1.0 - distance / Type05DirectorTuning.ProximityMetres) * Type05DirectorTuning.ProximityGain
                : 0.0;
            if (engaged)
            {
                value += Type05DirectorTuning.EngagedIntensity;
            }
            else if (distance < Type05DirectorTuning.VisibleMetres && visible)
            {
                value += Type05DirectorTuning.VisibleIntensity;
            }

            return Math.Min(value, Type05DirectorTuning.IntensityCap);
        }

        /// <summary>Whether the player is in contact with the robot: engaged, or visible within 40.64 m.</summary>
        public static bool Contact(float distance, bool engaged, bool visible) =>
            engaged || (distance < Type05DirectorTuning.VisibleMetres && visible);

        /// <summary>The value rounded to the nearest multiple of cell: floor(v / cell + 0.5) x cell.</summary>
        public static float Snap(float value, float cell) => MathF.Floor(value / cell + 0.5f) * cell;

        /// <summary>The seconds from one hint to the next: the base times the profile's multiplier, times 0.7 while the player is in pressure.</summary>
        public static double Interval(float baseSeconds, int strength, bool pressure) =>
            baseSeconds * Type05DirectorTuning.Profile(strength).Interval
            * (pressure ? Type05DirectorTuning.PressureIntervalFactor : 1.0);

        /// <summary>Pursuit pressure per second: 0.09 while a catch holds the robot, else 0.035 plus up to 0.025 while the target is visible, fading to nothing at 12.7 m.</summary>
        public static double PursuitRate(bool catchBusy, bool visible, float distance)
        {
            if (catchBusy)
            {
                return Type05DirectorTuning.PursuitAttackRate;
            }

            return visible
                ? Type05DirectorTuning.PursuitHuntRate
                    + Type05DirectorTuning.PursuitVisibleRate * Math.Max(0.0, 1.0 - distance / Type05DirectorTuning.PursuitVisibleMetres)
                : Type05DirectorTuning.PursuitHuntRate;
        }

        /// <summary>The first deadline of an order's search: the path over the walk speed (at least 0.508 m/s) plus 15 s, clamped to 20..90 s.</summary>
        public static float ApproachSeconds(float pathLength, float walkSpeed)
        {
            float speed = walkSpeed > Type05DirectorTuning.ApproachMinSpeed ? walkSpeed : Type05DirectorTuning.ApproachMinSpeed;
            float seconds = pathLength / speed + Type05DirectorTuning.ApproachPadSeconds;
            if (float.IsNaN(seconds) || seconds > Type05DirectorTuning.ApproachMaxSeconds)
            {
                return Type05DirectorTuning.ApproachMaxSeconds;
            }

            return seconds < Type05DirectorTuning.ApproachMinSeconds ? Type05DirectorTuning.ApproachMinSeconds : seconds;
        }

        /// <summary>
        /// The withdrawal candidate to route to, or -1. here is the robot's distance to the origin, away[i] a candidate's
        /// (in sample order). A candidate qualifies when it is more than 7.62 m farther than here; the farthest wins, the
        /// first on a tie; the scan stops once the best is 30.48 m or more from the origin.
        /// </summary>
        public static int PickWithdrawal(float here, float[] away, int count)
        {
            float required = here + Type05DirectorTuning.WithdrawalMarginMetres;
            int best = -1;
            float bestAway = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                float value = away[i];
                if (value > required && value > bestAway)
                {
                    best = i;
                    bestAway = value;
                    if (bestAway >= Type05DirectorTuning.WithdrawalEarlyMetres)
                    {
                        break;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Whether a snapped candidate is a hint point: finite, within 0.25 x radius to radius of the anchor (inclusive)
        /// and at least 2.4384 m from the player's feet.
        /// </summary>
        public static bool HintPointOk(Type05Point point, Type05Point anchor, float radius, Type05Point player)
        {
            if (!Finite(point) || !Finite(anchor) || !Finite(player) || !float.IsFinite(radius))
            {
                return false;
            }

            float fromAnchor = Type05Point.Distance(point, anchor);
            return fromAnchor >= Type05DirectorTuning.AnnulusInner * radius
                && fromAnchor <= radius
                && Type05Point.Distance(point, player) >= Type05DirectorTuning.PlayerExclusionMetres;
        }

        /// <summary>Whether all three coordinates are finite.</summary>
        public static bool Finite(Type05Point point) =>
            float.IsFinite(point.X) && float.IsFinite(point.Y) && float.IsFinite(point.Z);
    }
}
