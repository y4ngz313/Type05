using System;

namespace Y4NGZType05
{
    /// <summary>
    /// What a dormant body shows: Sleep (never taken, or rested to sleep), Active (the mind stands in it), Resting (the
    /// power-down plays back to sleep), Shutdown (the repair shutdown plays and holds while the body is offline) or
    /// Destroyed (the fall plays and the body is gone for good).
    /// </summary>
    internal enum Type05BodyMode : byte
    {
        Sleep = 0,
        Active = 1,
        Resting = 2,
        Shutdown = 3,
        Destroyed = 4,
    }

    /// <summary>The part of one dormant body every machine needs; the network wrapper serializes every field in this order.</summary>
    internal struct Type05BodyState : IEquatable<Type05BodyState>
    {
        public Type05BodyMode Mode;

        // The transfer that wrote this state; 0 before any.
        public int Generation;

        // Where a retired body stands, when it was moved off its first spot: the pose in metres and yaw in degrees.
        public bool HasPose;
        public float X;
        public float Y;
        public float Z;
        public float Yaw;

        // The server time (the clip clock) the mode's clip started at.
        public double ClipStart;

        // The chest plate's integrity in the units of Type05State.PlateHealth; the plate shows while it is above 0.
        public float Plate;

        // The coat level, 0 to Type05BloodTuning.MaxLevel.
        public byte BloodLevel;

        public static Type05BodyState Initial => new Type05BodyState
        {
            Mode = Type05BodyMode.Sleep,
            Generation = 0,
            HasPose = false,
            X = 0f,
            Y = 0f,
            Z = 0f,
            Yaw = 0f,
            ClipStart = 0,
            Plate = Type05DamageTuning.DefaultPlateHealth,
            BloodLevel = 0,
        };

        public readonly bool Equals(Type05BodyState other) => Mode == other.Mode
            && Generation == other.Generation
            && HasPose == other.HasPose
            && X.Equals(other.X)
            && Y.Equals(other.Y)
            && Z.Equals(other.Z)
            && Yaw.Equals(other.Yaw)
            && ClipStart.Equals(other.ClipStart)
            && Plate.Equals(other.Plate)
            && BloodLevel == other.BloodLevel;

        public override readonly bool Equals(object obj) => obj is Type05BodyState other && Equals(other);

        public override readonly int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(Mode);
            hash.Add(Generation);
            hash.Add(HasPose);
            hash.Add(X);
            hash.Add(Y);
            hash.Add(Z);
            hash.Add(Yaw);
            hash.Add(ClipStart);
            hash.Add(Plate);
            hash.Add(BloodLevel);
            return hash.ToHashCode();
        }
    }
}
