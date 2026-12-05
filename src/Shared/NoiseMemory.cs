using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Hearing baseline for the sight-first creatures: remembers the last loud noise a
    /// creature heard. Adoption pattern:
    /// <list type="bullet">
    /// <item>Hold one instance per AI (<c>private readonly NoiseMemory _noise = new NoiseMemory();</c>).</item>
    /// <item>Override <c>DetectNoise</c>: act on the server only; ignore it while dead or
    /// stunned (<see cref="EnemyStun.IsStunned"/>), when <c>timesPlayedInOneSpot</c> is high
    /// (vanilla ignores repeats above 10-15), and for the creature's own noise IDs; then call
    /// <see cref="Record"/>. Vanilla calls DetectNoise on every machine that plays the noise,
    /// and remote players' footsteps (noiseID 7) play on the server, so server-only hearing
    /// still hears everyone.</item>
    /// <item><c>ReceiveLoudNoiseBlast</c> (air horn, boombox blast) already feeds
    /// DetectNoise in the base class (noiseID 41888, loudness 1 or 0.7); an override must
    /// call base or record into the same memory.</item>
    /// <item>Consult the memory only from idle/roam/search states: turn toward the position,
    /// re-seed the search there, or bias target selection. NEVER start an attack or a chase
    /// from noise alone; sight still decides aggro.</item>
    /// </list>
    /// </summary>
    internal sealed class NoiseMemory
    {
        // Vanilla's room layer (MouthDogAI.DetectNoise, OccludeAudio): a wall between the
        // listener and the noise halves its loudness.
        private const int RoomMask = 256;

        // A quieter noise cannot replace a louder one for this long, so continuous
        // footsteps do not overwrite an air horn the same frame.
        private const float LouderNoiseHoldSeconds = 1.5f;

        private Vector3 _position;
        private float _loudness;
        private float _heardAt;
        private bool _hasNoise;

        /// <summary>Position of the remembered noise; only meaningful while <see cref="HasRecent"/> is true.</summary>
        internal Vector3 Position => _position;

        /// <summary>Loudness after occlusion of the remembered noise.</summary>
        internal float Loudness => _loudness;

        /// <summary>
        /// Remembers the noise if it is loud enough at <paramref name="listener"/>. Mirrors
        /// vanilla MouthDogAI: loudness halves through a wall, and the noise is heard only
        /// within <paramref name="maxRange"/> scaled by that loudness. Returns true when the
        /// noise was stored.
        /// </summary>
        internal bool Record(Vector3 position, float loudness, float minLoudness, Vector3 listener, float maxRange)
        {
            float effective = loudness;
            if (Physics.Linecast(listener, position, RoomMask, QueryTriggerInteraction.Ignore))
                effective *= 0.5f;
            if (effective < minLoudness)
                return false;

            float hearingRange = maxRange * effective;
            if ((position - listener).sqrMagnitude > hearingRange * hearingRange)
                return false;

            float now = Time.time;
            if (_hasNoise && effective < _loudness && now - _heardAt < LouderNoiseHoldSeconds)
                return false;

            _position = position;
            _loudness = effective;
            _heardAt = now;
            _hasNoise = true;
            return true;
        }

        /// <summary>True when a noise was recorded no more than <paramref name="maxAge"/> seconds ago.</summary>
        internal bool HasRecent(float maxAge)
        {
            return _hasNoise && Time.time - _heardAt <= maxAge;
        }

        /// <summary>
        /// Returns and forgets the remembered noise when it is no older than
        /// <paramref name="maxAge"/> seconds; a stale noise is forgotten and false returned.
        /// </summary>
        internal bool TryTake(float maxAge, out Vector3 position)
        {
            bool recent = HasRecent(maxAge);
            position = recent ? _position : Vector3.zero;
            Clear();
            return recent;
        }

        /// <summary>Forgets the remembered noise.</summary>
        internal void Clear()
        {
            _hasNoise = false;
            _loudness = 0f;
        }
    }
}
