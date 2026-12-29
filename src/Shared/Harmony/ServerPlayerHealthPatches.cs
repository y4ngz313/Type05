using System;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Feeds this plugin assembly's <see cref="ServerPlayerHealthTracker"/> from vanilla's player health RPCs and
    /// disconnect callback, and clears it at every round and session boundary through <see cref="RoundReset"/>.
    /// <para>
    /// Carries no <c>[HarmonyPatch]</c> attribute so <c>PatchAll</c> skips it; a plugin that needs effective
    /// remote-player health links this file and <c>Shared\Health\ServerPlayerHealth.cs</c> in its csproj and calls
    /// <see cref="Install"/> once at load.
    /// </para>
    /// </summary>
    internal static class ServerPlayerHealthPatches
    {
        private static readonly ServerPlayerHealthTracker Tracker = new ServerPlayerHealthTracker();
        private static bool _installed;

        /// <summary>What vanilla gives every player at a round start (<c>StartOfRound.ReviveDeadPlayers</c>).</summary>
        private const int FullHealth = 100;

        /// <summary>
        /// Patches the player health/death/disconnect hooks once per plugin assembly and registers round resets.
        /// Never throws: missing methods are reported through <paramref name="reportFailure"/>.
        /// </summary>
        internal static bool Install(Harmony harmony, Action<string> reportFailure)
        {
            RoundReset.RegisterRoundAndSession("server player health", Reset);
            RoundReset.Register(RoundPoint.SessionEnding, "server player health", Reset);

            if (_installed)
                return true;

            _installed = true;
            bool critical = Patch(harmony, typeof(PlayerControllerB), nameof(PlayerControllerB.MakeCriticallyInjuredClientRpc),
                nameof(MakeCriticallyInjuredClientRpcPostfix), reportFailure);
            bool heal = Patch(harmony, typeof(PlayerControllerB), nameof(PlayerControllerB.HealClientRpc),
                nameof(HealClientRpcPostfix), reportFailure);
            bool damage = Patch(harmony, typeof(PlayerControllerB), nameof(PlayerControllerB.DamagePlayerClientRpc),
                nameof(DamagePlayerClientRpcPostfix), reportFailure);
            bool kill = Patch(harmony, typeof(PlayerControllerB), "KillPlayerClientRpc",
                nameof(KillPlayerClientRpcPostfix), reportFailure);
            bool dc = Patch(harmony, typeof(StartOfRound), nameof(StartOfRound.OnPlayerDC),
                nameof(OnPlayerDCPostfix), reportFailure);
            return critical && heal && damage && kill && dc;
        }

        /// <summary>Server-side effective health of <paramref name="player"/> (0 when null).</summary>
        internal static int EffectiveHealth(PlayerControllerB player)
        {
            if (player == null)
                return 0;

            int slot = player.playerClientId <= int.MaxValue ? (int)player.playerClientId : -1;
            return Tracker.EffectiveHealth(
                slot,
                player.actualClientId,
                player.health,
                player.criticallyInjured,
                VictimRpc.IsVictimLocal(player));
        }

        /// <summary>Clears all tracked caps (round reset / session start / session end).</summary>
        internal static void Reset() => Tracker.Clear();

        private static bool IsServer()
        {
            NetworkManager network = NetworkManager.Singleton;
            return network != null && network.IsServer;
        }

        private static bool IsRemoteOnServer(PlayerControllerB player)
        {
            return player != null && IsServer() && !VictimRpc.IsVictimLocal(player);
        }

        private static int SlotOf(PlayerControllerB player)
        {
            return player != null && player.playerClientId <= int.MaxValue ? (int)player.playerClientId : -1;
        }

        private static void MakeCriticallyInjuredClientRpcPostfix(PlayerControllerB __instance)
        {
            if (!IsRemoteOnServer(__instance))
                return;

            Tracker.NoteCritical(SlotOf(__instance), __instance.actualClientId, __instance.health);
        }

        private static void HealClientRpcPostfix(PlayerControllerB __instance)
        {
            if (!IsRemoteOnServer(__instance))
                return;

            Tracker.NoteHealedFromCritical(SlotOf(__instance), __instance.actualClientId, __instance.health);
        }

        private static void DamagePlayerClientRpcPostfix(PlayerControllerB __instance, int newHealthAmount)
        {
            if (!IsRemoteOnServer(__instance))
                return;

            // On a host, Harmony's postfix runs at both Send and Execute stages; wait until DamageOnOtherClients
            // has written the synced health value before clearing any tracked cap.
            if (__instance.health == newHealthAmount)
                Tracker.NoteSyncedHealth(SlotOf(__instance), __instance.actualClientId);
        }

        private static void KillPlayerClientRpcPostfix(PlayerControllerB __instance)
        {
            if (!IsServer() || __instance == null)
                return;

            Tracker.ForgetSlot(SlotOf(__instance));
        }

        private static void OnPlayerDCPostfix(StartOfRound __instance, int playerObjectNumber)
        {
            if (!IsServer())
                return;

            Tracker.ForgetSlot(playerObjectNumber);

            // Vanilla also leaves the leaver's health and critical injury on the slot, so the next player in it would
            // read as hurt. OnPlayerDC returns early too, with the slot's player still in the game.
            PlayerControllerB[] players = __instance != null ? __instance.allPlayerScripts : null;
            if (players == null || playerObjectNumber < 0 || playerObjectNumber >= players.Length)
                return;

            PlayerControllerB left = players[playerObjectNumber];
            if (left == null || left.isPlayerControlled || left.isPlayerDead)
                return;

            left.health = FullHealth;
            left.criticallyInjured = false;
        }

        private static bool Patch(Harmony harmony, Type targetType, string methodName, string postfixName, Action<string> reportFailure)
        {
            try
            {
                MethodInfo original = AccessTools.DeclaredMethod(targetType, methodName);
                if (original == null)
                    throw new MissingMethodException(targetType.Name, methodName);

                harmony.Patch(
                    original,
                    postfix: new HarmonyMethod(typeof(ServerPlayerHealthPatches), postfixName));
                return true;
            }
            catch (Exception e)
            {
                try
                {
                    reportFailure?.Invoke($"Server player health hook failed for {targetType.Name}.{methodName}: {e}");
                }
                catch (Exception)
                {
                    // Install never throws into plugin load.
                }

                return false;
            }
        }
    }
}
