using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using Y4NGZType05.World;

namespace Y4NGZType05.Patches
{
    // Every Type-05 spawn on the server goes through the wake rules: a vanilla roll's vent spawn never
    // opens the vent, and a direct spawn is moved onto a dormant body or refused.
    [HarmonyPatch(typeof(RoundManager))]
    internal static class Type05SpawnPatches
    {
        [HarmonyPatch("AssignRandomEnemyToVent")]
        [HarmonyPostfix]
        private static void AssignRandomEnemyToVentPostfix(RoundManager __instance, EnemyVent vent, float spawnTime, bool __result)
        {
            if (__result && __instance.IsServer && vent != null && vent.enemyType == Plugin.Type05EnemyType)
                Type05Wake.OnRollPicked(__instance, vent, spawnTime);
        }

        // Last, so every other prefix (LethalLevelLoader caches the vent here) has run; a prefix that already
        // skipped the spawn is left alone.
        [HarmonyPatch(nameof(RoundManager.SpawnEnemyFromVent))]
        [HarmonyPrefix]
        [HarmonyPriority(Priority.Last)]
        private static bool SpawnEnemyFromVentPrefix(RoundManager __instance, EnemyVent vent, bool __runOriginal)
        {
            if (!__runOriginal || !__instance.IsServer || vent == null || vent.enemyType != Plugin.Type05EnemyType)
                return __runOriginal;

            Type05Wake.OnRollEmerged(__instance, vent);
            return false;
        }

        [HarmonyPatch(nameof(RoundManager.SpawnEnemyGameObject))]
        [HarmonyPrefix]
        private static bool SpawnEnemyGameObjectPrefix(RoundManager __instance, ref Vector3 spawnPosition, ref float yRot,
            int enemyNumber, EnemyType enemyType, ref NetworkObjectReference __result, bool __runOriginal)
        {
            if (!__runOriginal || !__instance.IsServer || Type05Wake.OwnSpawn || !IsType05(__instance, enemyNumber, enemyType))
                return __runOriginal;

            if (Type05Wake.OnForcedSpawn(ref spawnPosition, ref yRot))
                return true;

            // Refused: no robot is created, and the caller gets NGO's null reference.
            __result = new NetworkObjectReference((NetworkObject)null);
            return false;
        }

        // A decision still waiting once the spawn returns (or throws) was taken by no robot.
        [HarmonyPatch(nameof(RoundManager.SpawnEnemyGameObject))]
        [HarmonyFinalizer]
        private static void SpawnEnemyGameObjectFinalizer(RoundManager __instance)
        {
            if (Type05Wake.HasPending)
                Type05Wake.OnTakeOrphan(__instance);
        }

        // The type SpawnEnemyGameObject will create, when it is known before it runs: an explicit type wins,
        // then an index into the level's inside enemies; the random indices are not known.
        private static bool IsType05(RoundManager round, int enemyNumber, EnemyType enemyType)
        {
            if (enemyType != null)
                return enemyType == Plugin.Type05EnemyType;

            SelectableLevel level = round.currentLevel;
            return enemyNumber >= 0 && level != null && enemyNumber < level.Enemies.Count
                && level.Enemies[enemyNumber].enemyType == Plugin.Type05EnemyType;
        }
    }
}
