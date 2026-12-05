using System;

namespace Y4NGZType05
{
    /// <summary>At most one log line per key per interval: a key's first Allow is true, then true again once the interval passed since its last true.</summary>
    internal sealed class Type05LineGate
    {
        private readonly double[] _allowedAt;
        private readonly double _seconds;

        public Type05LineGate(int keys, double seconds)
        {
            _allowedAt = new double[keys];
            _seconds = seconds;
            Clear();
        }

        public bool Allow(int key, double now)
        {
            if (now < _allowedAt[key] + _seconds)
            {
                return false;
            }

            _allowedAt[key] = now;
            return true;
        }

        public void Clear()
        {
            Array.Fill(_allowedAt, double.NegativeInfinity);
        }
    }

    /// <summary>
    /// One robot's hearing memory on the host, from its first heard noise to its despawn: the throttles, the voice gate,
    /// the noise kept through the wake, the log line gates and the noises waiting for the robot's next update.
    /// </summary>
    internal sealed class Type05HearingState
    {
        public const int QueueCapacity = 32;

        private const double NoiseLineSeconds = 1.0;
        private const double VoiceLineSeconds = 5.0;

        private static readonly int SourceCount = Enum.GetValues(typeof(Type05NoiseSource)).Length;
        private static readonly int VerdictCount = Enum.GetValues(typeof(Type05VoiceVerdict)).Length;

        /// <summary>The noise heard during the wake clip; a field, so callers pass it by ref.</summary>
        public Type05PendingNoise Pending;

        private readonly Type05Noise[] _queue = new Type05Noise[QueueCapacity];
        private int _head;
        private int _count;

        /// <summary>The caller passes the game's player-slot count.</summary>
        public Type05HearingState(int slots)
        {
            Slots = slots;
            Throttle = new Type05NoiseThrottle(slots);
            Voice = new Type05VoiceGate(slots);
            NoiseLines = new Type05LineGate(SourceCount * (slots + 1), NoiseLineSeconds);
            VoiceLines = new Type05LineGate(VerdictCount * (slots + 1), VoiceLineSeconds);
        }

        public int Slots { get; }

        public Type05NoiseThrottle Throttle { get; }

        public Type05VoiceGate Voice { get; }

        /// <summary>One noise line per source and slot per second.</summary>
        public Type05LineGate NoiseLines { get; }

        /// <summary>One voice refusal line per verdict and slot per five seconds.</summary>
        public Type05LineGate VoiceLines { get; }

        /// <summary>The NoiseLines key of a source and slot; every slot outside the slots shares one key per source.</summary>
        public int NoiseLineKey(Type05NoiseSource source, int slot) => (int)source * (Slots + 1) + LineSlot(slot);

        /// <summary>The VoiceLines key of a verdict and slot; every slot outside the slots shares one key per verdict.</summary>
        public int VoiceLineKey(Type05VoiceVerdict verdict, int slot) => (int)verdict * (Slots + 1) + LineSlot(slot);

        /// <summary>Queues a noise for the robot's next update; false, and nothing changes, when the queue is full.</summary>
        public bool Enqueue(in Type05Noise noise)
        {
            if (_count == QueueCapacity)
            {
                return false;
            }

            _queue[(_head + _count) % QueueCapacity] = noise;
            _count++;
            return true;
        }

        /// <summary>Takes the oldest queued noise; false when none is queued.</summary>
        public bool TryDequeue(out Type05Noise noise)
        {
            if (_count == 0)
            {
                noise = default;
                return false;
            }

            noise = _queue[_head];
            _head = (_head + 1) % QueueCapacity;
            _count--;
            return true;
        }

        /// <summary>Forgets a slot's player: its last gunshot and its voice pulses.</summary>
        public void Forget(int slot)
        {
            Throttle.Forget(slot);
            Voice.Forget(slot);
        }

        /// <summary>Forgets everything: the throttles, the voice gate, the pending noise, the line gates and the queue.</summary>
        public void Clear()
        {
            Throttle.Clear();
            Voice.Clear();
            Pending = default;
            NoiseLines.Clear();
            VoiceLines.Clear();
            _head = 0;
            _count = 0;
        }

        private int LineSlot(int slot) => (uint)slot < (uint)Slots ? slot : Slots;
    }
}
