using HarmonyLib;
using Y4NGZType05.World;

namespace Y4NGZType05.Patches
{
    // The dormant start's round on RoundManager: bodies stand once the interior exists, the round
    // clears when the leaving ship despawns the level's enemies, and a held mind wakes on time.
    [HarmonyPatch(typeof(RoundManager))]
    internal static class Type05RoundManagerPatches
    {
        // Every machine, inside FinishGeneratingNewLevelClientRpc after every peer finished generating and DawnLib /
        // spawn-list mods have updated currentLevel.Enemies; Place acts on the server only.
        [HarmonyPatch("RefreshEnemiesList")]
        [HarmonyPostfix]
        [HarmonyPriority(Priority.Last)]
        private static void RefreshEnemiesListPostfix(RoundManager __instance)
        {
            Type05Bodies.Place(__instance);
        }

        [HarmonyPatch(nameof(RoundManager.UnloadSceneObjectsEarly))]
        [HarmonyPostfix]
        private static void UnloadSceneObjectsEarlyPostfix(RoundManager __instance)
        {
            if (__instance.IsServer)
                Type05Bodies.Reset("unload", isServer: true);
        }

        [HarmonyPatch("Update")]
        [HarmonyPostfix]
        private static void UpdatePostfix(RoundManager __instance)
        {
            if (__instance.IsServer)
                Type05Wake.Tick(__instance);
        }
    }
}
