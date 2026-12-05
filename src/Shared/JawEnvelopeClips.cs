using System;
using System.Collections.Generic;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Reads and caches the <see cref="JawEnvelope"/> of an AudioClip. Envelopes are built once
    /// per clip and kept for the session; each creature DLL compiles its own private cache.
    /// </summary>
    internal static class JawEnvelopeClips
    {
        private static readonly Dictionary<AudioClip, float[]> Envelopes = new Dictionary<AudioClip, float[]>();

        /// <summary>
        /// The clip's envelope; empty when it has no readable samples. <paramref name="firstRead"/>
        /// is true only on the call that read the clip, so a caller can log an unreadable clip once.
        /// GetData returns real samples only for a clip decompressed on load (a CompressedInMemory
        /// clip returns none and a Streaming clip errors), so any other load type is cached empty.
        /// </summary>
        internal static float[] Get(AudioClip clip, out bool firstRead)
        {
            firstRead = false;
            if (clip == null) return Array.Empty<float>();
            if (Envelopes.TryGetValue(clip, out float[] envelope)) return envelope;

            firstRead = true;
            envelope = Array.Empty<float>();
            if (clip.loadType == AudioClipLoadType.DecompressOnLoad)
            {
                var samples = new float[clip.samples * clip.channels];
                if (clip.GetData(samples, 0)) envelope = JawEnvelope.Build(samples, clip.channels, clip.frequency);
            }
            Envelopes[clip] = envelope;
            return envelope;
        }
    }
}
