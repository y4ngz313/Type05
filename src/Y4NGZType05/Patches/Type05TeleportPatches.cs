using GameNetcodeStuff;
using HarmonyLib;

namespace Y4NGZType05.Patches
{
    // Every machine: while vanilla's TeleportPlayer runs, the catch knows which player it moves, so a hold the teleport
    // ends leaves that player where the teleport puts them. The finalizer hands back the teleport it was nested in, also
    // when the teleport throws.
    [HarmonyPatch(typeof(PlayerControllerB), nameof(PlayerControllerB.TeleportPlayer))]
    internal static class Type05TeleportPatches
    {
        [HarmonyPrefix]
        private static void TeleportPlayerPrefix(PlayerControllerB __instance, out PlayerControllerB __state) =>
            __state = Type05VictimHold.BeginTeleport(__instance);

        [HarmonyFinalizer]
        private static void TeleportPlayerFinalizer(PlayerControllerB __state) => Type05VictimHold.EndTeleport(__state);
    }
}
