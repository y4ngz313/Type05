using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    internal static class VisibleThreatInsanity
    {
        // Comparable to vanilla's isolated indoor accumulation (0.8 * 0.6 units/s).
        // This is additive insanity, not the independent fear HUD or sanity-speed multiplier.
        private const float InsanityPerSecond = 0.5f;
        private const float SightWidth = 80f;
        private const int SightRange = 20;

        internal static void Tick(EnemyAI enemy, Vector3 sightPoint, float deltaTime)
        {
            if (enemy == null || !enemy.IsSpawned || !enemy.isActiveAndEnabled || enemy.isEnemyDead
                || !(deltaTime > 0f) || float.IsInfinity(deltaTime))
                return;

            StartOfRound round = StartOfRound.Instance;
            TimeOfDay time = TimeOfDay.Instance;
            if (round == null || time == null || !round.shipHasLanded || round.inShipPhase
                || round.shipIsLeaving || round.newGameIsLoading || round.allPlayersDead
                || !time.currentDayTimeStarted)
                return;

            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB player = game != null ? game.localPlayerController : null;
            // Vanilla's local-player gate excludes host-owned remote/dummy slots.
            if (player == null || !player.IsOwner || !player.isPlayerControlled || player.isPlayerDead
                || (player.IsServer && !player.isHostPlayerObject) || player.playerEye == null
                || player.isInsideFactory == enemy.isOutside
                || !(player.insanityLevel < player.maxInsanityLevel))
                return;

            // Vanilla checks root distance, eye facing and an unobstructed ray. No proximity
            // awareness: even a nearby creature behind the player must not contribute.
            if (!player.HasLineOfSightToPosition(sightPoint, SightWidth, SightRange, -1f))
                return;

            // Never lower an existing over-cap threat value. No retained state or cleanup writes:
            // visibility/lifecycle loss simply stops additions; vanilla still owns recovery/reset.
            player.insanityLevel = Mathf.Min(player.maxInsanityLevel,
                player.insanityLevel + InsanityPerSecond * deltaTime);
        }
    }
}
