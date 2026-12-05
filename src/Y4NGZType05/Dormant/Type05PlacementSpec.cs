using System;

namespace Y4NGZType05
{
    /// <summary>The Core placement role a rule asks for; the member names match Y4NGZCore's InteriorPlacementRole members the adapter passes.</summary>
    internal enum Type05CoreRole : byte
    {
        LargeFloorFixtureBackToWall = 0,
        FreeStandingFloorProp = 1,
    }

    /// <summary>The footprint, clearances and role the adapter hands Core to find a spot for one body. Metres.</summary>
    internal readonly struct Type05PlacementSpec
    {
        /// <summary>Added to the stand height so the probe clears the head.</summary>
        public const float HeadroomMarginMeters = 0.1f;

        /// <summary>The Core back-to-wall body probe starts this far above the pose.</summary>
        public const float BackToWallProbeBaseMeters = 0.05f;

        /// <summary>The share of the footprint height that makes the probe's half height.</summary>
        public const float BackToWallProbeHeightShare = 0.46f;

        public const float BackToWallProbeMinHalfHeight = 0.45f;
        public const float BackToWallProbeMaxHalfHeight = 1.8f;
        public const float BackToWallFrontClearanceMeters = 1.0f;
        public const float BackToWallInteractionHeightMeters = 1.0f;

        public readonly Type05CoreRole Role;
        public readonly float Width;
        public readonly float Height;
        public readonly float Depth;
        public readonly float BackOffset;
        public readonly float FrontClearance;
        public readonly float InteractionHeight;
        public readonly bool RequireDoorwayApproachPath;

        private Type05PlacementSpec(Type05CoreRole role, float width, float height, float depth, float backOffset, float frontClearance, float interactionHeight)
        {
            Role = role;
            Width = width;
            Height = height;
            Depth = depth;
            BackOffset = backOffset;
            FrontClearance = frontClearance;
            InteractionHeight = interactionHeight;
            RequireDoorwayApproachPath = true;
        }

        /// <summary>
        /// BackToWall: a bodyDiameter square footprint against a wall, tall enough that Core's body probe reaches
        /// standHeight plus the headroom margin; when that target lies above the probe's highest top (3.65 m) the
        /// height still follows the formula and the probe stops at 3.65 m. FreeStanding: the stand height itself
        /// (Core then demands a ceiling of FreeStandingCeiling and a clear box of that height).
        /// </summary>
        public static Type05PlacementSpec For(Type05PlacementRule rule, float standHeight, float bodyDiameter)
        {
            if (rule == Type05PlacementRule.BackToWall)
            {
                float height = (standHeight + HeadroomMarginMeters - BackToWallProbeBaseMeters) / (2f * BackToWallProbeHeightShare);
                return new Type05PlacementSpec(
                    Type05CoreRole.LargeFloorFixtureBackToWall, bodyDiameter, height, bodyDiameter,
                    bodyDiameter / 2f, BackToWallFrontClearanceMeters, BackToWallInteractionHeightMeters);
            }

            return new Type05PlacementSpec(Type05CoreRole.FreeStandingFloorProp, bodyDiameter, standHeight, bodyDiameter, 0f, 0f, 0f);
        }

        /// <summary>
        /// The top of Core's back-to-wall body probe above the pose, for a footprint of this height. It mirrors
        /// Y4NGZCore 1.0.11 PlacementValidator: half height h = Clamp(height * 0.46, 0.45, 1.8), the box spanning
        /// 0.05 m to 0.05 + 2h above the pose.
        /// </summary>
        public static float BackToWallProbeTop(float footprintHeight)
        {
            float halfHeight = Math.Clamp(footprintHeight * BackToWallProbeHeightShare, BackToWallProbeMinHalfHeight, BackToWallProbeMaxHalfHeight);
            return BackToWallProbeBaseMeters + 2f * halfHeight;
        }

        /// <summary>Core's minimum ceiling height for a free-standing prop of this height.</summary>
        public static float FreeStandingCeiling(float footprintHeight) => Math.Max(2f, footprintHeight + 0.5f);
    }
}
