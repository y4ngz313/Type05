using System;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;

namespace Y4NGZMonsters.Shared
{
    /// <summary>The creatures that slow a player, outermost patches first. Two never share a value.</summary>
    internal enum SpeedFactorLayer
    {
        Anklager = 0,
        BoiledOne = 1,
    }

    /// <summary>
    /// A creature's slow on a player's walk that is never stored: <c>movementSpeed</c> is multiplied right before
    /// <c>PlayerControllerB.Update</c> and given back when it is done. Vanilla reads the field nowhere else, so the
    /// player walks, sprints and crouches as slowly as with a stored slow. Everything outside that call sees the
    /// player's own speed, so nothing that saves the speed and writes it back later can keep the slow.
    /// <para>
    /// The speed goes back twice. First in a postfix ahead of other mods' postfixes, so one that changes the speed
    /// there (Lategame Upgrades' boombox boost) changes the player's own. Then in a finalizer behind other mods'
    /// finalizers: Better Armory's shield, hammer and freeze save the speed inside this slow, at normal priority,
    /// and write the slowed value back in theirs. The finalizer also covers an Update that throws.
    /// </para>
    /// <para>
    /// This file is compiled into each creature's own assembly, so every creature brings its own patches. They must
    /// nest whatever the load order: the first to save is the last to give back. Harmony runs the higher priority
    /// first in all three groups, so an outer layer has the higher prefix priority and the lower ones after it.
    /// </para>
    /// <para>
    /// Carries no <c>[HarmonyPatch]</c> attribute so <c>PatchAll</c> skips it; a creature that slows links this file
    /// in its csproj and calls <see cref="Install"/> once at load.
    /// </para>
    /// </summary>
    internal static class PlayerSpeedFactor
    {
        private static Func<PlayerControllerB, float> _factorOf;

        // The player whose Update runs with the slowed speed, if any. No player's Update runs inside another's.
        private static PlayerControllerB _slowed;
        private static float _own;
        private static float _written;

        /// <summary>
        /// Multiplies every player's walk by <paramref name="factorOf"/>, asked before each of its Updates; 1 or more
        /// leaves the player alone. Never throws: a failure is reported and the slow then does nothing.
        /// </summary>
        internal static bool Install(
            Harmony harmony, SpeedFactorLayer layer, Func<PlayerControllerB, float> factorOf, Action<string> reportFailure)
        {
            try
            {
                MethodInfo update = AccessTools.DeclaredMethod(typeof(PlayerControllerB), "Update");
                if (update == null)
                    throw new MissingMethodException(nameof(PlayerControllerB), "Update");

                _factorOf = factorOf;
                harmony.Patch(
                    update,
                    prefix: new HarmonyMethod(typeof(PlayerSpeedFactor), nameof(Slow)) { priority = Priority.First - (int)layer },
                    postfix: new HarmonyMethod(typeof(PlayerSpeedFactor), nameof(GiveBack)) { priority = Priority.VeryHigh + (int)layer },
                    finalizer: new HarmonyMethod(typeof(PlayerSpeedFactor), nameof(Finish)) { priority = Priority.Last + (int)layer });
                return true;
            }
            catch (Exception e)
            {
                reportFailure?.Invoke($"The player slow could not be installed: {e}");
                return false;
            }
        }

        private static void Slow(PlayerControllerB __instance)
        {
            _slowed = null;
            float factor = _factorOf(__instance);
            if (!(factor < 1f))
                return;

            _slowed = __instance;
            _own = __instance.movementSpeed;
            _written = _own * factor;
            __instance.movementSpeed = _written;
        }

        private static void GiveBack(PlayerControllerB __instance)
        {
            if (ReferenceEquals(_slowed, __instance))
                __instance.movementSpeed = _own;
        }

        private static void Finish(PlayerControllerB __instance)
        {
            if (!ReferenceEquals(_slowed, __instance))
                return;

            _slowed = null;
            // Any other value is what a postfix made of the player's own speed.
            if (__instance.movementSpeed == _written)
                __instance.movementSpeed = _own;
        }
    }
}
