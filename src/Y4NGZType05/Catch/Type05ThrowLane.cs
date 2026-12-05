using System;
using UnityEngine;

namespace Y4NGZType05
{
    /// <summary>
    /// One throw lane: where a held player leaves the hand along a yaw, how fast and how high, how far the flight gets
    /// clear and whether it comes down on a floor. Plan sweeps the player's capsule through the level: it frees an origin
    /// stuck in geometry (raised, else stepped back toward the robot), caps the lift under the ceiling, sizes the speed to
    /// the configured range over the fall at its end, samples the arc, and on a landing measures the walk left beyond it;
    /// a flight that would overshoot that walk is planned once more at the shorter range, and a second overshoot has no
    /// lane. A flight is full when the first plan lands where its travel ends.
    /// </summary>
    internal struct Type05ThrowLane
    {
        // An origin inside geometry rises by these heights in turn (2, 4, 8 and 16 u); the first clear one settles back
        // down onto a floor and stands half a unit above it.
        private static readonly float[] UnstickRaises = { 0.0508f, 0.1016f, 0.2032f, 0.4064f };
        private const float SettleClearance = 0.0127f;

        // A floor within StepProbe (16 u) above or below the origin lifts it to StepClearance (2 u) over that floor.
        private const float StepProbe = 0.4064f;
        private const float StepClearance = 0.0508f;

        // The walk beyond a landing is swept this far (2 u) above it.
        private const float EscapeRise = 0.0508f;

        /// <summary>The root the player flies from.</summary>
        public Vector3 Origin;

        /// <summary>The horizontal speed in m/s.</summary>
        public float Speed;

        /// <summary>The upward speed in m/s, capped under the ceiling.</summary>
        public float Lift;

        /// <summary>How far along the yaw the flight gets clear, in metres.</summary>
        public float Distance;

        /// <summary>The flight comes down on a floor.</summary>
        public bool Landing;

        /// <summary>Plan found a lane.</summary>
        public bool Planned;

        /// <summary>The first plan's flight lands where its travel ends: no wall or overshoot cuts it short.</summary>
        public bool Full;

        /// <summary>
        /// The lane of a player held at root by a robot standing at axis, thrown along yaw (degrees) at the configured
        /// range, speed cap and lift. Without a clear origin there is no lane.
        /// </summary>
        public static Type05ThrowLane Plan(Vector3 root, Vector3 axis, float yaw, in Type05PlayerCapsule capsule, float range, float speedCap,
            float lift)
        {
            Type05ThrowLane lane = default;
            lane.Origin = root;
            if (!Unstick(ref lane.Origin, capsule) && !StepInward(ref lane.Origin, axis, capsule))
                return lane;

            StepUp(ref lane.Origin, capsule);
            Vector3 origin = lane.Origin;
            float radians = yaw * Mathf.Deg2Rad;
            Vector3 direction = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians));
            if (capsule.Cast(origin, Vector3.up, Type05CatchTuning.HeadroomMetres, out RaycastHit overhead))
                lift = Type05ThrowRules.CapLift(lift, overhead.distance);

            float limit = range;
            for (int pass = 0; pass < 2; pass++)
            {
                float airtime = Type05ThrowRules.Airtime(lift, Fall(origin, direction, limit, capsule));
                float speed = Type05ThrowRules.LaunchSpeed(limit, airtime, speedCap);
                float travel = Type05ThrowRules.Travel(speed, airtime);
                float distance = Simulate(origin, direction, speed, lift, capsule, out bool landing, out Vector3 landingRoot);
                float escape = 0f;
                if (landing)
                {
                    escape = capsule.Cast(landingRoot + Vector3.up * EscapeRise, direction, Type05CatchTuning.EscapeProbeMetres, out RaycastHit walk)
                        ? walk.distance
                        : Type05CatchTuning.EscapeProbeMetres;
                    float available = Type05ThrowRules.AvailableRange(distance, escape);
                    if (Type05ThrowRules.Overshoots(travel, available))
                    {
                        if (pass == 0)
                        {
                            limit = Math.Min(range, available);
                            continue;
                        }

                        return lane;
                    }
                }

                lane.Speed = speed;
                lane.Lift = lift;
                lane.Distance = distance;
                lane.Landing = landing;
                lane.Planned = true;
                lane.Full = pass == 0 && Type05ThrowRules.FullFlight(landing, distance, travel);
                return lane;
            }

