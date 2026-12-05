using System;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZType05.World
{
    /// <summary>
    /// One robot's search world on the host: the areas of the round's level facts, routes on the NavMesh with the
    /// robot's area mask, and rays and overlaps against the solid geometry vanilla's sight lines test
    /// (collidersAndRoomMaskAndDefault), triggers ignored. Its path and buffers are made once; a query allocates
    /// nothing, except that a route with more corners than the corner buffer holds doubles it.
    /// </summary>
    internal sealed class Type05SearchWorld : IType05SearchWorld
    {
        // The fit's box starts this far above the NavMesh, in metres, as the Boiled One's placement fit does, so a stair
        // edge or a NavMesh drawn just under the floor is not an overlap.
        private const float FitLift = 0.2f;

        private const int ColliderCapacity = 256;

        // The corner buffer starts with this many slots and doubles whenever a route fills it.
        private const int InitialCornerCapacity = 64;

        private const float Diagonal = 0.70710677f;

        // The horizontal hiding rays: bit i is the ray at i * 45 degrees clockwise from +Z, seen from above.
        private static readonly Vector3[] SideRays =
        {
            new Vector3(0f, 0f, 1f),
            new Vector3(Diagonal, 0f, Diagonal),
            new Vector3(1f, 0f, 0f),
            new Vector3(Diagonal, 0f, -Diagonal),
            new Vector3(0f, 0f, -1f),
            new Vector3(-Diagonal, 0f, -Diagonal),
            new Vector3(-1f, 0f, 0f),
            new Vector3(-Diagonal, 0f, Diagonal),
        };

        private readonly NavMeshAgent _agent;
        private readonly Transform _root;
        private readonly Vector3 _fitExtents;
        private readonly int _solid;
        private readonly NavMeshPath _path = new NavMeshPath();
        private readonly Collider[] _colliders = new Collider[ColliderCapacity];
        private readonly float[] _coverSqr = new float[ColliderCapacity];
        private readonly int[] _coverOrder = new int[ColliderCapacity];
        private Vector3[] _corners = new Vector3[InitialCornerCapacity];

        /// <summary>
        /// For the robot robotId whose NavMeshAgent this is, on its root: the agent's area mask, and the fit's box, the
        /// addon's hull from FitLift to HullTop over the point, its half width clamped to the bake radius of the agent's
        /// NavMesh, read once here (the robot spawns on the level it searches). The addon's nav areas stay at least 16 u
        /// from walls, so its 0.4 m box fits at any area edge; Lethal Company's bake keeps only its agent radius (0.35 m
        /// on the facility) from walls, so a 0.4 m box would fail every point the NavMesh snaps to an edge by 5 cm.
        /// </summary>
        internal Type05SearchWorld(NavMeshAgent agent, ulong robotId)
        {
            _agent = agent;
            _root = agent.transform;
            _solid = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            NavMeshBuildSettings bake = NavMesh.GetSettingsByID(agent.agentTypeID);
            bool known = bake.agentTypeID == agent.agentTypeID;
            float width = Type05SearchPlan.FitHalfWidth(bake.agentRadius, known);
            _fitExtents = new Vector3(width, (Type05SearchTuning.HullTop - FitLift) * 0.5f, width);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] search fit robot {robotId}: half width {width:F3} m (bake {(known ? bake.agentRadius : Type05SearchTuning.FallbackBakeRadius):F3} m {(known ? "read" : "fallback")}), box {FitLift:F3}..{Type05SearchTuning.HullTop:F3} m"));
        }

        public int NearestArea(Type05Point point, float radius, float maxRise)
        {
            Vector3 from = ToVector(point);
            float limit = radius * radius;
            float best = float.PositiveInfinity;
            int nearest = -1;
            for (int i = 0; i < Type05LevelFacts.AreaCount; i++)
            {
                Vector3 area = Type05LevelFacts.AreaPoint(i);
                if (!(Mathf.Abs(area.y - from.y) < maxRise))
                    continue;

                float sqr = (area - from).sqrMagnitude;
                if (sqr <= limit && sqr < best)
                {
                    best = sqr;
                    nearest = i;
                }
            }

            return nearest;
        }

        public Type05Point AreaPoint(int area) => ToPoint(Type05LevelFacts.AreaPoint(area));

        public int Neighbours(int area, int[] into) => Type05LevelFacts.Neighbours(area, into);

        public Type05LeadReject Admit(Type05Point wanted, float radius, float maxShift, float maxRise, out Type05Point snapped)
        {
            snapped = default;
            Vector3 point = ToVector(wanted);
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, radius, _agent.areaMask))
                return Type05LeadReject.NoSnap;

            Vector3 spot = hit.position;
            if (Vector3.Distance(point, spot) > maxShift || Mathf.Abs(spot.y - point.y) > maxRise)
                return Type05LeadReject.NoSnap;
            if (!Fits(spot))
                return Type05LeadReject.NoFit;

            snapped = ToPoint(spot);
            return Type05LeadReject.None;
        }

        public bool PathLength(Type05Point from, Type05Point to, out float metres)
        {
            metres = 0f;
            int mask = _agent.areaMask;
            float snap = Type05BodyTuning.Metres(Type05LevelFacts.SnapUnits);
            if (!NavMesh.SamplePosition(ToVector(from), out NavMeshHit start, snap, mask)
                || !NavMesh.SamplePosition(ToVector(to), out NavMeshHit end, snap, mask)
                || !NavMesh.CalculatePath(start.position, end.position, mask, _path)
                || _path.status != NavMeshPathStatus.PathComplete)
                return false;

            int count = _path.GetCornersNonAlloc(_corners);
            while (count == _corners.Length)
            {
                _corners = new Vector3[_corners.Length * 2];
                count = _path.GetCornersNonAlloc(_corners);
            }

            for (int i = 1; i < count; i++)
                metres += Vector3.Distance(_corners[i - 1], _corners[i]);
            return true;
        }

        public int HideRays(Type05Point point, float upStart, float upLength, float sideHeight, float sideLength)
        {
            Vector3 foot = ToVector(point);
            Vector3 side = foot + Vector3.up * sideHeight;
            int bits = 0;
            for (int i = 0; i < SideRays.Length; i++)
            {
                if (Physics.Raycast(side, SideRays[i], sideLength, _solid, QueryTriggerInteraction.Ignore))
                    bits |= 1 << i;
            }

            if (Physics.Raycast(foot + Vector3.up * upStart, Vector3.up, upLength, _solid, QueryTriggerInteraction.Ignore))
                bits |= 1 << SideRays.Length;
            return bits;
        }

        public int Covers(Type05Point origin, float radius, Type05Cover[] into)
        {
            Vector3 centre = ToVector(origin);
            float limit = radius * radius;
            int found = Physics.OverlapSphereNonAlloc(centre, radius, _colliders, _solid, QueryTriggerInteraction.Ignore);
            int kept = 0;
            for (int i = 0; i < found; i++)
            {
                Collider collider = _colliders[i];
                float sqr = (collider.bounds.center - centre).sqrMagnitude;
                if (sqr > limit || NotCover(collider))
                    continue;

                // Nearest first; equal distances keep the overlap's order.
                int at = kept++;
                for (; at > 0 && _coverSqr[at - 1] > sqr; at--)
                {
                    _coverSqr[at] = _coverSqr[at - 1];
                    _coverOrder[at] = _coverOrder[at - 1];
                }

                _coverSqr[at] = sqr;
                _coverOrder[at] = i;
            }

            int count = Mathf.Min(kept, into.Length);
            for (int k = 0; k < count; k++)
            {
                Collider collider = _colliders[_coverOrder[k]];
                Bounds bounds = collider.bounds;
                Vector3 half = bounds.extents;
                into[k] = new Type05Cover(collider.GetInstanceID(), ToPoint(bounds.center), half.x, half.y, half.z);
            }

            return count;
        }

        public bool Clear(Type05Point from, Type05Point to)
        {
            return !Physics.Linecast(ToVector(from), ToVector(to), _solid, QueryTriggerInteraction.Ignore);
        }

        // The fit's box, standing at spot on the world axes, overlaps nothing solid but the robot itself.
        private bool Fits(Vector3 spot)
        {
            Vector3 centre = spot + Vector3.up * (FitLift + _fitExtents.y);
            int found = Physics.OverlapBoxNonAlloc(centre, _fitExtents, _colliders, Quaternion.identity, _solid, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < found; i++)
            {
                if (!_colliders[i].transform.IsChildOf(_root))
                    return false;
            }

            return true;
        }

        // Players, enemies, grabbable items and the robot itself are not props.
        private bool NotCover(Collider collider)
        {
            return collider.transform.IsChildOf(_root)
                || collider.GetComponentInParent<PlayerControllerB>() != null
                || collider.GetComponentInParent<EnemyAI>() != null
                || collider.GetComponentInParent<GrabbableObject>() != null;
        }

        private static Type05Point ToPoint(Vector3 position) => new Type05Point(position.x, position.y, position.z);

        private static Vector3 ToVector(Type05Point point) => new Vector3(point.X, point.Y, point.Z);
    }
}
