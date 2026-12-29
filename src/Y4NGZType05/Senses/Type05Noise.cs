using System;

namespace Y4NGZType05
{
    /// <summary>What made a noise the host hears.</summary>
    internal enum Type05NoiseSource : byte
    {
        Footstep,
        HardLanding,
        DroppedItem,
        ShovelHit,
        Shotgun,
        Explosion,
        Flashlight,
        Voice,

        /// <summary>A hit from an attacker the robot did not see, heard beside the robot.</summary>
        Hit,

        /// <summary>A melee hit on a dormant body, heard at the body from no player.</summary>
        BodyImpact,
    }

    /// <summary>
    /// One noise as the host hears it. Slot is the acting player's slot, or Type05State.NoTarget for none; HasClient
    /// says the noise carries the acting player's client id, ClientId. Position is in metres, the source's own place (not
    /// raised for the wall test).
    /// </summary>
    internal readonly struct Type05Noise
    {
        public readonly Type05NoiseSource Source;
        public readonly int Slot;
        public readonly Type05Point Position;
        public readonly float Loudness;
        public readonly Type05RangeKind Kind;
        public readonly bool Extra;
        public readonly bool HasClient;
        public readonly ulong ClientId;

        public Type05Noise(Type05NoiseSource source, int slot, Type05Point position, float loudness, Type05RangeKind kind, bool extra)
            : this(source, slot, position, loudness, kind, extra, false, 0UL)
        {
        }

        private Type05Noise(Type05NoiseSource source, int slot, Type05Point position, float loudness, Type05RangeKind kind, bool extra,
            bool hasClient, ulong clientId)
        {
            Source = source;
            Slot = slot;
            Position = position;
            Loudness = loudness;
            Kind = kind;
            Extra = extra;
            HasClient = hasClient;
            ClientId = clientId;
        }

        /// <summary>This noise carrying the acting player's client id.</summary>
        public Type05Noise FromClient(ulong clientId) => new Type05Noise(Source, Slot, Position, Loudness, Kind, Extra, true, clientId);

        /// <summary>This noise as loud as quiet shoes leave it: share of a footstep, every other source unchanged.</summary>
        public Type05Noise InShoes(float share) => Source != Type05NoiseSource.Footstep ? this
            : new Type05Noise(Source, Slot, Position, Type05StepShare.Loudness(Loudness, share), Kind, Extra, HasClient, ClientId);
    }

