using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The hearing of a sight-first creature while it roams (#631): one <see cref="NoiseMemory"/>,
    /// the limits every such creature uses, and the cooldown between two searches re-centred on a
    /// noise. The creature keeps its own guards (server, dead, stunned, roaming) and starts its
    /// own search; hearing never picks a player.
    /// </summary>
    internal sealed class RoamingNoise
    {
        // A noise quieter than this after occlusion is not heard.
        private const float MinLoudness = 0.5f;
        // Hearing range in metres at loudness 1.
        private const float HearingRange = 20f;
        // A remembered noise older than this is forgotten.
        private const float MemorySeconds = 3f;
        // At most one re-centred search per this many seconds.
        private const float ReseedCooldownSeconds = 4f;
        // Vanilla's repeat counter: a noise played more often than this in one spot is ignored.
        private const int MaxRepeatsInOneSpot = 10;

        private readonly NoiseMemory _memory = new NoiseMemory();
        private float _nextReseedTime;

        /// <summary>
        /// Remembers a noise heard from <paramref name="listener"/>, unless it repeated too often
        /// in one spot. Call from <c>DetectNoise</c> after the creature's own guards.
        /// </summary>
        internal void Hear(Vector3 noisePosition, float noiseLoudness, int timesPlayedInOneSpot, Vector3 listener)
        {
            if (timesPlayedInOneSpot > MaxRepeatsInOneSpot)
                return;

            _memory.Record(noisePosition, noiseLoudness, MinLoudness, listener, HearingRange);
        }

        /// <summary>
        /// True, with the noise's position, when the cooldown has passed and a recent noise is
        /// remembered. The noise is forgotten and the cooldown starts. Past the cooldown a stale
        /// noise is forgotten too. Check the creature's own conditions first: a call that returns
        /// true must be followed by the search.
        /// </summary>
        internal bool TryTakeReseed(out Vector3 noisePosition)
        {
            noisePosition = Vector3.zero;
            if (Time.time < _nextReseedTime)
                return false;
            if (!_memory.TryTake(MemorySeconds, out noisePosition))
                return false;

            _nextReseedTime = Time.time + ReseedCooldownSeconds;
            return true;
        }

        /// <summary>Forgets the remembered noise; the cooldown is kept.</summary>
        internal void Clear()
        {
            _memory.Clear();
        }
    }
}
