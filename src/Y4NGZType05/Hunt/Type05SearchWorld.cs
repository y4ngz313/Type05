namespace Y4NGZType05
{
    /// <summary>The kind of hiding place around a point, from rays cast around it.</summary>
    internal enum Type05HideKind : byte
    {
        Open = 0,
        Covered = 1,
        Corner = 2,
        Under = 3,
    }

    /// <summary>A solid prop near a point: a key that stays the same for the round, its world bounds centre and half extents.</summary>
    internal readonly struct Type05Cover
    {
        public readonly int Key;
        public readonly Type05Point Centre;
        public readonly float HalfX;
        public readonly float HalfY;
        public readonly float HalfZ;

        public Type05Cover(int key, Type05Point centre, float halfX, float halfY, float halfZ)
        {
            Key = key;
            Centre = centre;
            HalfX = halfX;
            HalfY = halfY;
            HalfZ = halfZ;
        }
    }

    /// <summary>
    /// The level and physics a search plan reads, in metres with Y up. The host answers over the dungeon's areas
    /// (AI nodes and used doorways on the NavMesh), the NavMesh and physics; tests answer with fixed values.
    /// </summary>
    internal interface IType05SearchWorld
    {
        /// <summary>The nearest area within radius whose height differs by less than maxRise; -1 when there is none.</summary>
        int NearestArea(Type05Point point, float radius, float maxRise);

        /// <summary>An area's point on the NavMesh.</summary>
        Type05Point AreaPoint(int area);

        /// <summary>Writes up to into.Length areas joined to this one and returns how many it wrote.</summary>
        int Neighbours(int area, int[] into);

        /// <summary>
        /// Snaps a wanted point onto the NavMesh within radius: None with the snapped point; NoSnap for no NavMesh within
        /// radius, a shift over maxShift or a rise over maxRise; NoFit for a snapped point the robot's hull does not fit at.
        /// </summary>
        Type05LeadReject Admit(Type05Point wanted, float radius, float maxShift, float maxRise, out Type05Point snapped);

        /// <summary>The length of a complete NavMesh route; false when there is no complete route.</summary>
        bool PathLength(Type05Point from, Type05Point to, out float metres);

        /// <summary>Casts the hiding rays at a point: bit i (0 to 7) is the horizontal ray at i * 45 degrees, sideHeight up and sideLength long; bit 8 is the up ray from upStart, upLength long. A ray sets its bit when it hits solid geometry.</summary>
        int HideRays(Type05Point point, float upStart, float upLength, float sideHeight, float sideLength);

        /// <summary>Writes up to into.Length solid props whose bounds centres lie within radius of origin, nearest first, and returns how many it wrote.</summary>
        int Covers(Type05Point origin, float radius, Type05Cover[] into);

        /// <summary>True when nothing solid lies on the straight line between two points.</summary>
        bool Clear(Type05Point from, Type05Point to);
    }
}