    /// <summary>The hearing table: each source's loudness, range kind and whether it is an extra noise.</summary>
    internal static class Type05NoiseTable
    {
        /// <summary>
        /// The noise a source makes. A crouched footstep is crouched whether or not it sprints; a crouched hard landing is
        /// HardLandingCrouchFactor as loud; every other source ignores both flags.
        /// </summary>
        public static Type05Noise Describe(Type05NoiseSource source, int slot, Type05Point position, bool crouched, bool sprinting)
        {
            switch (source)
            {
                case Type05NoiseSource.Footstep:
                    float step = crouched ? Type05SensesTuning.FootstepCrouchedLoudness
                        : sprinting ? Type05SensesTuning.FootstepSprintingLoudness : Type05SensesTuning.FootstepWalkingLoudness;
                    return new Type05Noise(source, slot, position, step, Type05RangeKind.Sound, false);
                case Type05NoiseSource.HardLanding:
                    float landing = crouched ? Type05SensesTuning.HardLandingLoudness * Type05SensesTuning.HardLandingCrouchFactor
                        : Type05SensesTuning.HardLandingLoudness;
                    return new Type05Noise(source, slot, position, landing, Type05RangeKind.Sound, true);
                case Type05NoiseSource.DroppedItem:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.DroppedItemLoudness, Type05RangeKind.Sound, true);
                case Type05NoiseSource.ShovelHit:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.ShovelHitLoudness, Type05RangeKind.Sound, false);
                case Type05NoiseSource.Shotgun:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.GunshotLoudness, Type05RangeKind.Gunfire, false);
                case Type05NoiseSource.Explosion:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.ExplosionLoudness, Type05RangeKind.Gunfire, false);
                case Type05NoiseSource.Flashlight:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.FlashlightClickLoudness, Type05RangeKind.Sound, true);
                case Type05NoiseSource.Hit:
                case Type05NoiseSource.BodyImpact:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.OtherHitLoudness, Type05RangeKind.Sound, false);
                default:
                    return new Type05Noise(source, slot, position, Type05SensesTuning.VoiceLoudness, Type05RangeKind.Voice, false);
            }
        }
    }

    /// <summary>
    /// The per-source throttles. A noise inside its throttle is refused; an admitted one restarts its throttle, heard or
    /// not. A shotgun is throttled per shooter slot (one outside the slots has no throttle), a dropped item per item key
    /// among the last ItemEntries items, an explosion by the last admitted one's time and place; every other source is
    /// always admitted.
    /// </summary>
    internal sealed class Type05NoiseThrottle
    {
        private const int ItemEntries = 16;

        private readonly double[] _shotAt;
        private readonly ulong[] _itemKeys = new ulong[ItemEntries];
        private readonly double[] _itemAt = new double[ItemEntries];
        private double _explosionAt;
        private Type05Point _explosionPosition;

        /// <summary>The caller passes the game's player-slot count.</summary>
        public Type05NoiseThrottle(int slots)
        {
            _shotAt = new double[slots];
            Clear();
        }

        /// <summary>Whether the noise passes its source's throttle at rule time now; key is the dropped item's network object id, unused otherwise.</summary>
        public bool Admit(in Type05Noise noise, ulong key, double now)
        {
            switch (noise.Source)
            {
                case Type05NoiseSource.Shotgun:
                    return AdmitShot(noise.Slot, now);
                case Type05NoiseSource.DroppedItem:
                    return AdmitItem(key, now);
                case Type05NoiseSource.Explosion:
                    return AdmitExplosion(noise.Position, now);
                default:
                    return true;
            }
        }

        /// <summary>Forgets the slot's last gunshot.</summary>
        public void Forget(int slot)
        {
            if ((uint)slot < (uint)_shotAt.Length)
            {
                _shotAt[slot] = double.NegativeInfinity;
            }
        }

        /// <summary>Forgets every gunshot, dropped item and explosion.</summary>
        public void Clear()
        {
            Array.Fill(_shotAt, double.NegativeInfinity);
            Array.Clear(_itemKeys, 0, ItemEntries);
            Array.Fill(_itemAt, double.NegativeInfinity);
            _explosionAt = double.NegativeInfinity;
            _explosionPosition = default;
        }

        private bool AdmitShot(int slot, double now)
        {
            if ((uint)slot >= (uint)_shotAt.Length)
            {
                return true;
            }

            if (now < _shotAt[slot] + Type05SensesTuning.ShotgunRepeatSeconds)
            {
                return false;
            }

            _shotAt[slot] = now;
            return true;
        }

        // The item's own entry when it has one, else the oldest entry; an empty entry is older than any.
        private bool AdmitItem(ulong key, double now)
        {
            int entry = 0;
            for (int i = 0; i < ItemEntries; i++)
            {
                if (_itemKeys[i] == key)
                {
                    if (now < _itemAt[i] + Type05SensesTuning.DroppedItemRepeatSeconds)
                    {
                        return false;
                    }

                    entry = i;
                    break;
                }

                if (_itemAt[i] < _itemAt[entry])
                {
                    entry = i;
                }
            }

            _itemKeys[entry] = key;
            _itemAt[entry] = now;
            return true;
        }

        private bool AdmitExplosion(Type05Point position, double now)
        {
            float dx = position.X - _explosionPosition.X;
            float dy = position.Y - _explosionPosition.Y;
            float dz = position.Z - _explosionPosition.Z;
            float near = Type05BodyTuning.Metres(Type05SensesTuning.ExplosionRepeatUnits);
            if (now - _explosionAt < Type05SensesTuning.ExplosionRepeatSeconds && dx * dx + dy * dy + dz * dz < near * near)
            {
                return false;
            }

            _explosionAt = now;
            _explosionPosition = position;
            return true;
        }
    }

    /// <summary>A noise heard during the wake clip, kept for the first investigation after it.</summary>
    internal struct Type05PendingNoise
    {
        public bool Active;
        public Type05Noise Noise;

        /// <summary>The noise's unreduced range when it was heard.</summary>
        public float Range;

        /// <summary>The distance the noise was heard from.</summary>
        public float Distance;

        /// <summary>The wall line's result when the noise was heard; true when it was blocked.</summary>
        public bool Wall;

        /// <summary>
        /// Keeps the noise when none is kept, or when it is as loud as the kept one or louder; a quieter one is refused
        /// (false) and changes nothing.
        /// </summary>
        public static bool Offer(ref Type05PendingNoise pending, in Type05Noise noise, float range, float distance, bool wall)
        {
            if (pending.Active && noise.Loudness < pending.Noise.Loudness)
            {
                return false;
            }

            pending.Active = true;
            pending.Noise = noise;
            pending.Range = range;
            pending.Distance = distance;
            pending.Wall = wall;
            return true;
        }
    }
}
