using System;

namespace Y4NGZMonsters.Shared
{
    // A creature's jaw follows the loudness of the clip it is voicing (S12 #403):
    // an RMS envelope at 60 frames a second, normalised to the clip's loudest
    // frame, read in decibels over a caller-chosen range and smoothed by the
    // caller's own filter. Unity-free so the regression suites can link it; each
    // creature feeds it AudioClip samples (JawEnvelopeClips) and its own clock.
    internal static class JawEnvelope
    {
        internal const int FramesPerSecond = 60;

        // One RMS value per 1/60 s of interleaved samples (all channels), each
        // divided by the loudest frame so the clip's peak reads 1.
        internal static float[] Build(float[] samples, int channels, int frequency)
        {
            if (samples == null || samples.Length == 0 || channels <= 0 || frequency <= 0) return Array.Empty<float>();
            int window = Math.Max(1, frequency / FramesPerSecond) * channels;
            int frames = (samples.Length + window - 1) / window;
            var envelope = new float[frames];
            float peak = 0f;
            for (int frame = 0; frame < frames; frame++)
            {
                int start = frame * window, end = Math.Min(samples.Length, start + window);
                double sum = 0;
                for (int i = start; i < end; i++) sum += (double)samples[i] * samples[i];
                float rms = (float)Math.Sqrt(sum / (end - start));
                envelope[frame] = Finite(rms) ? rms : 0f;
                peak = Math.Max(peak, envelope[frame]);
            }
            if (peak <= 0f) return envelope;
            for (int frame = 0; frame < frames; frame++) envelope[frame] /= peak;
            return envelope;
        }

        // True when the envelope has any audible frame; a null, empty or all-zero
        // envelope (unreadable or silent clip) has no loudness to follow.
        internal static bool HasSignal(float[] envelope)
        {
            if (envelope == null) return false;
            for (int frame = 0; frame < envelope.Length; frame++)
                if (envelope[frame] > 0f) return true;
            return false;
        }

        // The normalised level at a playback time; silence outside the clip.
        internal static float Level(float[] envelope, float seconds)
        {
            if (envelope == null || !Finite(seconds) || seconds < 0f) return 0f;
            long frame = (long)(seconds * FramesPerSecond);
            return frame < envelope.Length ? envelope[frame] : 0f;
        }

        // 0 at rangeDb below the clip's peak or quieter, 1 at the peak.
        internal static float Openness(float level, float rangeDb)
        {
            if (!Finite(level) || level <= 0f) return 0f;
            float db = 20f * (float)Math.Log10(level);
            return Math.Clamp((db + rangeDb) / rangeDb, 0f, 1f);
        }

        // One-pole smoothing toward target: attackSeconds opening, releaseSeconds closing.
        internal static float Smooth(float current, float target, float deltaSeconds, float attackSeconds, float releaseSeconds)
        {
            current = Finite(current) ? Math.Clamp(current, 0f, 1f) : 0f;
            target = Finite(target) ? Math.Clamp(target, 0f, 1f) : 0f;
            if (!Finite(deltaSeconds) || deltaSeconds <= 0f) return current;
            float seconds = target > current ? attackSeconds : releaseSeconds;
            return current + (target - current) * (1f - (float)Math.Exp(-deltaSeconds / seconds));
        }

        // Linear rate limit toward target: a full 0 to 1 sweep takes riseSeconds,
        // 1 to 0 takes fallSeconds. Never overshoots the target.
        internal static float Slew(float current, float target, float deltaSeconds, float riseSeconds, float fallSeconds)
        {
            current = Finite(current) ? Math.Clamp(current, 0f, 1f) : 0f;
            target = Finite(target) ? Math.Clamp(target, 0f, 1f) : 0f;
            if (!Finite(deltaSeconds) || deltaSeconds <= 0f) return current;
            if (target > current)
            {
                float step = riseSeconds > 0f ? deltaSeconds / riseSeconds : 1f;
                return Math.Min(target, current + step);
            }
            float drop = fallSeconds > 0f ? deltaSeconds / fallSeconds : 1f;
            return Math.Max(target, current - drop);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    }
}
