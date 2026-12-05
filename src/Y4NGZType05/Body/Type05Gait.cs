using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>The walking speed: slower into corners, while the heading is off and near the stop. Metres and m/s.</summary>
    internal static class Type05Gait
    {
        /// <summary>The flat angle between the legs robot to near and near to far; 0 when either leg is shorter than CornerMinLegUnits.</summary>
        public static float CornerAngle(Type05Point robot, Type05Point near, Type05Point far)
        {
            float minLeg = Type05BodyTuning.Metres(Type05BodyTuning.CornerMinLegUnits);
            if (Type05Point.PlanarDistance(robot, near) < minLeg || Type05Point.PlanarDistance(near, far) < minLeg)
            {
                return 0f;
            }

            return Type05Point.PlanarAngle(near.X - robot.X, near.Z - robot.Z, far.X - near.X, far.Z - near.Z);
        }

        /// <summary>1 on a straight path, falling linearly to CornerFloor at a corner of half CornerAngleDivisor and beyond.</summary>
        public static float CornerFactor(float angleDeg)
        {
            return Math.Clamp(1f - angleDeg / Type05BodyTuning.CornerAngleDivisor, Type05BodyTuning.CornerFloor, 1f);
        }

        /// <summary>How far along the path the far corner sample lies at this speed.</summary>
        public static float FarSample(float speed)
        {
            return Math.Clamp(
                speed * Type05BodyTuning.CornerFarSeconds,
                Type05BodyTuning.Metres(Type05BodyTuning.CornerFarMinUnits),
                Type05BodyTuning.Metres(Type05BodyTuning.CornerFarMaxUnits));
        }

        /// <summary>The point distance along the polyline from path[0], clamped to its ends; the origin for an empty path.</summary>
        public static Type05Point PointAlong(IReadOnlyList<Type05Point> path, float distance)
        {
            if (path.Count == 0)
            {
                return default;
            }

            float left = distance;
            for (int i = 1; i < path.Count; i++)
            {
                float leg = Type05Point.Distance(path[i - 1], path[i]);
                if (left <= leg)
                {
                    return leg > 0f ? Type05Point.Lerp(path[i - 1], path[i], Math.Max(0f, left) / leg) : path[i - 1];
                }

                left -= leg;
            }

            return path[path.Count - 1];
        }

        /// <summary>1 facing the path, falling linearly with the heading error to HeadingFloor.</summary>
        public static float HeadingFactor(float errorDeg)
        {
            return Math.Clamp(1f - Math.Abs(errorDeg) / Type05BodyTuning.HeadingDivisor, Type05BodyTuning.HeadingFloor, 1f);
        }

        /// <summary>Speed capped at max(ArrivalMinSpeedUnits, remaining x ArrivalSlowRate) inside ArrivalSlowUnits of the stop; unchanged further out.</summary>
        public static float ArrivalCap(float remaining, float speed)
        {
            if (remaining >= Type05BodyTuning.Metres(Type05BodyTuning.ArrivalSlowUnits))
            {
                return speed;
            }

            float cap = Math.Max(Type05BodyTuning.Metres(Type05BodyTuning.ArrivalMinSpeedUnits), remaining * Type05BodyTuning.ArrivalSlowRate);
            return Math.Min(speed, cap);
        }

        /// <summary>The agent speed: the walk speed scaled by the corner and heading factors, under the arrival cap.</summary>
        public static float TargetSpeed(float walkSpeed, float corner, float heading, float remaining)
        {
            return Math.Min(walkSpeed * corner * heading, ArrivalCap(remaining, walkSpeed));
        }

        /// <summary>The seconds a leg of this straight distance may take before its stop is skipped.</summary>
        public static float ApproachDeadline(float distance, float walkSpeed)
        {
            float speed = Math.Max(Type05BodyTuning.Metres(Type05BodyTuning.DeadlineMinSpeedUnits), walkSpeed);
            return Math.Clamp(
                Type05BodyTuning.DeadlineDistanceFactor * distance / speed + Type05BodyTuning.DeadlineExtraSeconds,
                Type05BodyTuning.DeadlineMinSeconds,
                Type05BodyTuning.DeadlineMaxSeconds);
        }
    }
}
