using HarmonyLib;
using Y4NGZType05.World;

namespace Y4NGZType05.Patches
{
    // A welded or sealing door that stands shut never opens; it may always shut. Each machine refuses the opens it
    // starts itself (a player's use, an enemy, a haunt or another mod toggling its own copy or marking it open), and
    // the host refuses an open at its server entry so it never reaches anyone. The host's ClientRpcs pass: the picture
    // open they carry arrives first, so the door no longer stands shut when the open state follows.

    // Every machine: each door gets its weld hold, measuring its closed leaf in the pose it spawned in.
    [HarmonyPatch(typeof(DoorLock), nameof(DoorLock.Awake))]
    internal static class Type05DoorAwakePatch
    {
        [HarmonyPostfix]
        private static void AwakePostfix(DoorLock __instance) => Type05WeldHold.Attach(__instance);
    }

    // Host: an enemy's open of a guarded, shut door, from the host or a client, is never sent on.
    [HarmonyPatch(typeof(DoorLock), nameof(DoorLock.OpenDoorAsEnemyServerRpc))]
    internal static class Type05DoorEnemyOpenRpcPatch
    {
        [HarmonyPrefix]
        private static bool OpenDoorAsEnemyServerRpcPrefix(DoorLock __instance) =>
            !__instance.IsServer || !Type05WeldHold.RefusesOpen(__instance);
    }

    // Every machine: an open state written under a guarded door's shut picture is refused, such as an enemy AI's own
    // call after its ServerRpc; the host's ClientRpc open follows its picture open and passes, and a close always does.
    [HarmonyPatch(typeof(DoorLock), nameof(DoorLock.OpenDoorAsEnemy))]
    internal static class Type05DoorEnemyOpenPatch
    {
        [HarmonyPrefix]
        private static bool OpenDoorAsEnemyPrefix(DoorLock __instance, bool setOpen) =>
            !setOpen || !Type05WeldHold.RefusesOpen(__instance);
    }

    // Every machine: a player's use of a guarded, shut door's picture does not open it; it may shut an open one.
    [HarmonyPatch(typeof(AnimatedObjectTrigger), nameof(AnimatedObjectTrigger.TriggerAnimation))]
    internal static class Type05DoorPicturePlayerPatch
    {
        [HarmonyPrefix]
        private static bool TriggerAnimationPrefix(AnimatedObjectTrigger __instance) => !Type05WeldHold.RefusesOpen(__instance);
    }

    // Every machine: an enemy's, a haunt's or another mod's toggle of a guarded, shut door's picture does not open it.
    [HarmonyPatch(typeof(AnimatedObjectTrigger), nameof(AnimatedObjectTrigger.TriggerAnimationNonPlayer))]
    internal static class Type05DoorPictureNonPlayerPatch
    {
        [HarmonyPrefix]
        private static bool TriggerAnimationNonPlayerPrefix(AnimatedObjectTrigger __instance) => !Type05WeldHold.RefusesOpen(__instance);
    }

    // Every machine: a local write that would show a guarded, shut door's picture open does nothing.
    [HarmonyPatch(typeof(AnimatedObjectTrigger), nameof(AnimatedObjectTrigger.SetBoolOnClientOnly))]
    internal static class Type05DoorPictureLocalPatch
    {
        [HarmonyPrefix]
        private static bool SetBoolOnClientOnlyPrefix(AnimatedObjectTrigger __instance, bool setTo) =>
            !setTo || !Type05WeldHold.RefusesOpen(__instance);
    }

    // Host: a picture open of a guarded door the host shows shut is not sent on. A client asked for it after opening
    // its own copy, so every client is told the host's picture again. The host's own opens pass: the host's picture
    // already shows them open when they get here.
    [HarmonyPatch(typeof(AnimatedObjectTrigger), "UpdateAnimServerRpc")]
    internal static class Type05DoorPictureRpcPatch
    {
        [HarmonyPrefix]
        private static bool UpdateAnimServerRpcPrefix(AnimatedObjectTrigger __instance, bool setBool)
        {
            if (!setBool || !__instance.IsServer || !Type05WeldHold.RefusesOpen(__instance))
                return true;
            Type05WeldHold.ResyncRefusedOpen(__instance);
            return false;
        }
    }
}
