using System;

namespace Y4NGZType05
{
    /// <summary>
    /// The facility's light on a player, in lux, and its ambient level 0 to 1. An HDRP point or spot light's
    /// Light.intensity holds its intensity in candela; at d metres it lights a point with intensity / d² lux, faded to 0
    /// at its range by HDRP's smooth window (clamp01(1 - (d / range)^4))², and a spot only inside its cone. The lights'
    /// sum over FullLux, clamped, is the ambient level.
    /// </summary>
    internal static class Type05AmbientLight
    {
        /// <summary>The sum in lux that counts as fully lit: the calibration of the ambient level, set from in-game readings.</summary>
        public const float FullLux = 10f;

        /// <summary>A light that would give less than this share of FullLux without a wall is not traced.</summary>
        public const float TraceShare = 0.01f;

        /// <summary>The occlusion line from the player stops this many metres short of the light, clear of its fixture.</summary>
        public const float FixtureClearance = 0.2f;

        // d² never drops below this, so a light at the player gives a finite value.
        private const float MinDistanceSquared = 1e-4f;

        /// <summary>The lux below which a light is not traced.</summary>
        public static float TraceLux => FullLux * TraceShare;

        /// <summary>A point light of candela at distance metres with its range in metres; 0 at or past the range and for a non-finite reading.</summary>
        public static float Point(float candela, float distance, float range)
        {
            if (!float.IsFinite(candela) || !float.IsFinite(distance) || !float.IsFinite(range) || candela <= 0f || distance >= range)
            {
                return 0f;
            }

            float ratio = distance / range;
            float window = Math.Clamp(1f - ratio * ratio * ratio * ratio, 0f, 1f);
            return candela / Math.Max(distance * distance, MinDistanceSquared) * window * window;
        }

        /// <summary>
        /// A spot light: as a point light when the angle from its forward to the player (offAxis, degrees) is at most
        /// half its full spotAngle, else 0.
        /// </summary>
        public static float Spot(float candela, float distance, float range, float offAxis, float spotAngle)
        {
            if (!float.IsFinite(offAxis) || !float.IsFinite(spotAngle) || offAxis > spotAngle / 2f)
            {
                return 0f;
            }

            return Point(candela, distance, range);
        }

        /// <summary>The ambient level of a sum in lux: the sum over FullLux, 0 to 1.</summary>
        public static float Normalize(float lux) => Math.Clamp(lux / FullLux, 0f, 1f);
    }
}
