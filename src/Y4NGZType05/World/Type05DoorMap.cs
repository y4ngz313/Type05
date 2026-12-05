using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using DunGen.Graph;
using UnityEngine;

namespace Y4NGZType05.World
{
    /// <summary>
    /// A door as the robot treats it, host only: one DoorLock, or two that name each other as twins, with their closed
    /// leaves as their weld holds measured them at spawn, the doorway pair it stands in and the one-exit room it shuts.
    /// The primary door is the one with the lower network object id; the group's id is that id.
    /// </summary>
    internal sealed class Type05DoorGroup
    {
        // A seam's middle stands this many metres above the robot's feet, kept between the leaf's bottom and this many
        // metres under its top.
        private const float SeamLift = 1.524f;
        private const float SeamTopClearance = 0.3556f;

        private readonly Bounds _box;

        internal Type05DoorGroup(Type05WeldHold primary, Type05WeldHold twin)
        {
            PrimaryHold = primary;
            TwinHold = twin;
            Id = primary.Door.NetworkObjectId;
            Doorway = Type05DoorRooms.NoDoorway;
            RoomTile = -1;
            HasGeometry = primary.HasLeafBox && (twin == null || twin.HasLeafBox);
            if (!HasGeometry)
                return;

            _box = primary.GroupBox(twin);
            int thick = primary.ThicknessAxis;
            Centre = Frame.TransformPoint(_box.center);
            HalfThickness = _box.extents[thick] * primary.AxisScale(thick);
            Vector3 axis = Vector3.zero;
            axis[thick] = 1f;
            Vector3 normal = Frame.TransformDirection(axis);
            normal.y = 0f;
            RoomNormal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.forward;
        }

        /// <summary>The primary door's network object id.</summary>
        public ulong Id { get; }

        public DoorLock Primary => PrimaryHold.Door;

        /// <summary>The twin door, or null for a single door.</summary>
        public DoorLock Twin => TwinHold != null ? TwinHold.Door : null;

        internal Type05WeldHold PrimaryHold { get; }

        internal Type05WeldHold TwinHold { get; }

        /// <summary>The primary door's network root, the frame a seam anchor is in.</summary>
        public Transform Frame => PrimaryHold.Frame;

        /// <summary>The lower doorway index of the pair it stands in, or NoDoorway or Ambiguous.</summary>
        public int Doorway { get; internal set; }

        /// <summary>The one-exit tile it shuts, or -1.</summary>
        public int RoomTile { get; internal set; }

        /// <summary>Why it can never seal a room ("unmapped" or "ambiguous"), or null.</summary>
        public string MapRefusal { get; internal set; }

        /// <summary>Its closed leaves were measured; a group without them is never sealed or cut.</summary>
        public bool HasGeometry { get; }

        /// <summary>The closed leaves' middle, in world space.</summary>
        public Vector3 Centre { get; }

        /// <summary>
        /// Unit and flat, through the leaves: into the one-exit room for a room door, else along the frame's axis
        /// that points most along the frame's forward.
        /// </summary>
        public Vector3 RoomNormal { get; private set; }

        /// <summary>Metres from the leaves' middle plane to either face.</summary>
        public float HalfThickness { get; }

        public bool Spawned => Primary != null && Primary.IsSpawned && (TwinHold == null || (Twin != null && Twin.IsSpawned));

        /// <summary>Every leaf is still there (Type05WeldHold.LeafPresent).</summary>
        public bool LeafPresent => PrimaryHold.LeafPresent && (TwinHold == null || TwinHold.LeafPresent);

        /// <summary>A leaf is still moving (Type05WeldHold.LeafMoving).</summary>
        public bool LeafMoving => PrimaryHold.LeafMoving || (TwinHold != null && TwinHold.LeafMoving);

        public bool Locked => (Primary != null && Primary.isLocked) || (Twin != null && Twin.isLocked);

