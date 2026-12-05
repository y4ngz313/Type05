using System;
using System.Collections.Generic;
using DunGen;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZType05.World
{
    /// <summary>
    /// The round's level facts for Type-05, built on the host once the interior NavMesh is baked and cleared at every
    /// round reset. Tiles: the dungeon's tiles in its tile order, each with its world bounds. Doorways: every used
    /// doorway, with the tile it belongs to and the doorway it connects to. Areas: points on the NavMesh, first the
    /// interior AI nodes, then one for each connected doorway pair, each with its tile. Joins: two areas that share a
    /// tile (a doorway pair's area belongs to both of its tiles), lie within JoinUnits of each other and have a clear
    /// NavMesh ray between them on one floor. A join is not a door rule: a locked door carves the NavMesh, so a route
    /// through it is never complete. Holds values only, no scene object; every index counts from 0.
    /// </summary>
    internal static class Type05LevelFacts
    {
        /// <summary>An AI node, a doorway pair and a route's ends snap to the NavMesh within this many addon units, as the work loop's nodes do.</summary>
        internal const float SnapUnits = 64f;

        // Areas further apart than this many addon units are not joined: the reach of the addon's branch walk.
        private const float JoinUnits = 700f;

        // A clear NavMesh ray ends on the surface it ran along; an end further than this, in metres, above or below the
        // area it aimed at lies on another floor.
        private const float JoinEndRise = 0.5f;

        private static readonly List<Bounds> Boxes = new List<Bounds>();
        private static readonly List<string> TileNames = new List<string>();
        private static readonly List<Vector3> DoorwayPoints = new List<Vector3>();
        private static readonly List<int> DoorwayTiles = new List<int>();
        private static readonly List<int> DoorwayPeers = new List<int>();
        private static readonly List<Vector3> AreaPoints = new List<Vector3>();
        private static readonly List<int> AreaTiles = new List<int>();

        // An area's joins are Joins[JoinStarts[area]] up to, not including, Joins[JoinStarts[area + 1]], nearest first.
        private static readonly List<int> JoinStarts = new List<int>();
        private static readonly List<int> Joins = new List<int>();

        // Build scratch, emptied before Build returns.
        private static readonly List<Tile> TileObjects = new List<Tile>();
        private static readonly Dictionary<Tile, int> TileIndices = new Dictionary<Tile, int>();
        private static readonly List<Doorway> DoorwayObjects = new List<Doorway>();
        private static readonly Dictionary<Doorway, int> DoorwayIndices = new Dictionary<Doorway, int>();
        private static readonly List<int> AreaOtherTiles = new List<int>();
        private static readonly List<Join> Pairs = new List<Join>();
        private static readonly List<float> JoinMetres = new List<float>();

        private static bool _built;
        // Rises at every successful build, so a consumer can tell this round's facts from an earlier round's.
        private static int _builds;

        private readonly struct Join
        {
            public readonly int A;
            public readonly int B;
            public readonly float Metres;

            public Join(int a, int b, float metres)
            {
                A = a;
                B = b;
                Metres = metres;
            }
        }

        internal static int TileCount => Boxes.Count;

        internal static int DoorwayCount => DoorwayPoints.Count;

        internal static int AreaCount => AreaPoints.Count;

        /// <summary>The current facts' build number, rising at every build; 0 while none are held.</summary>
        internal static int Generation => _built ? _builds : 0;

        /// <summary>A tile's world bounds.</summary>
        internal static Bounds TileBounds(int tile) => Boxes[tile];

        /// <summary>A tile's GameObject name.</summary>
        internal static string TileName(int tile) => TileNames[tile];

        /// <summary>
        /// The tile whose bounds contain point; of several, the smallest by volume, then the lowest index. A point above
        /// or below every tile's bounds belongs to none: -1.
        /// </summary>
        internal static int TileOf(Vector3 point)
        {
            int found = -1;
            float smallest = float.PositiveInfinity;
            for (int i = 0; i < Boxes.Count; i++)
            {
                Bounds box = Boxes[i];
                if (!box.Contains(point))
                    continue;

                Vector3 size = box.size;
                float volume = size.x * size.y * size.z;
                if (volume < smallest)
                {
                    smallest = volume;
                    found = i;
                }
            }

            return found;
        }

        /// <summary>A doorway's world position.</summary>
        internal static Vector3 DoorwayPoint(int doorway) => DoorwayPoints[doorway];

        /// <summary>The tile a doorway belongs to; -1 when its tile is not one of the dungeon's.</summary>
        internal static int DoorwayTile(int doorway) => DoorwayTiles[doorway];

        /// <summary>The doorway this one connects to; -1 when it connects to none.</summary>
        internal static int DoorwayPeer(int doorway) => DoorwayPeers[doorway];

        /// <summary>An area's point on the NavMesh.</summary>
        internal static Vector3 AreaPoint(int area) => AreaPoints[area];

        /// <summary>Writes up to into.Length areas joined to area, nearest first, and returns how many it wrote.</summary>
        internal static int Neighbours(int area, int[] into)
        {
            int start = JoinStarts[area];
            int count = Math.Min(JoinStarts[area + 1] - start, into.Length);
            for (int i = 0; i < count; i++)
                into[i] = Joins[start + i];
            return count;
        }

        /// <summary>Builds this round's facts from the generated dungeon, its AI nodes and its NavMesh; server only.</summary>
        internal static void Build(RoundManager round)
        {
            Forget();
            int joins = 0;
            try
            {
                int mask = RobotAreaMask(round);
                ReadTiles(round);
                ReadDoorways();
                AddNodeAreas(round, mask);
                AddDoorwayAreas(mask);
                joins = JoinAreas(mask);
                _built = true;
                _builds++;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Type05] level facts failed; holding none this round: {e}");
                Forget();
                return;
            }
            finally
            {
                TileObjects.Clear();
                TileIndices.Clear();
                DoorwayObjects.Clear();
                DoorwayIndices.Clear();
                AreaOtherTiles.Clear();
                Pairs.Clear();
                JoinMetres.Clear();
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] level facts built at {Time.timeAsDouble:F3}: tiles {Boxes.Count} doorways {DoorwayPoints.Count} areas {AreaPoints.Count} joins {joins}"));
        }

        /// <summary>Forgets the round's facts; every machine, at every round reset.</summary>
        internal static void Clear(string reason)
        {
            bool held = _built;
            Forget();
            if (held)
                Plugin.Log.LogInfo(FormattableString.Invariant($"[Type05] level facts cleared at {Time.timeAsDouble:F3} ({reason})"));
        }

        private static void Forget()
        {
            Boxes.Clear();
            TileNames.Clear();
            DoorwayPoints.Clear();
            DoorwayTiles.Clear();
            DoorwayPeers.Clear();
            AreaPoints.Clear();
            AreaTiles.Clear();
            JoinStarts.Clear();
            Joins.Clear();
            _built = false;
        }

        // The area mask the robot's agent gets when it spawns, as vanilla's GetAINodes sets it.
        private static int RobotAreaMask(RoundManager round)
        {
            NavMeshAgent agent = Plugin.Type05Prefab.GetComponent<NavMeshAgent>();
            return round.GetLayermaskForEnemySizeLimit(Plugin.Type05EnemyType, supplyExistingMask: true, agent.areaMask);
        }

        private static void ReadTiles(RoundManager round)
        {
            Dungeon dungeon = round.dungeonGenerator != null && round.dungeonGenerator.Generator != null
                ? round.dungeonGenerator.Generator.CurrentDungeon
                : null;
            if (dungeon == null)
                return;

            for (int i = 0; i < dungeon.AllTiles.Count; i++)
            {
                Tile tile = dungeon.AllTiles[i];
                if (tile == null)
                    continue;

                TileIndices[tile] = TileObjects.Count;
                TileObjects.Add(tile);
                Boxes.Add(tile.Bounds);
                TileNames.Add(tile.name);
            }
        }

        // Doorways in tile order, each tile's in its used-doorway order.
        private static void ReadDoorways()
        {
            for (int t = 0; t < TileObjects.Count; t++)
            {
                List<Doorway> used = TileObjects[t].UsedDoorways;
                if (used == null)
                    continue;

                for (int i = 0; i < used.Count; i++)
                {
                    Doorway doorway = used[i];
                    if (doorway == null || DoorwayIndices.ContainsKey(doorway))
                        continue;

                    DoorwayIndices[doorway] = DoorwayObjects.Count;
                    DoorwayObjects.Add(doorway);
                    DoorwayPoints.Add(doorway.transform.position);
                    DoorwayTiles.Add(IndexOf(doorway.Tile));
                }
            }

            for (int i = 0; i < DoorwayObjects.Count; i++)
            {
                Doorway peer = DoorwayObjects[i].ConnectedDoorway;
                DoorwayPeers.Add(peer != null && DoorwayIndices.TryGetValue(peer, out int index) ? index : -1);
            }
        }

        private static int IndexOf(Tile tile) => tile != null && TileIndices.TryGetValue(tile, out int index) ? index : -1;

        // An AI node's tile is the tile it was placed under, else the tile of its point on the NavMesh.
        private static void AddNodeAreas(RoundManager round, int mask)
        {
            GameObject[] nodes = round.insideAINodes;
            if (nodes == null)
                return;

            float snap = Type05BodyTuning.Metres(SnapUnits);
            for (int i = 0; i < nodes.Length; i++)
            {
                GameObject node = nodes[i];
                if (node == null || !NavMesh.SamplePosition(node.transform.position, out NavMeshHit hit, snap, mask))
                    continue;

                int tile = IndexOf(node.GetComponentInParent<Tile>());
                AddArea(hit.position, tile >= 0 ? tile : TileOf(hit.position), -1);
            }
        }

        // One area for each connected pair, at the middle of its two doorways.
        private static void AddDoorwayAreas(int mask)
        {
            float snap = Type05BodyTuning.Metres(SnapUnits);
            for (int i = 0; i < DoorwayPeers.Count; i++)
            {
                int peer = DoorwayPeers[i];
                if (peer <= i)
                    continue;

                Vector3 middle = 0.5f * (DoorwayPoints[i] + DoorwayPoints[peer]);
                if (NavMesh.SamplePosition(middle, out NavMeshHit hit, snap, mask))
                    AddArea(hit.position, DoorwayTiles[i], DoorwayTiles[peer]);
            }
        }

        private static void AddArea(Vector3 point, int tile, int otherTile)
        {
            AreaPoints.Add(point);
            AreaTiles.Add(tile);
            AreaOtherTiles.Add(otherTile);
        }

        // Finds every joined pair, then lays out each area's joins nearest first, ties by lower area index. Returns how
        // many pairs are joined.
        private static int JoinAreas(int mask)
        {
            float reach = Type05BodyTuning.Metres(JoinUnits);
            for (int a = 0; a < AreaPoints.Count; a++)
            {
                Vector3 from = AreaPoints[a];
                for (int b = a + 1; b < AreaPoints.Count; b++)
                {
                    if (!ShareTile(a, b))
                        continue;

                    Vector3 to = AreaPoints[b];
                    float metres = Vector3.Distance(from, to);
                    if (metres > reach
                        || NavMesh.Raycast(from, to, out NavMeshHit hit, mask)
                        || Mathf.Abs(hit.position.y - to.y) > JoinEndRise)
                        continue;

                    Pairs.Add(new Join(a, b, metres));
                }
            }

            for (int area = 0; area < AreaPoints.Count; area++)
            {
                int start = Joins.Count;
                JoinStarts.Add(start);
                for (int k = 0; k < Pairs.Count; k++)
                {
                    Join pair = Pairs[k];
                    int other = pair.A == area ? pair.B : pair.B == area ? pair.A : -1;
                    if (other < 0)
                        continue;

                    int at = Joins.Count;
                    Joins.Add(other);
                    JoinMetres.Add(pair.Metres);
                    for (; at > start && JoinMetres[at - 1] > pair.Metres; at--)
                    {
                        Joins[at] = Joins[at - 1];
                        JoinMetres[at] = JoinMetres[at - 1];
                    }

                    Joins[at] = other;
                    JoinMetres[at] = pair.Metres;
                }
            }

            JoinStarts.Add(Joins.Count);
            return Pairs.Count;
        }

        private static bool ShareTile(int a, int b)
        {
            int a1 = AreaTiles[a];
            int a2 = AreaOtherTiles[a];
            int b1 = AreaTiles[b];
            int b2 = AreaOtherTiles[b];
            return (a1 >= 0 && (a1 == b1 || a1 == b2)) || (a2 >= 0 && (a2 == b1 || a2 == b2));
        }
    }
}
