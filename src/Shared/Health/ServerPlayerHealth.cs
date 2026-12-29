using System;
using System.Collections.Generic;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Server-side effective health tracker for remote players.
    /// <para>
    /// Vanilla <c>PlayerControllerB.DamagePlayer</c> skips <c>DamagePlayerServerRpc</c> on the hit that drops a
    /// non-host player below 10 HP, sending only <c>MakeCriticallyInjuredServerRpc</c> (which leaves
    /// <c>player.health</c> on the host stuck at its pre-critical value, e.g. 45..100). Passive regeneration then
    /// clears <c>criticallyInjured</c> via <c>HealClientRpc</c> at 20 HP without syncing <c>health</c> back to the
    /// host either.
    /// </para>
    /// <para>
    /// This tracker records the upper bound implied by <c>MakeCriticallyInjuredClientRpc</c> (&lt;= 9 HP) and
    /// <c>HealClientRpc</c> (20 HP) per slot+client, clears it when <c>DamagePlayerClientRpc</c> syncs a real
    /// value, when another mod updates <c>player.health</c> directly, on death/disconnect, or on round reset, and
    /// leaves local players (host / host dummy) untouched. Pure C#, so regression suites link it directly.
    /// </para>
    /// </summary>
    internal sealed class ServerPlayerHealthTracker
    {
        /// <summary>
        /// Vanilla triggers <c>MakeCriticallyInjured(true)</c> when <c>health &lt; 10</c> without syncing
        /// <c>health</c>, so the player's true health is at most 9.
        /// </summary>
        internal const int CriticalHealthCap = 9;

        /// <summary>
        /// Vanilla's passive regeneration clears critical injury via <c>HealClientRpc</c> when <c>health</c>
        /// reaches 20 without syncing <c>health</c>, so post-heal true health is 20.
        /// </summary>
        internal const int PostHealHealthCap = 20;

        private enum CapKind : byte
        {
            Critical = 1,
            HealedFromCritical = 2,
        }

        private readonly struct SlotCap
        {
            internal readonly ulong ClientId;
            internal readonly CapKind Kind;
            internal readonly int ObservedRawHealth;

            internal SlotCap(ulong clientId, CapKind kind, int observedRawHealth)
            {
                ClientId = clientId;
                Kind = kind;
                ObservedRawHealth = observedRawHealth;
            }
        }

        private readonly Dictionary<int, SlotCap> _caps = new Dictionary<int, SlotCap>();

        /// <summary>Host saw <c>MakeCriticallyInjuredClientRpc</c> for a remote player.</summary>
        internal void NoteCritical(int slot, ulong clientId, int rawHealth)
        {
            if (slot < 0)
                return;

            _caps[slot] = new SlotCap(clientId, CapKind.Critical, rawHealth);
        }

        /// <summary>Host saw <c>HealClientRpc</c> (critical injury cleared at 20 HP) for a remote player.</summary>
        internal void NoteHealedFromCritical(int slot, ulong clientId, int rawHealth)
        {
            if (slot < 0)
                return;

            _caps[slot] = new SlotCap(clientId, CapKind.HealedFromCritical, rawHealth);
        }

        /// <summary>Host applied <c>DamagePlayerClientRpc</c>, which synced the remote player's exact health.</summary>
        internal void NoteSyncedHealth(int slot, ulong clientId)
        {
            if (slot < 0)
                return;

            if (_caps.TryGetValue(slot, out SlotCap entry) && entry.ClientId == clientId)
                _caps.Remove(slot);
        }

        /// <summary>Host saw the slot's player die or disconnect; any later occupant starts clean.</summary>
        internal void ForgetSlot(int slot)
        {
            if (slot < 0)
                return;

            _caps.Remove(slot);
        }

        /// <summary>Round or session boundary: every tracked cap goes.</summary>
        internal void Clear()
        {
            _caps.Clear();
        }

        /// <summary>
        /// Best server-side estimate of a player's current health. Local players (host / host dummy) always keep
        /// their exact <paramref name="rawHealth"/>. Remote players respect tracked critical (&lt;= 9) and
        /// post-heal (20) caps until a synced health update, a direct raw-health change by another mod/revive,
        /// a different client occupying the slot, death, disconnect, or round reset invalidates them, and any
        /// remote player with <paramref name="criticallyInjured"/> set always reads at most
        /// <see cref="CriticalHealthCap"/>.
        /// </summary>
        internal int EffectiveHealth(int slot, ulong clientId, int rawHealth, bool criticallyInjured, bool isLocal)
        {
            if (isLocal || rawHealth <= 0)
                return rawHealth;

            int effective = rawHealth;
            if (slot >= 0 && _caps.TryGetValue(slot, out SlotCap entry))
            {
                if (entry.ClientId != clientId || entry.ObservedRawHealth != rawHealth)
                {
                    _caps.Remove(slot);
                }
                else if (entry.Kind == CapKind.Critical)
                {
                    effective = Math.Min(effective, CriticalHealthCap);
                }
                else
                {
                    effective = PostHealHealthCap;
                }
            }

            if (criticallyInjured && effective > CriticalHealthCap)
                effective = CriticalHealthCap;

            return effective;
        }
    }
}
