using System;

namespace Y4NGZType05
{
    /// <summary>The families of cue a newer one of the same family replaces on one robot.</summary>
    internal enum Type05CueGroup : byte
    {
        None = 0,
        Personality = 1,
        Scanner = 2,
        Weld = 3,
        PowerState = 4,
        Choke = 5,
    }

    /// <summary>The foot a footstep event belongs to.</summary>
    internal enum Type05FootSide : byte
    {
        None = 0,
        Left = 1,
        Right = 2,
    }

    internal enum Type05CurveMode : byte
    {
        Linear = 0,
        Cubic = 1,
        Constant = 2,
    }

    internal readonly struct Type05CurveKey
    {
        public readonly float Time;
        public readonly float Value;
        public readonly float Arrive;
        public readonly float Leave;
        public readonly Type05CurveMode Mode;

        public Type05CurveKey(float time, float value, float arrive, float leave, Type05CurveMode mode)
        {
            Time = time;
            Value = value;
            Arrive = arrive;
            Leave = leave;
            Mode = mode;
        }
    }

    /// <summary>A keyed curve: each segment takes the interpolation mode of its earlier key.</summary>
    internal sealed class Type05Curve
    {
        private readonly Type05CurveKey[] _keys;

        public Type05Curve(Type05CurveKey[] keys)
        {
            _keys = keys;
        }

        /// <summary>The value at t seconds: fallback with no keys, the first value before the first key, the last after the last.</summary>
        public float Evaluate(float t, float fallback)
        {
            if (_keys.Length == 0)
            {
                return fallback;
            }

            if (t <= _keys[0].Time)
            {
                return _keys[0].Value;
            }

            for (int i = 1; i < _keys.Length; i++)
            {
                Type05CurveKey b = _keys[i];
                if (t > b.Time)
                {
                    continue;
                }

                Type05CurveKey a = _keys[i - 1];
                if (a.Mode == Type05CurveMode.Constant)
                {
                    return a.Value;
                }

                float dt = b.Time - a.Time;
                float u = Type05AudioRules.Saturate((t - a.Time) / Math.Max(1e-5f, dt));
                if (a.Mode == Type05CurveMode.Cubic)
                {
                    float u2 = u * u;
                    float u3 = u2 * u;
                    return (2f * u3 - 3f * u2 + 1f) * a.Value + (u3 - 2f * u2 + u) * dt * a.Leave
                        + (-2f * u3 + 3f * u2) * b.Value + (u3 - u2) * dt * b.Arrive;
                }

                return a.Value + (b.Value - a.Value) * u;
            }

            return _keys[_keys.Length - 1].Value;
        }
    }

    /// <summary>One band of a distance cross-fade, in metres.</summary>
    internal readonly struct Type05CrossFade
    {
        public readonly float FadeInStart;
        public readonly float FadeInEnd;
        public readonly float FadeOutStart;
        public readonly float FadeOutEnd;
        public readonly float Volume;

        public Type05CrossFade(float fadeInStart, float fadeInEnd, float fadeOutStart, float fadeOutEnd, float volume)
        {
            FadeInStart = fadeInStart;
            FadeInEnd = fadeInEnd;
            FadeOutStart = fadeOutStart;
            FadeOutEnd = fadeOutEnd;
            Volume = volume;
        }

        public float Gain(float metres)
        {
            float gain = Volume;
            if (FadeInEnd > FadeInStart)
            {
                gain *= Type05AudioRules.Saturate((metres - FadeInStart) / (FadeInEnd - FadeInStart));
            }

            if (FadeOutEnd > FadeOutStart)
            {
                gain *= 1f - Type05AudioRules.Saturate((metres - FadeOutStart) / (FadeOutEnd - FadeOutStart));
            }

            return gain;
        }
    }

    /// <summary>The addon's Lehmer stream: the state starts at the seed and each draw steps it first.</summary>
    internal struct Type05Lehmer
    {
        private const long Multiplier = 48271;
        private const long Modulus = 2147483647;
        private long _state;

        public Type05Lehmer(ushort seed)
        {
            _state = seed;
        }

        /// <summary>The next value in [a, b]; a == b still steps the stream.</summary>
        public double Next(double a, double b)
        {
            _state = _state * Multiplier % Modulus;
            return a + (b - a) * _state / (double)Modulus;
        }
    }

    /// <summary>Units, the distance rules the cue playback shares, and the victim's voice files the robot never plays.</summary>
    internal static class Type05AudioRules
    {
        // The name prefixes of the files that are the victim's voice: the throw's and the choke's voice lines and the
        // slap's hit voice.
        private static readonly string[] VictimVoicePrefixes = { "type5_throw_vo_", "sfx_helmethit_voice_", "type5_choke_vo_" };

        /// <summary>One Source unit in metres.</summary>
        public const double SourceUnitMetres = 0.0254;

        /// <summary>The one cue with a gap between plays.</summary>
        public const string GappedCueName = "RT_sfx_t5_ChatterRandom";

        public const double GapSeconds = 3.0;

        public static float UnitsToMetres(double units) => (float)(units * SourceUnitMetres);

        public static float CentimetresToMetres(double centimetres) => (float)(centimetres / 100.0);

        public static float Saturate(float value) => value < 0f ? 0f : value > 1f ? 1f : value;

        /// <summary>The sound file (its name) is the victim's voice, which the robot never plays.</summary>
        public static bool VictimVoice(string fileName)
        {
            for (int i = 0; i < VictimVoicePrefixes.Length; i++)
            {
                if (fileName.StartsWith(VictimVoicePrefixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The row's gain at metres: the first or last value beyond the stops, linear between them, tapering to 0 over the
        /// last 15% of maxMetres. Without a row: 1 when layered, else a fall-off from 70 Source units to maxMetres.
        /// </summary>
        public static float DistanceGain(float[] stopsMetres, float[] row, float metres, float maxMetres, bool layered)
        {
            if (row == null)
            {
                if (layered)
                {
                    return 1f;
                }

                float near = UnitsToMetres(70.0);
                return 1f - Saturate((metres - near) / Math.Max(UnitsToMetres(1.0), maxMetres - near));
            }

            int last = row.Length - 1;
            float gain;
            if (metres <= stopsMetres[0])
            {
                gain = row[0];
            }
            else if (metres >= stopsMetres[last])
            {
                gain = row[last];
            }
            else
            {
                int i = 1;
                while (metres > stopsMetres[i])
                {
                    i++;
                }

                float span = stopsMetres[i] - stopsMetres[i - 1];
                float u = span > 0f ? (metres - stopsMetres[i - 1]) / span : 1f;
                gain = row[i - 1] + (row[i] - row[i - 1]) * u;
            }

            return gain * (1f - Saturate((metres - 0.85f * maxMetres) / (0.15f * maxMetres)));
        }
    }
}
