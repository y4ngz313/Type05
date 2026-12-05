using System;

namespace Y4NGZType05
{
    /// <summary>A world position in metres, Y up.</summary>
    internal readonly struct Type05Point
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;

        public Type05Point(float x, float y, float z)
        {
            X = x;
            Y = y;
            Z = z;
        }

        /// <summary>The straight distance between two points.</summary>
        public static float Distance(Type05Point a, Type05Point b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float dz = b.Z - a.Z;
            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>The distance between two points seen from above.</summary>
        public static float PlanarDistance(Type05Point a, Type05Point b)
        {
            float dx = b.X - a.X;
            float dz = b.Z - a.Z;
            return MathF.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>The point t of the way from a to b; t is not clamped.</summary>
        public static Type05Point Lerp(Type05Point a, Type05Point b, float t)
        {
            return new Type05Point(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.Z + (b.Z - a.Z) * t);
        }

        /// <summary>The angle in degrees, 0 to 180, between two flat directions (x, z); 0 when either has no length.</summary>
        public static float PlanarAngle(float ax, float az, float bx, float bz)
        {
            float cross = ax * bz - az * bx;
            float dot = ax * bx + az * bz;
            return MathF.Atan2(MathF.Abs(cross), dot) * (180f / MathF.PI);
        }
    }
}
