using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZType05
{
    /// <summary>
    /// A player's body capsule for the catch's world queries, placed by the player's root. The radius is the live
    /// controller's. Vanilla resizes the controller only on the machine that controls the player (PlayerControllerB.cs:
    /// 5499-5508), so there the live height and centre are used, and on every other machine the size vanilla resizes
    /// toward: 1.5 m centred 0.72 m crouched, 2.5 m centred 1.28 m standing. Queries hit what the player's controller
    /// collides with (MaskOf), never triggers.
    /// </summary>
    internal readonly struct Type05PlayerCapsule
    {
        private const float CrouchHeight = 1.5f;
        private const float CrouchCentre = 0.72f;
        private const float StandHeight = 2.5f;
        private const float StandCentre = 1.28f;

        // Below this length a sweep has nowhere to go.
        private const float MinSweep = 1e-4f;

        // Each layer's collision row read since the round began, and which layers those are.
        private static readonly int[] Rows = new int[32];
        private static uint _rowsRead;

        /// <summary>The capsule's radius in metres.</summary>
        public readonly float Radius;

        /// <summary>The layers the capsule's queries hit: MaskOf the player.</summary>
        public readonly int Mask;

        /// <summary>The height above the root of the bottom sphere's centre.</summary>
        public readonly float Bottom;

        /// <summary>The height above the root of the top sphere's centre.</summary>
        public readonly float Top;

        private Type05PlayerCapsule(float radius, float height, float centre, int mask)
        {
            Radius = radius;
            Bottom = centre - 0.5f * height + radius;
            Top = Mathf.Max(Bottom, centre + 0.5f * height - radius);
            Mask = mask;
        }

        /// <summary>The player's capsule as it is now: crouched or standing.</summary>
        public static Type05PlayerCapsule Of(PlayerControllerB player)
        {
            CharacterController controller = player.thisController;
            int mask = MaskOf(player);
            if (Type05VictimHold.IsLocal(player))
                return new Type05PlayerCapsule(controller.radius, controller.height, controller.center.y, mask);
            return player.isCrouching
                ? new Type05PlayerCapsule(controller.radius, CrouchHeight, CrouchCentre, mask)
                : new Type05PlayerCapsule(controller.radius, StandHeight, StandCentre, mask);
        }

        /// <summary>The player's capsule standing up, crouched or not.</summary>
        public static Type05PlayerCapsule Standing(PlayerControllerB player) =>
            new Type05PlayerCapsule(player.thisController.radius, StandHeight, StandCentre, MaskOf(player));

        /// <summary>The capsule at root overlaps the level.</summary>
        public bool Blocked(Vector3 root) =>
            Physics.CheckCapsule(root + Vector3.up * Bottom, root + Vector3.up * Top, Radius, Mask, QueryTriggerInteraction.Ignore);

        /// <summary>
        /// The capsule swept from root from to root to hits the level; hit.distance is how far it got. A capsule that
        /// starts inside a collider does not hit it.
        /// </summary>
        public bool Sweep(Vector3 from, Vector3 to, out RaycastHit hit)
        {
            Vector3 delta = to - from;
            float distance = delta.magnitude;
            if (distance < MinSweep)
            {
                hit = default;
                return false;
            }

            return Cast(from, delta / distance, distance, out hit);
        }

        /// <summary>The capsule swept from root along the unit direction for distance metres hits the level.</summary>
        public bool Cast(Vector3 root, Vector3 direction, float distance, out RaycastHit hit) =>
            Physics.CapsuleCast(root + Vector3.up * Bottom, root + Vector3.up * Top, Radius, direction, out hit, distance, Mask,
                QueryTriggerInteraction.Ignore);

        /// <summary>
        /// The layers the player's controller collides with: its layer's row of the collision matrix, read once a round.
        /// Every catch query uses it, so a probe sees what stops the player's own flight and walk.
        /// </summary>
        public static int MaskOf(PlayerControllerB player)
        {
            int layer = player.thisController.gameObject.layer;
            uint bit = 1u << layer;
            if ((_rowsRead & bit) == 0)
            {
                int mask = 0;
                for (int other = 0; other < 32; other++)
                {
                    if (!Physics.GetIgnoreLayerCollision(layer, other))
                        mask |= 1 << other;
                }

                Rows[layer] = mask;
                _rowsRead |= bit;
            }

            return Rows[layer];
        }

        /// <summary>The round reset: the next query reads the collision matrix again.</summary>
        public static void ForgetRows() => _rowsRead = 0;
    }
}
