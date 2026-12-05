using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>A sound a clip fires at Time seconds into the clip.</summary>
    internal readonly struct Type05ClipSoundEvent
    {
        public readonly float Time;
        public readonly int Cue;
        public readonly float Volume;
        public readonly float Pitch;
        public readonly Type05FootSide Side;

        public Type05ClipSoundEvent(float time, int cue, float volume, float pitch, Type05FootSide side)
        {
            Time = time;
            Cue = cue;
            Volume = volume;
            Pitch = pitch;
            Side = side;
        }
    }

    /// <summary>An event the cursor crossed: its index, the cycle it fired in, and its unwrapped progress in clip seconds.</summary>
    internal readonly struct Type05ClipCrossing
    {
        public readonly int Event;
        public readonly int Cycle;
        public readonly double Progress;

        public Type05ClipCrossing(int eventIndex, int cycle, double progress)
        {
            Event = eventIndex;
            Cycle = cycle;
            Progress = progress;
        }
    }

    /// <summary>
    /// Which playing of which audio clip the state shows: the phase, the audio clip and the time it started. A rewrite of
    /// the look or the walk anchor keeps it; the dormant phase has the None key.
    /// </summary>
    internal readonly struct Type05ClipKey : IEquatable<Type05ClipKey>
    {
        public readonly Type05Phase Phase;
        public readonly Type05Clip Clip;
        public readonly double Start;

        public Type05ClipKey(Type05Phase phase, Type05Clip clip, double start)
        {
            Phase = phase;
            Clip = clip;
            Start = start;
        }

        public bool IsNone => Phase == Type05Phase.Dormant;

        /// <summary>
        /// Waking plays the wake clip and Idle the idle clip; Walking, Turning, Working, Hurt, Shutdown, Dying, Attacking
        /// and Inspecting play the state's clip; Dormant, Dead and Welding have none: the door work plays its weld cue on
        /// its own clock, so the unweld clip's table event never fires.
        /// </summary>
        public static Type05ClipKey Of(in Type05State state)
        {
            switch (state.Phase)
            {
                case Type05Phase.Waking:
                    return new Type05ClipKey(state.Phase, Type05Clip.Wake, state.ClipStartTime);
                case Type05Phase.Idle:
                    return new Type05ClipKey(state.Phase, Type05Clip.Idle, state.ClipStartTime);
                case Type05Phase.Walking:
                case Type05Phase.Turning:
                case Type05Phase.Working:
                case Type05Phase.Hurt:
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                case Type05Phase.Attacking:
                case Type05Phase.Inspecting:
                    return new Type05ClipKey(state.Phase, (Type05Clip)state.Clip, state.ClipStartTime);
                case Type05Phase.Welding:
                default:
                    return default;
            }
        }

        public bool Equals(Type05ClipKey other) => Phase == other.Phase && Clip == other.Clip && Start.Equals(other.Start);

        public override bool Equals(object obj) => obj is Type05ClipKey other && Equals(other);

        public override int GetHashCode() => ((int)Phase * 397 ^ (int)Clip) * 397 ^ Start.GetHashCode();

        public static bool operator ==(Type05ClipKey a, Type05ClipKey b) => a.Equals(b);

        public static bool operator !=(Type05ClipKey a, Type05ClipKey b) => !a.Equals(b);
    }

    internal static class Type05ClipAudio
    {
        /// <summary>Idle and Walking loop their clip; the other phases hold the clip's last frame.</summary>
        public static bool Loops(Type05Phase phase) => phase == Type05Phase.Idle || phase == Type05Phase.Walking;
    }

    /// <summary>
    /// Walks the sound events of one clip playing as its progress, in clip seconds, advances: each event fires once when the
    /// progress passes its time. A fresh cursor includes the progress it began at; a looping clip crosses every cycle the
    /// advance spans; a clip that holds its last frame never replays.
    /// </summary>
    internal sealed class Type05ClipAudioCursor
    {
        private Type05ClipSoundEvent[] _events;
        private float _length;
        private bool _loops;
        private bool _fresh;
        private double _progress;

        public bool Active { get; private set; }

        public Type05ClipKey Key { get; private set; }

        /// <summary>The progress, in clip seconds, the cursor has reached.</summary>
        public double Progress => _progress;

        /// <summary>Starts walking events of a clip length seconds long at startProgress; a None key clears the cursor.</summary>
        public void Begin(Type05ClipKey key, Type05ClipSoundEvent[] events, float length, bool loops, double startProgress)
        {
            if (key.IsNone)
            {
                Clear();
                return;
            }

            Key = key;
            _events = events;
            _length = length;
            _loops = loops;
            _progress = startProgress;
            _fresh = true;
            Active = true;
        }

        public void Clear()
        {
            Active = false;
            Key = default;
            _events = null;
        }

        public Type05ClipSoundEvent Event(int index) => _events[index];

        /// <summary>
        /// Appends the events crossed on the way to progress to, in chronological order. A clip that holds its last frame
        /// clamps to its length; a progress at or behind the current one crosses nothing.
        /// </summary>
        public void Advance(double to, List<Type05ClipCrossing> crossings)
        {
            if (!Active || _length <= 0f)
            {
                return;
            }

            if (!_loops && to > _length)
            {
                to = _length;
            }

            if (!(to >= _progress))
            {
                return;
            }

            long firstCycle = _loops ? (long)Math.Floor(_progress / _length) : 0;
            long lastCycle = _loops ? (long)Math.Floor(to / _length) : 0;
            for (long cycle = firstCycle; cycle <= lastCycle; cycle++)
            {
                for (int i = 0; i < _events.Length; i++)
                {
                    double at = cycle * (double)_length + _events[i].Time;
                    if ((_fresh ? at >= _progress : at > _progress) && at <= to)
                    {
                        crossings.Add(new Type05ClipCrossing(i, (int)cycle, at));
                    }
                }
            }

            _progress = to;
            _fresh = false;
        }
    }
}
