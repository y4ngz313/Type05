using System;
using System.Reflection;
using HarmonyLib;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Raises this plugin's <see cref="RoundReset"/> points from vanilla's <c>StartOfRound</c>.
    /// Not part of the src/Shared glob: a plugin that registers a reset links this file in its
    /// csproj (it needs the 0Harmony reference) and calls <see cref="Install"/> once at load.
    /// <para>
    /// The class carries no <c>[HarmonyPatch]</c> attribute on purpose. <c>PatchAll</c> over the
    /// plugin assembly therefore skips it, <see cref="Install"/> is the only way in, and a
    /// plugin can never apply it twice and run every reset twice.
    /// </para>
    /// <para>
    /// All three vanilla methods run on every machine. That matters: a patch on a method only
    /// the host runs, such as <c>StartOfRound.StartGame</c>, would never reset a client.
    /// </para>
    /// </summary>
    internal static class RoundResetPatches
    {
        private static bool _installed;

        /// <summary>
        /// The <c>StartOfRound</c> whose method raised the point now running, for a reset that
        /// reads its state; null outside a raise.
        /// </summary>
        internal static StartOfRound Raising { get; private set; }

        /// <summary>
        /// Patches the three <c>StartOfRound</c> methods, once per plugin assembly, and sends
        /// failed resets to <paramref name="reportFailure"/>. It never throws: a method it cannot
        /// patch is reported and the others are still patched. Returns false when any is missing.
        /// </summary>
        internal static bool Install(Harmony harmony, Action<string> reportFailure)
        {
            RoundReset.ReportFailuresTo(reportFailure);
            if (_installed)
                return true;

            _installed = true;
            bool start = Patch(harmony, "Start", nameof(StartPrefix), nameof(StartPostfix), reportFailure);
            bool revive = Patch(harmony, nameof(StartOfRound.ReviveDeadPlayers), nameof(ReviveDeadPlayersPrefix), nameof(ReviveDeadPlayersPostfix), reportFailure);
            bool destroy = Patch(harmony, nameof(StartOfRound.OnDestroy), nameof(OnDestroyPrefix), null, reportFailure);
            return start && revive && destroy;
        }

        // The method StartOfRound itself declares. An inherited one is refused: patching
        // NetworkBehaviour.OnDestroy would raise the point for every network object.
        private static bool Patch(Harmony harmony, string vanillaMethod, string prefix, string postfix, Action<string> reportFailure)
        {
            try
            {
                MethodInfo original = AccessTools.DeclaredMethod(typeof(StartOfRound), vanillaMethod);
                if (original == null)
                    throw new MissingMethodException(nameof(StartOfRound), vanillaMethod);

                harmony.Patch(
                    original,
                    prefix: prefix != null ? new HarmonyMethod(typeof(RoundResetPatches), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(RoundResetPatches), postfix) : null);
                return true;
            }
            catch (Exception e)
            {
                try
                {
                    reportFailure?.Invoke($"Round resets are not hooked to StartOfRound.{vanillaMethod}; state cleared there will leak: {e}");
                }
                catch (Exception)
                {
                    // Install never throws into the plugin's load.
                }

                return false;
            }
        }

        private static void StartPrefix(StartOfRound __instance) => Raise(__instance, RoundPoint.SessionStarting);

        private static void StartPostfix(StartOfRound __instance) => Raise(__instance, RoundPoint.SessionStarted);

        private static void ReviveDeadPlayersPrefix(StartOfRound __instance) => Raise(__instance, RoundPoint.PlayersReviving);

        private static void ReviveDeadPlayersPostfix(StartOfRound __instance) => Raise(__instance, RoundPoint.PlayersRevived);

        private static void OnDestroyPrefix(StartOfRound __instance) => Raise(__instance, RoundPoint.SessionEnding);

        private static void Raise(StartOfRound source, RoundPoint point)
        {
            // Restored, not cleared: a reset may run code that raises another point.
            StartOfRound outer = Raising;
            Raising = source;
            try
            {
                RoundReset.Raise(point);
            }
            finally
            {
                Raising = outer;
            }
        }
    }
}
