using System.Collections.Generic;
using GameNetcodeStuff;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Reference-counted owner of a player's <c>disableLookInput</c> and
    /// <c>disableMoveInput</c> on the machine that controls that player. Several
    /// holders can lock one player; the flags return to false only when the last
    /// holder releases. Adoption contract:
    /// <list type="number">
    /// <item>Call <see cref="Acquire"/> once when a lock begins, on the player's own
    /// machine. It refuses (returns false, touches nothing) when the flags are
    /// already set by something this registry does not know about; the creature
    /// must then not take control of the player.</item>
    /// <item>Re-asserting the flags every frame while holding is allowed; never
    /// snapshot the flags and never write a snapshot back.</item>
    /// <item>Call <see cref="Release"/> on every way out. It is a no-op for a holder
    /// that does not hold, so repeated or late releases are safe.</item>
    /// <item>Call <see cref="ClearAll"/> from the plugin's round reset (RoundReset.cs) at a
    /// session start, where no hold is live. At a revive, call it only after releasing every
    /// live hold: vanilla <c>StartOfRound.ReviveDeadPlayers</c> clears both flags only for
    /// the players it reaches.</item>
    /// </list>
    /// Every plugin assembly compiles its own copy of this class (src/Directory.Build.props),
    /// so the registry is per assembly: a lock taken by another Y4NGZ creature, another mod,
    /// or vanilla's Masked reads as <see cref="IsHeldExternally"/>. That keeps two
    /// creatures from ever holding one player at once, which is what stops one of them
    /// restoring the other's lock and leaving the player unable to look or move.
    /// </summary>
    internal static class PlayerInputLock
    {
        // Keyed by playerClientId (the allPlayerScripts slot). Lists are kept and
        // cleared rather than removed, so a slot's list is allocated once per session.
        private static readonly Dictionary<ulong, List<string>> Holders = new Dictionary<ulong, List<string>>();

        /// <summary>
        /// Adds <paramref name="holder"/> and sets both flags. Returns false and does
        /// nothing when the player is <see cref="IsHeldExternally"/>. Idempotent for a
        /// holder that already holds.
        /// </summary>
        internal static bool Acquire(PlayerControllerB player, string holder)
        {
            if (player == null || string.IsNullOrEmpty(holder))
                return false;

            List<string> holders = HoldersOf(player, create: true);
            if (!holders.Contains(holder))
            {
                if (holders.Count == 0 && FlagsSet(player))
                    return false;

                holders.Add(holder);
            }

            player.disableLookInput = true;
            player.disableMoveInput = true;
            return true;
        }

        /// <summary>
        /// Removes <paramref name="holder"/>; writes both flags false only when no
        /// holder remains. Does nothing for a holder that does not hold.
        /// </summary>
        internal static void Release(PlayerControllerB player, string holder)
        {
            if (player == null)
                return;

            List<string> holders = HoldersOf(player, create: false);
            if (holders == null || !holders.Remove(holder))
                return;

            if (holders.Count > 0)
                return;

            player.disableLookInput = false;
            player.disableMoveInput = false;
        }

        /// <summary>True while <paramref name="holder"/> holds <paramref name="player"/>.</summary>
        internal static bool IsHeld(PlayerControllerB player, string holder)
        {
            List<string> holders = player != null ? HoldersOf(player, create: false) : null;
            return holders != null && holders.Contains(holder);
        }

        /// <summary>
        /// True when either flag is already set and no holder in this registry set it:
        /// another creature, another mod or a vanilla enemy has the player.
        /// </summary>
        internal static bool IsHeldExternally(PlayerControllerB player)
        {
            if (player == null || !FlagsSet(player))
                return false;

            List<string> holders = HoldersOf(player, create: false);
            return holders == null || holders.Count == 0;
        }

        /// <summary>
        /// Forgets every holder. Round reset only; the flags are left to vanilla, so a hold
        /// that is still live when this runs can no longer give its flags back.
        /// </summary>
        internal static void ClearAll()
        {
            foreach (List<string> holders in Holders.Values)
                holders.Clear();
        }

        private static bool FlagsSet(PlayerControllerB player)
            => player.disableLookInput || player.disableMoveInput;

        private static List<string> HoldersOf(PlayerControllerB player, bool create)
        {
            if (Holders.TryGetValue(player.playerClientId, out List<string> holders))
                return holders;
            if (!create)
                return null;

            holders = new List<string>(2);
            Holders[player.playerClientId] = holders;
            return holders;
        }
    }
}
