using System;
using System.Reflection;
using BepInEx.Logging;
using GameNetcodeStuff;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Worn protection from Better Armory, asked by reflection so a creature loads and runs without it: a ward keeps
    /// a haunt from taking its wearer, and a hiding piece keeps a machine from seeing them. Without Better Armory, or
    /// with one that has no version 1 of <c>BetterArmory.PlayerProtectionApi</c>, every answer is false. The first
    /// question comes from a spawned creature, after every plugin has loaded.
    /// </summary>
    internal static class ArmoryProtection
    {
        private const string PluginGuid = "com.y4ngz.betterarmory";
        private const string ApiType = "BetterArmory.PlayerProtectionApi";
        private const int ApiVersion = 1;

        private static Func<PlayerControllerB, bool> _shielded, _useSave, _hide;
        private static bool _resolved, _failed;

        /// <summary>
        /// A haunt cannot take this player now. Costs nothing: ask it when choosing whom to haunt, and pass the
        /// player over while anybody else can be chosen.
        /// </summary>
        internal static bool IsShieldedFromHaunting(PlayerControllerB player, ManualLogSource log) => Ask(ref _shielded, player, log);

        /// <summary>
        /// Call once, on one machine, at the point of no return: the haunt would take this player now. True: the
        /// player is shielded and must be let go; the host counts one save of the piece.
        /// </summary>
        internal static bool TryUseHauntSave(PlayerControllerB player, ManualLogSource log) => Ask(ref _useSave, player, log);

        /// <summary>
        /// Call when a machine has this player in range and in sight, as often as it looks. True: it must not see
        /// them, and the piece's battery drains while such calls come. Sight only: touch and sound still reach them.
        /// </summary>
        internal static bool TryHideFromMachine(PlayerControllerB player, ManualLogSource log) => Ask(ref _hide, player, log);

        // By reference, because the first question binds the field it is about to read. A question that throws
        // answers no that once and is asked again next time; the log names the first failure.
        private static bool Ask(ref Func<PlayerControllerB, bool> question, PlayerControllerB player, ManualLogSource log)
        {
            if (!_resolved)
                Resolve(log);
            if (question == null || player == null)
                return false;

            try
            {
                return question(player);
            }
            catch (Exception e)
            {
                if (!_failed)
                {
                    _failed = true;
                    log.LogWarning("A Better Armory protection question failed: " + e.GetBaseException().Message);
                }

                return false;
            }
        }

        private static void Resolve(ManualLogSource log)
        {
            _resolved = true;
            if (!LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly armory))
                return;

            try
            {
                Type api = armory.GetType(ApiType);
                if (!(api?.GetField("Version")?.GetRawConstantValue() is int version) || version != ApiVersion)
                {
                    log.LogInfo($"Better Armory has no worn protection this build can ask (PlayerProtectionApi version {ApiVersion}).");
                    return;
                }

                _shielded = Bind(api, "IsShieldedFromHaunting");
                _useSave = Bind(api, "TryUseHauntSave");
                _hide = Bind(api, "TryHideFromMachine");
            }
            catch (Exception e)
            {
                _shielded = _useSave = _hide = null;
                log.LogWarning("Better Armory's worn protection is unavailable: " + e.GetBaseException().Message);
            }
        }

        private static Func<PlayerControllerB, bool> Bind(Type api, string name) =>
            (Func<PlayerControllerB, bool>)Delegate.CreateDelegate(
                typeof(Func<PlayerControllerB, bool>), api.GetMethod(name, new[] { typeof(PlayerControllerB) }));
    }
}
