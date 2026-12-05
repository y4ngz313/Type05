using HarmonyLib;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05.Patches
{
    // The dormant start's round on StartOfRound: landing starts the wake window and departure closes the
    // rules. The round itself clears through Type05RoundResets below.
    [HarmonyPatch(typeof(StartOfRound))]
    internal static class Type05StartOfRoundPatches
    {
        [HarmonyPatch("OnShipLandedMiscEvents")]
        [HarmonyPostfix]
        private static void OnShipLandedMiscEventsPostfix(StartOfRound __instance)
        {
            if (__instance.IsServer)
                Type05Wake.OnLanded();
        }

        [HarmonyPatch("ShipLeave")]
        [HarmonyPostfix]
        private static void ShipLeavePostfix(StartOfRound __instance)
        {
            if (__instance.IsServer)
                Type05Wake.OnShipLeave();
        }
    }

    // The round's resets, through the shared RoundReset: the round clears in the end-of-round revive or when a
    // session starts, since quitting to the menu runs none of the round-end methods. Both run on every machine,
    // after vanilla's own method.
    internal static class Type05RoundResets
    {
        internal static void Register()
        {
            RoundReset.Register(RoundPoint.PlayersRevived, "round", EndOfRoundRevive);
            RoundReset.Register(RoundPoint.SessionStarted, "session", SessionStart);
        }

        // Only the end-of-round revive: EndOfGame clears RoundManager.bakedNavMesh on every machine before it
        // revives, and shipIsLeaving stays true until after it; every machine sets bakedNavMesh again once it
        // has generated the next level. A revive at any other time (loading, descent, landed, the ship leaving
        // before the level is cleaned up, orbit) leaves the round alone.
        private static void EndOfRoundRevive()
        {
            StartOfRound start = RoundResetPatches.Raising;
            RoundManager round = RoundManager.Instance;
            if (start != null && start.shipIsLeaving && round != null && !round.bakedNavMesh)
                Type05Bodies.Reset("revive", start.IsServer);
        }

        // Every machine forgets the last session, which it may have hosted before joining this one as a client,
        // and looks the spark up again.
        private static void SessionStart()
        {
            StartOfRound start = RoundResetPatches.Raising;
            Type05Body.ForgetSpark();
            Type05Bodies.Reset("session", start != null && start.IsServer, sessionStart: true);
        }
    }
}
