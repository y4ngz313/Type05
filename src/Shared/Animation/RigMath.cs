using System;

namespace Y4NGZMonsters.Shared.Animation
{
    /// <summary>A point or direction for pose arithmetic. No Unity types, so a regression can run a whole pose.</summary>
    internal readonly struct Vec3
    {
        internal readonly float X, Y, Z;

        internal Vec3(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal float Length => MathF.Sqrt(Dot(this, this));

        internal bool IsFinite => float.IsFinite(X) && float.IsFinite(Y) && float.IsFinite(Z);

        /// <summary>Length 1, or zero for a vector with no direction.</summary>
        internal Vec3 Unit
        {
            get
            {
                float length = Length;
                return length > 1e-9f ? this * (1f / length) : default;
            }
        }

        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator -(Vec3 a) => new Vec3(-a.X, -a.Y, -a.Z);
        public static Vec3 operator *(Vec3 a, float k) => new Vec3(a.X * k, a.Y * k, a.Z * k);

        internal static float Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        internal static Vec3 Cross(Vec3 a, Vec3 b)
            => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        internal static Vec3 Lerp(Vec3 a, Vec3 b, float t) => a + (b - a) * t;

        /// <summary>The part of this vector at right angles to a unit axis.</summary>
        internal Vec3 Across(Vec3 unitAxis) => this - unitAxis * Dot(this, unitAxis);

        public override string ToString() => FormattableString.Invariant($"({X:F3}, {Y:F3}, {Z:F3})");
    }

    /// <summary>A rotation as its three unit columns.</summary>
    internal readonly struct Rot3
    {
        internal readonly Vec3 X, Y, Z;

        internal Rot3(Vec3 x, Vec3 y, Vec3 z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        internal static readonly Rot3 Identity = new Rot3(new Vec3(1f, 0f, 0f), new Vec3(0f, 1f, 0f), new Vec3(0f, 0f, 1f));

        internal Rot3 Inverse => new Rot3(new Vec3(X.X, Y.X, Z.X), new Vec3(X.Y, Y.Y, Z.Y), new Vec3(X.Z, Y.Z, Z.Z));

        public static Vec3 operator *(Rot3 r, Vec3 v) => r.X * v.X + r.Y * v.Y + r.Z * v.Z;
        public static Rot3 operator *(Rot3 a, Rot3 b) => new Rot3(a * b.X, a * b.Y, a * b.Z);

        /// <summary>Right-handed turn about an axis.</summary>
        internal static Rot3 About(Vec3 axis, float radians)
        {
            Vec3 a = axis.Unit;
            float s = MathF.Sin(radians), c = MathF.Cos(radians), k = 1f - c;
            return new Rot3(
                new Vec3(c + a.X * a.X * k, a.Z * s + a.X * a.Y * k, -a.Y * s + a.X * a.Z * k),
                new Vec3(-a.Z * s + a.X * a.Y * k, c + a.Y * a.Y * k, a.X * s + a.Y * a.Z * k),
                new Vec3(a.Y * s + a.X * a.Z * k, -a.X * s + a.Y * a.Z * k, c + a.Z * a.Z * k));
        }

        /// <summary>X along <paramref name="x"/>, Y as near <paramref name="y"/> as that leaves it.</summary>
        internal static Rot3 Frame(Vec3 x, Vec3 y)
        {
            Vec3 ux = x.Unit;
            Vec3 uy = y.Across(ux).Unit;
            return new Rot3(ux, uy, Vec3.Cross(ux, uy));
        }

        /// <summary>The shortest turn from one rotation to another, taken <paramref name="t"/> of the way.</summary>
        internal static Rot3 Slerp(Rot3 from, Rot3 to, float t)
        {
            if (t <= 0f)
                return from;
            if (t >= 1f)
                return to;
            (from.Inverse * to).ToQuaternion(out float x, out float y, out float z, out float w);
            Vec3 axis = new Vec3(x, y, z);
            float half = MathF.Atan2(axis.Length, w);
            return half < 1e-6f ? from : from * About(axis, 2f * half * t);
        }

        /// <summary>The same rotation as a unit quaternion with w at or above zero.</summary>
        internal void ToQuaternion(out float x, out float y, out float z, out float w)
        {
            float trace = X.X + Y.Y + Z.Z;
            if (trace > 0f)
            {
                float s = MathF.Sqrt(trace + 1f) * 2f;
                w = 0.25f * s;
                x = (Y.Z - Z.Y) / s;
                y = (Z.X - X.Z) / s;
                z = (X.Y - Y.X) / s;
            }
            else if (X.X > Y.Y && X.X > Z.Z)
            {
                float s = MathF.Sqrt(1f + X.X - Y.Y - Z.Z) * 2f;
                w = (Y.Z - Z.Y) / s;
                x = 0.25f * s;
                y = (Y.X + X.Y) / s;
                z = (Z.X + X.Z) / s;
            }
            else if (Y.Y > Z.Z)
            {
                float s = MathF.Sqrt(1f + Y.Y - X.X - Z.Z) * 2f;
                w = (Z.X - X.Z) / s;
                x = (Y.X + X.Y) / s;
                y = 0.25f * s;
                z = (Z.Y + Y.Z) / s;
            }
            else
            {
                float s = MathF.Sqrt(1f + Z.Z - X.X - Y.Y) * 2f;
                w = (X.Y - Y.X) / s;
                x = (Z.X + X.Z) / s;
                y = (Z.Y + Y.Z) / s;
                z = 0.25f * s;
            }

            float sign = w < 0f ? -1f : 1f;
            float scale = sign / MathF.Sqrt(x * x + y * y + z * z + w * w);
            x *= scale;
            y *= scale;
            z *= scale;
            w *= scale;
        }
    }
}
