using HarmonyLib;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Vanilla's private yaw fields on <c>EnemyAI</c> (#631), for a creature that sets its own
    /// rotation. Not part of the src/Shared glob: a plugin that uses it links this file in its
    /// csproj (it needs the 0Harmony reference). A missing field fails when the class is first
    /// used, as each creature's own copy did.
    /// </summary>
    internal static class VanillaEnemyYaw
    {
        /// <summary>The yaw vanilla's <c>EnemyAI.Update</c> eases a non-owner toward.</summary>
        internal static readonly AccessTools.FieldRef<EnemyAI, float> Target =
            AccessTools.FieldRefAccess<EnemyAI, float>("targetYRotation");

        /// <summary>The yaw vanilla's owner branch compares against before it sends a rotation.</summary>
        internal static readonly AccessTools.FieldRef<EnemyAI, float> Previous =
            AccessTools.FieldRefAccess<EnemyAI, float>("previousYRotation");
    }
}