            return lane;
        }

        // An origin inside geometry rises by each raise in turn; the first clear one settles back down onto a floor, and
        // without one there the origin is stuck.
        private static bool Unstick(ref Vector3 origin, in Type05PlayerCapsule capsule)
        {
            if (!capsule.Blocked(origin))
                return true;

            for (int i = 0; i < UnstickRaises.Length; i++)
            {
                float raise = UnstickRaises[i];
                Vector3 raised = origin + Vector3.up * raise;
                if (capsule.Blocked(raised))
                    continue;

                if (!capsule.Cast(raised, Vector3.down, raise, out RaycastHit down) || down.normal.y <= Type05CatchTuning.FloorNormalY)
                    return false;

                origin = raised + Vector3.up * (SettleClearance - down.distance);
                return true;
            }

            return false;
        }

        // An origin the raises left inside geometry steps back toward the robot's axis at its own height, InwardStepMetres
        // at a time within InwardReach; the first clear one is the origin, and without one the origin is stuck.
        private static bool StepInward(ref Vector3 origin, Vector3 axis, in Type05PlayerCapsule capsule)
        {
            Vector3 toAxis = new Vector3(axis.x - origin.x, 0f, axis.z - origin.z);
            float distance = toAxis.magnitude;
            float reach = Type05ThrowRules.InwardReach(distance, Plugin.RobotAgentRadius);
            int steps = Type05ThrowRules.InwardSteps(reach);
            for (int i = 1; i <= steps; i++)
            {
                Vector3 stepped = origin + toAxis * (Type05ThrowRules.InwardOffset(i, reach) / distance);
                if (!capsule.Blocked(stepped))
                {
                    origin = stepped;
                    return true;
                }
            }

            return false;
        }

        // A floor just under or around the origin lifts the origin over it, when the lifted capsule is clear.
        private static void StepUp(ref Vector3 origin, in Type05PlayerCapsule capsule)
        {
            Vector3 top = origin + Vector3.up * StepProbe;
            if (capsule.Blocked(top) || !capsule.Cast(top, Vector3.down, 2f * StepProbe, out RaycastHit floor)
                || floor.normal.y <= Type05CatchTuning.FloorNormalY)
                return;

            float floorRoot = top.y - floor.distance;
            if (origin.y >= floorRoot + StepClearance)
                return;

            Vector3 lifted = new Vector3(origin.x, floorRoot + StepClearance, origin.z);
            if (!capsule.Blocked(lifted))
                origin = lifted;
        }

        // How far below the origin the floor at the aimed range lies; 0 without a floor there.
        private static float Fall(Vector3 origin, Vector3 direction, float range, in Type05PlayerCapsule capsule)
        {
            Vector3 top = origin + direction * range + Vector3.up * Type05CatchTuning.LandingProbeRiseMetres;
            if (capsule.Blocked(top)
                || !capsule.Cast(top, Vector3.down, Type05CatchTuning.LandingProbeRiseMetres + Type05CatchTuning.LandingProbeDepthMetres,
                    out RaycastHit floor)
                || floor.normal.y <= Type05CatchTuning.FloorNormalY)
                return 0f;

            return Math.Max(0f, origin.y - (top.y - floor.distance));
        }

        // The arc sampled every SampleIntervalSeconds with the capsule swept between samples: the clear distance along
        // the yaw where it stops, and a landing where it meets a floor after LandingMinSeconds.
        private static float Simulate(Vector3 origin, Vector3 direction, float speed, float lift, in Type05PlayerCapsule capsule,
            out bool landing, out Vector3 landingRoot)
        {
            landing = false;
            landingRoot = origin;
            float duration = Type05ThrowRules.SimDuration(lift);
            int count = Type05ThrowRules.SampleCount(duration);
            float g = Type05CatchTuning.Gravity;
            Vector3 previous = origin;
            float distance = 0f;
            for (int i = 1; i <= count; i++)
            {
                float t = duration * i / count;
                Vector3 position = origin + direction * (speed * t) + Vector3.up * (lift * t - 0.5f * g * t * t);
                if (capsule.Sweep(previous, position, out RaycastHit hit))
                {
                    Vector3 reached = previous + (position - previous).normalized * hit.distance;
                    distance = Math.Max(0f, Vector3.Dot(reached - origin, direction));
                    if (hit.normal.y > Type05CatchTuning.FloorNormalY && t > Type05CatchTuning.LandingMinSeconds)
                    {
                        landing = true;
                        landingRoot = reached;
                    }

                    return distance;
                }

                distance = Math.Max(0f, Vector3.Dot(position - origin, direction));
                previous = position;
            }

            return distance;
        }
    }
}