        /// <summary>A leaf's animated picture shows it open.</summary>
        public bool OpenPicture => PictureOpen(PrimaryHold) || (TwinHold != null && PictureOpen(TwinHold));

        /// <summary>A door's own open state (vanilla's isDoorOpened) says open.</summary>
        public bool DoorOpened => PrimaryHold.DoorOpened || (TwinHold != null && TwinHold.DoorOpened);

        /// <summary>Shut: neither picture nor open state shows any leaf open.</summary>
        public bool Shut => !OpenPicture && !DoorOpened;

        /// <summary>The host shows a weld on it.</summary>
        public bool Welded => PrimaryHold.AppliedStatus == Type05DoorStatus.Welded;

        /// <summary>A robot's weld or seal guards a leaf of it.</summary>
        public bool Held => PrimaryHold.Guarded || (TwinHold != null && TwinHold.Guarded);

        /// <summary>A robot's seal guards a leaf of it: a seal is under way there.</summary>
        public bool Sealing => PrimaryHold.SealGuarded || (TwinHold != null && TwinHold.SealGuarded);

        /// <summary>The door is one of the group's leaves.</summary>
        public bool Contains(DoorLock door) => door != null && (door == Primary || door == Twin);

        /// <summary>Metres point stands along RoomNormal from the leaves' middle plane, flat: positive inside the room.</summary>
        public float Depth(Vector3 point) => (point.x - Centre.x) * RoomNormal.x + (point.z - Centre.z) * RoomNormal.z;

        /// <summary>
        /// The seam anchor in Frame space for a robot whose feet stand at feetY: on a single leaf its latch edge, the
        /// edge across the door from the hinge; on two leaves the line they meet at; its height feetY + SeamLift, kept
        /// between the leaves' bottom and SeamTopClearance under their top.
        /// </summary>
        public Vector3 SeamAnchor(float feetY)
        {
            int across = 2 - PrimaryHold.ThicknessAxis;
            Vector3 local = _box.center;
            if (TwinHold == null && !PrimaryHold.PairedLeaves)
            {
                float hinge = PrimaryHold.Hinge[across];
                local[across] = Mathf.Abs(_box.min[across] - hinge) > Mathf.Abs(_box.max[across] - hinge) ? _box.min[across] : _box.max[across];
            }

            Vector3 bottom = local;
            bottom.y = _box.min.y;
            Vector3 top = local;
            top.y = _box.max.y;
            Vector3 world = Frame.TransformPoint(local);
            world.y = Mathf.Clamp(feetY + SeamLift, Frame.TransformPoint(bottom).y, Frame.TransformPoint(top).y - SeamTopClearance);
            return Frame.InverseTransformPoint(world);
        }

        /// <summary>Host: shuts every open leaf through vanilla's networked non-player close.</summary>
        public void Close()
        {
            PrimaryHold.CloseNetworked();
            if (TwinHold != null)
                TwinHold.CloseNetworked();
        }

        /// <summary>Host: opens every shut leaf through vanilla's networked enemy open.</summary>
        public void Open()
        {
            PrimaryHold.OpenNetworked();
            if (TwinHold != null)
                TwinHold.OpenNetworked();
        }

        // Points the normal into the one-exit room: towards its tile's middle.
        internal void FaceRoom(Vector3 roomMiddle)
        {
            if (Vector3.Dot(roomMiddle - Centre, RoomNormal) < 0f)
                RoomNormal = -RoomNormal;
        }

        // Points the normal of a door that shuts no room along the frame's forward.
        internal void FaceForward()
        {
            if (Vector3.Dot(Frame.forward, RoomNormal) < 0f)
                RoomNormal = -RoomNormal;
        }

        private static bool PictureOpen(Type05WeldHold hold) => hold.Picture != null && hold.Picture.isBool && hold.Picture.boolValue;
    }

