using System;

namespace Y4NGZType05
{
    /// <summary>
    /// Which rooms a door can seal: it maps each door group to the doorway it stands in, then classifies every tile by
    /// its exits. A doorway and the doorway of the next tile it joins are one pair, and a pair counts once. A room is
    /// one tile; a tile is sealable when it has exactly one connected doorway and that doorway holds exactly one door
    /// group. It reads no world; the caller passes positions and indexes in.
    /// </summary>
    internal static class Type05DoorRooms
    {
        /// <summary>doorwayGroup: no door group stands at the doorway, so it is open.</summary>
        public const int Doorless = -1;

        /// <summary>doorwayGroup or groupDoorway: more than one door group or doorway pair claims the match.</summary>
        public const int Ambiguous = -2;

        /// <summary>doorwayGroup: a door group stands at the doorway's footprint at the wrong height and matches no pair.</summary>
        public const int Unmapped = -3;

        /// <summary>groupDoorway: the group matches no doorway pair.</summary>
        public const int NoDoorway = -1;

        public const string OneExit = "one-exit";
        public const string NoExit = "no-exit";
        public const string Exits = "exits";
        public const string DoorlessExit = "doorless-exit";
        public const string UnmappedExit = "unmapped-exit";
        public const string AmbiguousExit = "ambiguous-exit";
        public const string DisconnectedExit = "disconnected-exit";

        /// <summary>
        /// Maps each door group to the doorway pair it stands in and each connected pair to its group. A group matches a
        /// pair when it lies within DoorwayMatchHorizontal flat and DoorwayMatchVertical high of either doorway of the
        /// pair (inclusive). doorwayPeer is the index of the doorway a doorway joins, mutual, or -1 for one that joins
        /// none; such a doorway is in no pair. groupDoorway[g] is the lower doorway index of the one pair group g
        /// matches, NoDoorway when it matches none, Ambiguous when it matches two or more pairs or shares its one pair
        /// with another group. doorwayGroup[d], the same for both doorways of a pair, is the one group at the pair,
        /// Ambiguous when two or more match it or its one group is itself ambiguous, Unmapped when none matches but a
        /// group that matches no pair stands at its footprint at the wrong height, else Doorless; a doorway in no pair is Doorless.
        /// </summary>
        public static void MapGroups(Type05Point[] groupPos, int groupCount, Type05Point[] doorwayPos, int[] doorwayPeer, int doorwayCount,
            int[] doorwayGroup, int[] groupDoorway)
        {
            for (int d = 0; d < doorwayCount; d++)
                doorwayGroup[d] = Doorless;

            for (int g = 0; g < groupCount; g++)
            {
                int pairs = 0;
                int pair = NoDoorway;
                for (int d = 0; d < doorwayCount; d++)
                {
                    if (IsHead(d, doorwayPeer) && Matches(groupPos[g], doorwayPos, d, doorwayPeer[d]))
                    {
                        pairs++;
                        pair = d;
                    }
                }

                groupDoorway[g] = pairs == 0 ? NoDoorway : pairs == 1 ? pair : Ambiguous;
            }

            for (int d = 0; d < doorwayCount; d++)
            {
                if (!IsHead(d, doorwayPeer))
                    continue;

                int groups = 0;
                int only = -1;
                for (int g = 0; g < groupCount; g++)
                {
                    if (Matches(groupPos[g], doorwayPos, d, doorwayPeer[d]))
                    {
                        groups++;
                        only = g;
                    }
                }

                int result;
                if (groups == 0)
                {
                    result = Doorless;
                    for (int g = 0; g < groupCount; g++)
                    {
                        if (groupDoorway[g] == NoDoorway && FootprintMatches(groupPos[g], doorwayPos, d, doorwayPeer[d]))
                            result = Unmapped;
                    }
                }
                else if (groups == 1)
                {
                    result = groupDoorway[only] == d ? only : Ambiguous;
                }
                else
                {
                    result = Ambiguous;
                    for (int g = 0; g < groupCount; g++)
                    {
                        if (Matches(groupPos[g], doorwayPos, d, doorwayPeer[d]))
                            groupDoorway[g] = Ambiguous;
                    }
                }

                doorwayGroup[d] = result;
                doorwayGroup[doorwayPeer[d]] = result;
            }
        }

        /// <summary>
        /// Classifies each tile 0 to tileCount - 1 by its doorways: doorwayTile[d] is the tile of doorway d, doorwayPeer
        /// and doorwayGroup as MapGroups gave them. exitCount[t] is the tile's connected doorways; exitGroup[t] is the
        /// group of its one exit when that is a mapped door, else -1; reason[t] is DisconnectedExit when a doorway of
        /// the tile joins none, else NoExit, Exits (two or more), and for one exit OneExit (a mapped door group),
        /// DoorlessExit, UnmappedExit or AmbiguousExit. Only OneExit tiles can be sealed.
        /// </summary>
        public static void Classify(int tileCount, int[] doorwayTile, int[] doorwayPeer, int[] doorwayGroup, int doorwayCount,
            int[] exitCount, int[] exitGroup, string[] reason)
        {
            for (int t = 0; t < tileCount; t++)
            {
                exitCount[t] = 0;
                exitGroup[t] = -1;
                reason[t] = NoExit;
            }

            for (int d = 0; d < doorwayCount; d++)
            {
                int tile = doorwayTile[d];
                if ((uint)tile >= (uint)tileCount)
                    continue;

                if (doorwayPeer[d] < 0)
                {
                    reason[tile] = DisconnectedExit;
                    continue;
                }

                exitCount[tile]++;
                if (exitCount[tile] == 1)
                    exitGroup[tile] = doorwayGroup[d];
            }

            for (int t = 0; t < tileCount; t++)
            {
                if (reason[t] == DisconnectedExit)
                {
                    exitGroup[t] = -1;
                    continue;
                }

                if (exitCount[t] == 0)
                    continue;

                if (exitCount[t] > 1)
                {
                    reason[t] = Exits;
                    exitGroup[t] = -1;
                    continue;
                }

                int group = exitGroup[t];
                if (group >= 0)
                {
                    reason[t] = OneExit;
                    continue;
                }

                exitGroup[t] = -1;
                reason[t] = group == Ambiguous ? AmbiguousExit : group == Unmapped ? UnmappedExit : DoorlessExit;
            }
        }

        // A pair is counted at its lower doorway.
        private static bool IsHead(int doorway, int[] peer) => peer[doorway] > doorway;

        private static bool Matches(Type05Point group, Type05Point[] doorwayPos, int doorway, int peer) =>
            Near(group, doorwayPos[doorway]) || Near(group, doorwayPos[peer]);

        private static bool Near(Type05Point group, Type05Point doorway) =>
            Type05Point.PlanarDistance(group, doorway) <= Type05DoorTuning.DoorwayMatchHorizontal
            && MathF.Abs(group.Y - doorway.Y) <= Type05DoorTuning.DoorwayMatchVertical;

        private static bool FootprintMatches(Type05Point group, Type05Point[] doorwayPos, int doorway, int peer) =>
            Type05Point.PlanarDistance(group, doorwayPos[doorway]) <= Type05DoorTuning.DoorwayMatchHorizontal
            || Type05Point.PlanarDistance(group, doorwayPos[peer]) <= Type05DoorTuning.DoorwayMatchHorizontal;
    }
}
