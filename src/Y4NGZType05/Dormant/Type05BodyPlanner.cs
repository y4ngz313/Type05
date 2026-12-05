using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    internal enum Type05PlacementRule : byte
    {
        BackToWall = 0,
        FreeStanding = 1,
    }

    /// <summary>A place for one body. Room is an opaque id the spot source gives each room.</summary>
    internal readonly struct Type05Spot
    {
        public readonly float X;
        public readonly float Y;
        public readonly float Z;
        public readonly float Yaw;
        public readonly int Room;

        public Type05Spot(float x, float y, float z, float yaw, int room)
        {
            X = x;
            Y = y;
            Z = z;
            Yaw = yaw;
            Room = room;
        }
    }

    internal interface IType05SpotSource
    {
        /// <summary>Finds a spot that follows the rule and lies in none of the excluded rooms.</summary>
        bool TryFindSpot(Type05PlacementRule rule, IReadOnlyCollection<int> excludedRooms, out Type05Spot spot);
    }

    internal readonly struct Type05PlannedBody
    {
        public readonly Type05Spot Spot;
        public readonly Type05PlacementRule Rule;

        public Type05PlannedBody(Type05Spot spot, Type05PlacementRule rule)
        {
            Spot = spot;
            Rule = rule;
        }
    }

    /// <summary>Places dormant bodies one per room, each by a randomly chosen rule with the other as fallback.</summary>
    internal static class Type05BodyPlanner
    {
        /// <summary>
        /// Fills result with up to count bodies. When neither rule finds a spot the plan ends with the
        /// bodies it has.
        /// </summary>
        public static void Plan(int count, Random random, IType05SpotSource spots, List<Type05PlannedBody> result)
        {
            result.Clear();
            if (count <= 0)
            {
                return;
            }

            List<int> usedRooms = new List<int>();
            for (int i = 0; i < count; i++)
            {
                Type05PlacementRule first = random.Next(2) == 0
                    ? Type05PlacementRule.BackToWall
                    : Type05PlacementRule.FreeStanding;
                Type05PlacementRule rule = first;
                Type05Spot spot;
                if (!spots.TryFindSpot(rule, usedRooms, out spot))
                {
                    rule = first == Type05PlacementRule.BackToWall
                        ? Type05PlacementRule.FreeStanding
                        : Type05PlacementRule.BackToWall;
                    if (!spots.TryFindSpot(rule, usedRooms, out spot))
                    {
                        return;
                    }
                }

                result.Add(new Type05PlannedBody(spot, rule));
                usedRooms.Add(spot.Room);
            }
        }
    }
}