    /// <summary>
    /// The host's doors for the round: every spawned DoorLock but the big terminal doors, grouped with its twin, mapped
    /// to the level facts' doorway pairs, and the one-exit rooms those doors shut. It is built when a robot spawns on the
    /// host and again on a query once the level facts were rebuilt, and logs each room with a door and each group the
    /// robot can never seal.
    /// </summary>
    internal static class Type05DoorMap
    {
        private static readonly List<Type05DoorGroup> Groups = new List<Type05DoorGroup>();
        private static readonly Dictionary<ulong, Type05DoorGroup> ById = new Dictionary<ulong, Type05DoorGroup>();
        private static readonly Dictionary<DoorLock, Type05DoorGroup> ByDoor = new Dictionary<DoorLock, Type05DoorGroup>();
        private static readonly int[] Picked = new int[Type05DoorTuning.SealCandidates];
        private static readonly StringBuilder Line = new StringBuilder();

        private static Type05Point[] _centres = Array.Empty<Type05Point>();
        private static bool[] _usable = Array.Empty<bool>();

        // The level facts' generation the map was built from; 0 while it holds none.
        private static int _generation;

        internal static int Count => Groups.Count;

        internal static Type05DoorGroup Group(int index) => Groups[index];

        /// <summary>Host: builds the map when the level facts are newer than it; false while there are no facts.</summary>
        internal static bool EnsureBuilt()
        {
            int generation = Type05LevelFacts.Generation;
            if (generation == 0)
                return false;
            if (generation != _generation)
                Build(generation);
            return true;
        }

        /// <summary>The group with this primary door id, or null.</summary>
        internal static Type05DoorGroup Find(ulong id)
        {
            EnsureBuilt();
            return ById.TryGetValue(id, out Type05DoorGroup group) ? group : null;
        }

        /// <summary>The group the door is a leaf of, or null (a big door, or no map).</summary>
        internal static Type05DoorGroup Of(DoorLock door)
        {
            EnsureBuilt();
            return door != null && ByDoor.TryGetValue(door, out Type05DoorGroup group) ? group : null;
        }

        /// <summary>
        /// Fills into (at least SealCandidates long) with the nearest groups that can seal a room now, nearest first,
        /// within SealRadius of the robot, and returns how many: a mapped one-exit room's door, spawned, measured, its
        /// leaves there, unlocked and held by no robot's weld or seal.
        /// </summary>
        internal static int SealCandidates(Vector3 robot, Type05DoorGroup[] into)
        {
            if (!EnsureBuilt())
                return 0;
            int count = Groups.Count;
            for (int i = 0; i < count; i++)
            {
                Type05DoorGroup group = Groups[i];
                _usable[i] = group.RoomTile >= 0 && group.HasGeometry && group.Spawned && group.LeafPresent && !group.Locked && !group.Held;
            }

            int found = Type05DoorRules.NearestCandidates(ToPoint(robot), _centres, _usable, count, Picked);
            for (int i = 0; i < found; i++)
                into[i] = Groups[Picked[i]];
            return found;
        }

        /// <summary>
        /// The locked or welded group nearest a partial path's end within RouteDoorReach, flat, other than the group
        /// skipDoor (a door the robot keeps welded) and one a robot is sealing, spawned, measured and with its leaves
        /// there; null for none.
        /// </summary>
        internal static Type05DoorGroup RouteDoor(Vector3 pathEnd, ulong skipDoor)
        {
            if (!EnsureBuilt())
                return null;
            int count = Groups.Count;
            for (int i = 0; i < count; i++)
            {
                Type05DoorGroup group = Groups[i];
                _usable[i] = group.Id != skipDoor && group.HasGeometry && group.Spawned && group.LeafPresent && !group.Sealing
                    && (group.Locked || group.Welded);
            }

            int index = Type05DoorRules.PickRouteDoor(ToPoint(pathEnd), _centres, _usable, count);
            return index >= 0 ? Groups[index] : null;
        }

