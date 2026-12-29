using System;
using System.Collections;
using System.Collections.Generic;
using DunGen;
using UnityEngine;
using Y4NGZCompany.Facility.Interior.Placement;

namespace Y4NGZType05.World
{
    /// <summary>
    /// Finds dormant body spots through Y4NGZCore's interior placement and reserves each one in Core's
    /// fixture registry. A room id is the index of its DunGen tile in this round's room list; the
    /// reservations are kept in spot order until <see cref="Clear"/>. Host only, except a Clear that releases nothing.
    /// </summary>
    internal sealed class Type05CoreSpots : IType05SpotSource
    {
        private const string Label = "Type05Body";

        private readonly List<Tile> _rooms = new List<Tile>();
        private readonly List<Tile> _excludedTiles = new List<Tile>();
        private readonly List<FixtureReservationHandle> _reservations = new List<FixtureReservationHandle>();

        internal Type05CoreSpots(float standHeight, float bodyDiameter)
        {
            StandHeight = standHeight;
            BodyDiameter = bodyDiameter;
            BackToWall = Type05PlacementSpec.For(Type05PlacementRule.BackToWall, standHeight, bodyDiameter);
            FreeStanding = Type05PlacementSpec.For(Type05PlacementRule.FreeStanding, standHeight, bodyDiameter);
        }

        internal float StandHeight { get; }

        internal float BodyDiameter { get; }

        internal Type05PlacementSpec BackToWall { get; }

        internal Type05PlacementSpec FreeStanding { get; }

        /// <summary>Asked by Core's search between two pieces of work: true hands the frame back. Null never does.</summary>
        internal Func<bool> SliceSpent { get; set; }

        public IEnumerator FindSpot(Type05PlacementRule rule, IReadOnlyCollection<int> excludedRooms, Action<Type05Spot> found)
        {
            Type05PlacementSpec spec = rule == Type05PlacementRule.BackToWall ? BackToWall : FreeStanding;
            InteriorPlacementRole role;
            FixtureFootprint footprint;
            switch (spec.Role)
            {
                case Type05CoreRole.LargeFloorFixtureBackToWall:
                    role = InteriorPlacementRole.LargeFloorFixtureBackToWall;
                    footprint = FixtureFootprint.LargeBackWall(spec.Width, spec.Height, spec.Depth, spec.BackOffset, spec.FrontClearance, spec.InteractionHeight);
                    break;
                default:
                    role = InteriorPlacementRole.FreeStandingFloorProp;
                    footprint = FixtureFootprint.FreeStanding(spec.Width, spec.Height, spec.Depth);
                    break;
            }

            _excludedTiles.Clear();
            foreach (int room in excludedRooms)
                _excludedTiles.Add(_rooms[room]);

            var request = new InteriorPlacementRequest
            {
                Role = role,
                Footprint = footprint,
                ExcludedTiles = _excludedTiles,
                RequireDoorwayApproachPath = spec.RequireDoorwayApproachPath,
                DebugLabel = Label,
            };
            InteriorPlacementPlan plan = null;
            IEnumerator build = InteriorPlacementService.TryBuildPlanBudgeted(
                request, (ok, answer) => plan = ok ? answer : null, () => SliceSpent != null && SliceSpent());
            try
            {
                while (build.MoveNext())
                    yield return null;
            }
            finally
            {
                (build as IDisposable)?.Dispose();
            }

            if (plan == null)
            {
                LogAttempt(rule, spec.Role, "plan-fail");
                yield break;
            }

            PlacementPose pose = plan.Pose;
            float yaw = Mathf.Atan2(pose.Forward.x, pose.Forward.z) * Mathf.Rad2Deg;
            Quaternion rotation = Quaternion.Euler(0f, yaw, 0f);
            if (!FixtureReservationRegistry.TryReserve(Label, Label + _reservations.Count, footprint, pose.Position, rotation,
                    out FixtureReservationHandle handle, out FixtureReservationConflict conflict))
            {
                LogAttempt(rule, spec.Role, "reserve-conflict:" + conflict.ExistingLabel + "/" + conflict.ExistingSource);
                yield break;
            }

            _reservations.Add(handle);
            int roomId = _rooms.IndexOf(pose.Tile);
            if (roomId < 0)
            {
                roomId = _rooms.Count;
                _rooms.Add(pose.Tile);
            }

            Vector3 p = pose.Position;
            LogAttempt(rule, spec.Role, FormattableString.Invariant($"ok tile='{pose.TileName}' pos=({p.x:F2},{p.y:F2},{p.z:F2}) yaw={yaw:F1}"));
            found(new Type05Spot(p.x, p.y, p.z, yaw, roomId));
        }

        /// <summary>Releases the reservation of the spot at this index in spot order; false when it holds none.</summary>
        internal bool Release(int spot)
        {
            if (spot < 0 || spot >= _reservations.Count || !_reservations[spot].IsValid)
                return false;

            bool released = FixtureReservationRegistry.Release(_reservations[spot]);
            _reservations[spot] = default;
            return released;
        }

        /// <summary>
        /// Forgets every reservation and room; with release it first releases each reservation by its own handle,
        /// which only the server may do. Returns how many were released.
        /// </summary>
        internal int Clear(bool release)
        {
            int released = 0;
            for (int i = 0; release && i < _reservations.Count; i++)
            {
                if (Release(i))
                    released++;
            }

            _reservations.Clear();
            _rooms.Clear();
            _excludedTiles.Clear();
            return released;
        }

        private static void LogAttempt(Type05PlacementRule rule, Type05CoreRole role, string result)
        {
            Plugin.Log.LogInfo($"[Type05] body spot rule={rule} role={role} result={result}");
        }
    }
}
