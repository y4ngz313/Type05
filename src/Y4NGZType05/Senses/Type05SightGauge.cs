using System;

namespace Y4NGZType05
{
    /// <summary>
    /// What one player looks like to the robot this tick. Distance is in metres from the robot's eye to the player's
    /// body centre, angles in degrees from the robot's gaze (GazeAngle) and from its body forward (BodyAngle) to that
    /// direction, HorizontalSpeed in m/s. The eye line runs to the player's eye, the centre line to the body centre.
    /// ChasedTarget is true when the robot hunts and this player is its target.
    /// </summary>
    internal struct Type05SightSample
    {
        public float Distance { get; set; }
        public float GazeAngle { get; set; }
        public float BodyAngle { get; set; }
        public bool EyeLineClear { get; set; }
        public bool CentreLineClear { get; set; }
        public float Lit { get; set; }
        public bool Crouching { get; set; }
        public float HorizontalSpeed { get; set; }
        public bool ChasedTarget { get; set; }
    }

    /// <summary>One player's sight gauge: 0 unseen, 1 seen. A default gauge is empty.</summary>
    internal struct Type05SightGauge
    {
        public float Value;

        /// <summary>The time the rate was last above 0.</summary>
        public double LastRateAt;

        /// <summary>Whether the last Step had a rate above 0; only such a player can be seen or glimpsed.</summary>
        public bool Rated;

        /// <summary>
        /// Fills by rate x multiplier x dt, to 1 for a central player and to the peripheral cap otherwise (a higher
        /// gauge is pulled down to it); with no rate it holds for the drain delay, then drains.
        /// </summary>
        public void Step(float rate, bool central, float dt, double now, float multiplier)
        {
            Rated = rate > 0f;
            if (Rated)
            {
                Value = Math.Min(central ? 1f : Type05SensesTuning.PeripheralCap, Value + rate * multiplier * dt);
                LastRateAt = now;
            }
            else if (now - LastRateAt > Type05SensesTuning.DrainDelaySeconds)
            {
                Value = Math.Max(0f, Value - Type05SensesTuning.DrainPerSecond * dt);
            }
        }
    }

    /// <summary>The robot's sense tick: one dt for every player.</summary>
    internal struct Type05SightClock
    {
        private double _last;
        private bool _started;

        /// <summary>The seconds since the last tick, 0 to MaxTickSeconds; 0 on the first tick.</summary>
        public float Advance(double now)
        {
            float dt = _started ? (float)Math.Clamp(now - _last, 0.0, Type05SensesTuning.MaxTickSeconds) : 0f;
            _last = now;
            _started = true;
            return dt;
        }
    }

    /// <summary>The pause between glimpses.</summary>
    internal struct Type05GlimpseGate
    {
        private double _nextAt;

        /// <summary>True, and the pause starts, when the robot works, idles, investigates or searches and the last pause is over.</summary>
        public bool TryAccept(bool robotMayGlimpse, double now)
        {
            if (!robotMayGlimpse || now < _nextAt)
            {
                return false;
            }

            _nextAt = now + Type05SensesTuning.GlimpseCooldownSeconds;
            return true;
        }
    }

    /// <summary>The sight rules: how fast a player fills the gauge, which player is seen or glimpsed, and what the robot can see now.</summary>
    internal static class Type05Sight
    {
        /// <summary>The point t of the way from a to b, computed in double. For the finite values the senses pass (their distances, rates and light levels within bounds) it gives exactly a at t = 0, b at t = 1 and a for equal ends; that is not promised for arbitrary floats.</summary>
        public static float Lerp(float a, float b, float t) => (float)((double)a + ((double)b - a) * t);

        /// <summary>The sight range at this light: SightRange lit, at most the dark range unlit.</summary>
        public static float Range(float lit, in Type05SensesSettings settings)
        {
            return Lerp(Math.Min(Type05BodyTuning.Metres(Type05SensesTuning.DarkRangeUnits), settings.SightRange), settings.SightRange, lit);
        }

        /// <summary>Whether the player is in the robot's central view: within the central gaze angle or the close radius, or, for its target, the body forward.</summary>
        public static bool IsCentral(in Type05SightSample sample)
        {
            return sample.GazeAngle <= Type05SensesTuning.CentralAngle
                || sample.Distance <= Type05BodyTuning.Metres(Type05SensesTuning.CloseCentralUnits)
                || (sample.ChasedTarget && sample.BodyAngle <= Type05SensesTuning.CentralAngle);
        }