        /// <summary>
        /// The flat and vertical distance from point to the nearest spawned group's origin (its network root, or midway
        /// between a twin's two roots); both PositiveInfinity with none.
        /// </summary>
        internal static void NearestDoor(Vector3 point, out float planar, out float vertical)
        {
            planar = float.PositiveInfinity;
            vertical = float.PositiveInfinity;
            if (!EnsureBuilt())
                return;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < Groups.Count; i++)
            {
                Type05DoorGroup group = Groups[i];
                if (!group.Spawned || group.Frame == null)
                    continue;

                Vector3 offset = MapPoint(group) - point;
                float squared = offset.sqrMagnitude;
                if (squared >= nearest)
                    continue;

                nearest = squared;
                planar = Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z);
                vertical = Mathf.Abs(offset.y);
            }
        }

        /// <summary>Forgets the map; every machine, at every round reset.</summary>
        internal static void Clear(string reason)
        {
            int held = Groups.Count;
            Forget();
            if (held > 0)
                Plugin.Log.LogInfo($"[Type05] door-map cleared ({reason}) groups={held}");
        }

        private static void Forget()
        {
            Groups.Clear();
            ById.Clear();
            ByDoor.Clear();
            _centres = Array.Empty<Type05Point>();
            _usable = Array.Empty<bool>();
            _generation = 0;
        }

        private static Type05Point ToPoint(Vector3 point) => new Type05Point(point.x, point.y, point.z);

        private static void Build(int generation)
        {
            Forget();
            int big = AddGroups();
            int count = Groups.Count;
            _centres = new Type05Point[count];
            _usable = new bool[count];
            Type05Point[] groupPos = new Type05Point[count];
            int[] groupDoorway = new int[count];
            for (int g = 0; g < count; g++)
            {
                Type05DoorGroup group = Groups[g];
                _centres[g] = ToPoint(group.HasGeometry ? group.Centre : group.Frame.position);
                groupPos[g] = ToPoint(MapPoint(group));
            }

            int doorways = Type05LevelFacts.DoorwayCount;
            Type05Point[] doorwayPos = new Type05Point[doorways];
            int[] doorwayPeer = new int[doorways];
            int[] doorwayTile = new int[doorways];
            int[] doorwayGroup = new int[doorways];
            for (int d = 0; d < doorways; d++)
            {
                doorwayPos[d] = ToPoint(Type05LevelFacts.DoorwayPoint(d));
                doorwayPeer[d] = Type05LevelFacts.DoorwayPeer(d);
                doorwayTile[d] = Type05LevelFacts.DoorwayTile(d);
            }

            Type05DoorRooms.MapGroups(groupPos, count, doorwayPos, doorwayPeer, doorways, doorwayGroup, groupDoorway);
            int tiles = Type05LevelFacts.TileCount;
            int[] exitCount = new int[tiles];
            int[] exitGroup = new int[tiles];
            string[] reason = new string[tiles];
            Type05DoorRooms.Classify(tiles, doorwayTile, doorwayPeer, doorwayGroup, doorways, exitCount, exitGroup, reason);

            for (int g = 0; g < count; g++)
            {
                Type05DoorGroup group = Groups[g];
                group.Doorway = groupDoorway[g];
                group.MapRefusal = groupDoorway[g] == Type05DoorRooms.Ambiguous ? "ambiguous"
                    : groupDoorway[g] < 0 ? "unmapped"
                    : null;
            }

            int oneExit = 0;
            for (int t = 0; t < tiles; t++)
            {
                if (reason[t] != Type05DoorRooms.OneExit || (uint)exitGroup[t] >= (uint)count)
                    continue;
                Type05DoorGroup group = Groups[exitGroup[t]];
                if (group.RoomTile >= 0)
                    continue;
                group.RoomTile = t;
                if (group.HasGeometry)
                    group.FaceRoom(Type05LevelFacts.TileBounds(t).center);
                oneExit++;
            }

            for (int g = 0; g < count; g++)
            {
                if (Groups[g].RoomTile < 0 && Groups[g].HasGeometry)
                    Groups[g].FaceForward();
            }

            _generation = generation;
            LogRooms(tiles, doorways, doorwayTile, doorwayGroup, exitCount, exitGroup, reason);
            LogRefusals();
            int mapped = 0;
            for (int g = 0; g < count; g++)
            {
                if (Groups[g].MapRefusal == null)
                    mapped++;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] door-map built round={Round()} generation={generation} at {Time.timeAsDouble:F3}: groups={count} big={big} mapped={mapped} oneExit={oneExit}"));
        }

        // Groups every spawned DoorLock with its mutual twin, and returns how many big terminal doors it left out.
        private static int AddGroups()
        {
            int big = 0;
            DoorLock[] doors = UnityEngine.Object.FindObjectsByType<DoorLock>(FindObjectsSortMode.None);
            for (int i = 0; i < doors.Length; i++)
            {
                DoorLock door = doors[i];
                if (door == null || !door.IsSpawned || ByDoor.ContainsKey(door))
                    continue;
                if (IsBigDoor(door))
                {
                    big++;
                    Plugin.Log.LogInfo($"[Type05] door-candidate group={door.NetworkObjectId} leaves={door.NetworkObjectId} active={door.isActiveAndEnabled} big=true supported=false reason=big");
                    continue;
                }

                DoorLock twin = door.twinDoor;
                if (twin == null || twin == door || twin.twinDoor != door || !twin.IsSpawned || IsBigDoor(twin) || ByDoor.ContainsKey(twin))
                    twin = null;
                DoorLock primary = door;
                if (twin != null && Before(twin, door))
                {
                    primary = twin;
                    twin = door;
                }

                Type05DoorGroup group = new Type05DoorGroup(Type05WeldHold.Of(primary), twin != null ? Type05WeldHold.Of(twin) : null);
                if (ById.ContainsKey(group.Id))
                {
                    Plugin.Log.LogWarning($"[Type05] door-candidate group={group.Id} leaves={Leaves(group)} active={group.Spawned} big=false supported=false reason=shared-id");
                    continue;
                }

                Groups.Add(group);
                ById.Add(group.Id, group);
                ByDoor.Add(primary, group);
                if (twin != null)
                    ByDoor.Add(twin, group);
            }

            return big;
        }

        private static bool Before(DoorLock a, DoorLock b) =>
            a.NetworkObjectId < b.NetworkObjectId || (a.NetworkObjectId == b.NetworkObjectId && a.NetworkBehaviourId < b.NetworkBehaviourId);

        // A big terminal door above or below the DoorLock.
        private static bool IsBigDoor(DoorLock door)
        {
            TerminalAccessibleObject[] above = door.GetComponentsInParent<TerminalAccessibleObject>(true);
            for (int i = 0; i < above.Length; i++)
            {
                if (above[i].isBigDoor)
                    return true;
            }

            TerminalAccessibleObject[] below = door.GetComponentsInChildren<TerminalAccessibleObject>(true);
            for (int i = 0; i < below.Length; i++)
            {
                if (below[i].isBigDoor)
                    return true;
            }

            return false;
        }

        // Where a group stands for the doorway match: its network root, or midway between a twin's two roots.
        private static Vector3 MapPoint(Type05DoorGroup group)
        {
            Vector3 point = group.Frame.position;
            Type05WeldHold twin = group.TwinHold;
            return twin != null && twin.Frame != null ? (point + twin.Frame.position) * 0.5f : point;
        }

        private static int Round() => StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0;

        private static string Interior()
        {
            RoundManager round = RoundManager.Instance;
            DungeonFlow flow = round != null && round.dungeonGenerator != null && round.dungeonGenerator.Generator != null
                ? round.dungeonGenerator.Generator.DungeonFlow
                : null;
            return flow != null ? flow.name : "<none>";
        }

        private static string Leaves(Type05DoorGroup group) =>
            group.Twin != null ? $"{group.Primary.NetworkObjectId}.{group.Primary.NetworkBehaviourId},{group.Twin.NetworkObjectId}.{group.Twin.NetworkBehaviourId}"
                : $"{group.Primary.NetworkObjectId}.{group.Primary.NetworkBehaviourId}";

        // One line per tile that has a door at a doorway or is a one-exit room.
        private static void LogRooms(int tiles, int doorways, int[] doorwayTile, int[] doorwayGroup, int[] exitCount, int[] exitGroup, string[] reason)
        {
            int round = Round();
            string interior = Interior();
            for (int t = 0; t < tiles; t++)
            {
                bool oneExit = reason[t] == Type05DoorRooms.OneExit;
                bool door = false;
                for (int d = 0; d < doorways && !door; d++)
                    door = doorwayTile[d] == t && doorwayGroup[d] != Type05DoorRooms.Doorless;
                if (!oneExit && !door)
                    continue;

                Line.Clear();
                Line.Append("[Type05] door-room round=").Append(round).Append(" interior=").Append(interior)
                    .Append(" room=").Append(t).Append(" tiles=").Append(t).Append(" exits=").Append(exitCount[t]).Append(" portals=");
                AppendPortals(t, doorways, doorwayTile, doorwayGroup);
                Line.Append(" oneExit=").Append(oneExit ? "true" : "false").Append(" reason=").Append(reason[t]);
                if (oneExit)
                {
                    Type05DoorGroup group = Groups[exitGroup[t]];
                    Line.Append(" group=").Append(group.Id).Append(" centre=");
                    AppendPoint(group.Centre);
                    Line.Append(" normal=(");
                    AppendMetres(group.RoomNormal.x);
                    Line.Append(',');
                    AppendMetres(group.RoomNormal.z);
                    Line.Append(')');
                }

                Line.Append(" tile=").Append(Type05LevelFacts.TileName(t)).Append(" at=");
                AppendPoint(Type05LevelFacts.TileBounds(t).center);

                Plugin.Log.LogInfo(Line.ToString());
            }
        }

        // A point as (x,y,z) in metres.
        private static void AppendPoint(Vector3 point)
        {
            Line.Append('(');
            AppendMetres(point.x);
            Line.Append(',');
            AppendMetres(point.y);
            Line.Append(',');
            AppendMetres(point.z);
            Line.Append(')');
        }

        // A value with two decimals in the invariant culture, written without a string.
        private static void AppendMetres(float value)
        {
            Span<char> text = stackalloc char[48];
            if (value.TryFormat(text, out int written, "F2", CultureInfo.InvariantCulture))
                Line.Append(text.Slice(0, written));
        }

        // The tile's doorways as doorway:door, the door a group id or none, ambiguous or unmapped.
        private static void AppendPortals(int tile, int doorways, int[] doorwayTile, int[] doorwayGroup)
        {
            bool first = true;
            for (int d = 0; d < doorways; d++)
            {
                if (doorwayTile[d] != tile)
                    continue;
                if (!first)
                    Line.Append(',');
                first = false;
                Line.Append(d).Append(':');
                int group = doorwayGroup[d];
                if (group >= 0)
                    Line.Append(Groups[group].Id);
                else
                    Line.Append(group == Type05DoorRooms.Ambiguous ? "ambiguous" : group == Type05DoorRooms.Unmapped ? "unmapped" : "none");
            }

            if (first)
                Line.Append('-');
        }

        // One line per group the robot can never seal a room with, and why.
        private static void LogRefusals()
        {
            for (int g = 0; g < Groups.Count; g++)
            {
                Type05DoorGroup group = Groups[g];
                string reason = !group.HasGeometry ? "no-leaf-geometry"
                    : !group.LeafPresent ? "leaf-removed"
                    : group.MapRefusal;
                if (reason == null)
                    continue;
                Plugin.Log.LogInfo($"[Type05] door-candidate group={group.Id} leaves={Leaves(group)} active={group.Spawned && group.LeafPresent} big=false supported=false reason={reason}");
            }
        }
    }
}
