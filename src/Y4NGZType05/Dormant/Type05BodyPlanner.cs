using System;
using System.Collections;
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
        /// <summary>
        /// Looks for a spot that follows the rule and lies in none of the excluded rooms, in as many steps as it
        /// takes. Answers through found, at most once, before its last step; no answer means no spot.
        /// </summary>
        IEnumerator FindSpot(Type05PlacementRule rule, IReadOnlyCollection<int> excludedRooms, Action<Type05Spot> found);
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
        /// Fills result with up to count bodies, one step of the search per move. When neither rule finds a spot the
        /// plan ends with the bodies it has.
        /// </summary>
        public static IEnumerator Plan(int count, Random random, IType05SpotSource spots, List<Type05PlannedBody> result)
        {
            result.Clear();
            List<int> usedRooms = new List<int>();
            Type05Spot? spot = null;
            Action<Type05Spot> found = answer => spot = answer;
            for (int i = 0; i < count; i++)
            {
                Type05PlacementRule first = random.Next(2) == 0
                    ? Type05PlacementRule.BackToWall
                    : Type05PlacementRule.FreeStanding;
                Type05PlacementRule other = first == Type05PlacementRule.BackToWall
                    ? Type05PlacementRule.FreeStanding
                    : Type05PlacementRule.BackToWall;
                Type05PlacementRule rule = first;
                spot = null;
                for (int ask = 0; ask < 2 && !spot.HasValue; ask++)
                {
                    rule = ask == 0 ? first : other;
                    IEnumerator search = spots.FindSpot(rule, usedRooms, found);
                    try
                    {
                        while (search.MoveNext())
                            yield return null;
                    }
                    finally
                    {
                        (search as IDisposable)?.Dispose();
                    }
                }

                if (!spot.HasValue)
                    yield break;

                result.Add(new Type05PlannedBody(spot.Value, rule));
                usedRooms.Add(spot.Value.Room);
            }
        }
    }
}