        /// <summary>
        /// The gauge fill per second at fill multiplier 1: 0 out of range, past the peripheral angle or without a line to
        /// the player; otherwise the distance and light rate, through partial cover, at least the point-blank rate for a
        /// central player in clear view under the point-blank distance (no crouch, speed or peripheral factor then),
        /// else scaled by crouching, speed and a peripheral view. central is the view the gauge cap uses.
        /// </summary>
        public static float Rate(in Type05SightSample sample, in Type05SensesSettings settings, out bool central)
        {
            float range = Range(sample.Lit, settings);
            central = false;
            if (sample.Distance > range)
            {
                return 0f;
            }

            central = IsCentral(sample);
            if (!central && sample.GazeAngle > Type05SensesTuning.PeripheralAngle)
            {
                return 0f;
            }

            float exposure;
            if (sample.EyeLineClear)
            {
                exposure = 1f;
            }
            else if (sample.CentreLineClear)
            {
                exposure = Type05SensesTuning.CoverExposure;
            }
            else
            {
                return 0f;
            }

            float ratio = Math.Clamp(sample.Distance / range, 0f, 1f);
            float rate = Lerp(Type05SensesTuning.NearRate, Type05SensesTuning.FarRate, ratio)
                * (Type05SensesTuning.LitFloor + Type05SensesTuning.LitSpan * sample.Lit) * exposure;
            if (central && sample.Distance < Type05BodyTuning.Metres(Type05SensesTuning.PointBlankUnits) && exposure == 1f)
            {
                return Math.Max(rate, Type05SensesTuning.PointBlankRate);
            }

            if (sample.Crouching)
            {
                rate *= Type05SensesTuning.CrouchFactor;
            }

            if (sample.HorizontalSpeed > Type05BodyTuning.Metres(Type05SensesTuning.FastSpeedUnits))
            {
                rate *= Type05SensesTuning.FastFactor;
            }
            else if (sample.HorizontalSpeed < Type05BodyTuning.Metres(Type05SensesTuning.StillSpeedUnits))
            {
                rate *= Type05SensesTuning.StillFactor;
            }

            return central ? rate : rate * Type05SensesTuning.PeripheralFactor;
        }

        /// <summary>
        /// The multiplier on a gauge's fill: the caller's fillMultiplier over the sighting threshold (held at 0.2 or
        /// more), times 1.4 while the robot searches and 2.5 for its chased target.
        /// </summary>
        public static float FillMultiplier(bool searching, bool chasedTarget, float fillMultiplier = 1f, float sightThreshold = 1f)
        {
            float fill = fillMultiplier / Math.Max(Type05SensesTuning.MinSightThreshold, sightThreshold);
            if (searching)
            {
                fill *= Type05SensesTuning.SearchingFill;
            }

            return chasedTarget ? fill * Type05SensesTuning.ChasedFill : fill;
        }

        /// <summary>
        /// The player seen or glimpsed after this tick's steps, or -1. Only players whose rate was above 0 this tick take
        /// part. Seen (seen = true): among gauges at 1 the least distanceFactor x Distance squared, the lower index on a
        /// tie. Else glimpsed (seen = false): among gauges from 0.35 the highest value, the lower index on a tie.
        /// samples and distanceFactors run parallel to gauges; no factors means 1 for everyone.
        /// </summary>
        public static int Pick(ReadOnlySpan<Type05SightGauge> gauges, ReadOnlySpan<Type05SightSample> samples, out bool seen,
            ReadOnlySpan<float> distanceFactors = default)
        {
            int best = -1;
            float bestScore = 0f;
            for (int i = 0; i < gauges.Length; i++)
            {
                if (!gauges[i].Rated || gauges[i].Value < Type05SensesTuning.SightLevel)
                {
                    continue;
                }

                float factor = distanceFactors.IsEmpty ? 1f : distanceFactors[i];
                float score = factor * samples[i].Distance * samples[i].Distance;
                if (best < 0 || score < bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            seen = best >= 0;
            if (seen)
            {
                return best;
            }

            float bestValue = 0f;
            for (int i = 0; i < gauges.Length; i++)
            {
                if (gauges[i].Rated && gauges[i].Value >= Type05SensesTuning.GlimpseLevel && (best < 0 || gauges[i].Value > bestValue))
                {
                    best = i;
                    bestValue = gauges[i].Value;
                }
            }

            return best;
        }

        /// <summary>The player's feet with x and z rounded to the clue grid; the caller then snaps it to the NavMesh.</summary>
        public static Type05Point GlimpseClue(Type05Point feet)
        {
            float grid = Type05BodyTuning.Metres(Type05SensesTuning.GlimpseGridUnits);
            return new Type05Point(MathF.Floor(feet.X / grid + 0.5f) * grid, feet.Y, MathF.Floor(feet.Z / grid + 0.5f) * grid);
        }

        /// <summary>
        /// Whether the robot can see the player for the verify and the hunt: within SightRange whatever the light, in
        /// central view, with a clear line to the player's eye.
        /// </summary>
        public static bool Visible(in Type05SightSample sample, in Type05SensesSettings settings)
        {
            return sample.Distance <= settings.SightRange && IsCentral(sample) && sample.EyeLineClear;
        }
    }
}
