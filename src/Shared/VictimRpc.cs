using GameNetcodeStuff;
using Unity.Netcode;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// How a victim-targeted ClientRpc is addressed. Vanilla compares the slot
    /// index (<see cref="PlayerControllerB.playerClientId"/>); NGO addresses
    /// clients by <see cref="PlayerControllerB.actualClientId"/>. Never compare a
    /// value against both: after a leave/rejoin one player's slot index can equal
    /// another player's NGO client id and both machines apply the hit.
    ///
    /// Two conventions live here, each self-consistent. The NGO-id one
    /// (<see cref="TargetOnly"/>, <see cref="IsLocalVictim"/>,
    /// <see cref="FromActualClientId"/>) carries <c>actualClientId</c> and
    /// can only ever reach the local player. The slot one
    /// (<see cref="TargetOwner"/>, <see cref="LocalVictimFromSlot"/>,
    /// <see cref="SenderOwnsSlot"/>) carries the slot, is addressed to the slot's
    /// <c>OwnerClientId</c>, and the receiver resolves the slot and checks
    /// <see cref="IsVictimLocal"/>; it also reaches a host dummy, whose
    /// <c>actualClientId</c> is the host's own and so cannot tell the two apart.
    /// </summary>
    internal static class VictimRpc
    {
        private static readonly ulong[] SingleTarget = new ulong[1];

        /// <summary>
        /// ClientRpcParams that deliver only to the machine controlling
        /// <paramref name="victim"/>. Reuses one buffer: NGO copies the target
        /// list while serialising, so the params must be consumed by the RPC call
        /// they were built for.
        /// </summary>
        internal static ClientRpcParams TargetOnly(PlayerControllerB victim)
        {
            SingleTarget[0] = victim.actualClientId;
            return new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = SingleTarget },
            };
        }

        /// <summary>True when the local player is the NGO client <paramref name="actualClientId"/>.</summary>
        internal static bool IsLocalVictim(ulong actualClientId)
        {
            PlayerControllerB local = GameNetworkManager.Instance?.localPlayerController;
            return local != null && local.actualClientId == actualClientId;
        }

        /// <summary>Player in slot <paramref name="playerSlot"/>, or null when the slot is out of range.</summary>
        internal static PlayerControllerB FromSlot(int playerSlot)
        {
            PlayerControllerB[] players = StartOfRound.Instance?.allPlayerScripts;
            if (players == null || playerSlot < 0 || playerSlot >= players.Length)
                return null;
            return players[playerSlot];
        }

        /// <summary>Player owned by NGO client <paramref name="actualClientId"/>, or null.</summary>
        internal static PlayerControllerB FromActualClientId(ulong actualClientId)
        {
            PlayerControllerB[] players = StartOfRound.Instance?.allPlayerScripts;
            if (players == null)
                return null;
            for (int i = 0; i < players.Length; i++)
            {
                PlayerControllerB player = players[i];
                if (player != null && player.actualClientId == actualClientId
                    && (player.isPlayerControlled || player.isPlayerDead))
                {
                    return player;
                }
            }
            return null;
        }

        /// <summary>
        /// True on the host for a host dummy: a spare slot the server owns and
        /// keeps controlled with no human behind it. Holds only while the dummy is
        /// alive, because its death clears <c>isPlayerControlled</c>; anything that
        /// must undo dummy-only work after that death records the dummy up front.
        /// Without a known local player nothing is a dummy, because the host's own
        /// player could not be told apart from one.
        /// </summary>
        internal static bool IsHostDummy(PlayerControllerB player)
        {
            if (player == null)
                return false;

            NetworkManager network = NetworkManager.Singleton;
            if (network == null || !network.IsServer || !player.IsOwner || !player.isPlayerControlled)
                return false;

            GameNetworkManager game = GameNetworkManager.Instance;
            return game != null && game.localPlayerController != null && player != game.localPlayerController;
        }

        /// <summary>
        /// True when this machine is the one that applies effects to
        /// <paramref name="player"/>: its own local player, or on the host a living
        /// host dummy. The receiver-side check of the slot convention.
        /// </summary>
        internal static bool IsVictimLocal(PlayerControllerB player)
        {
            if (player == null)
                return false;

            GameNetworkManager game = GameNetworkManager.Instance;
            return (game != null && player == game.localPlayerController) || IsHostDummy(player);
        }

        /// <summary>
        /// ClientRpcParams that deliver only to the machine owning
        /// <paramref name="victim"/>'s slot: the player's own client, or the
        /// server for a host dummy. Pair it with the slot as the payload and
        /// <see cref="LocalVictimFromSlot"/> on the receiver. Reuses the
        /// <see cref="TargetOnly"/> buffer under the same rule: consume the params
        /// in the RPC call they were built for.
        /// </summary>
        internal static ClientRpcParams TargetOwner(PlayerControllerB victim)
        {
            SingleTarget[0] = victim.OwnerClientId;
            return new ClientRpcParams
            {
                Send = new ClientRpcSendParams { TargetClientIds = SingleTarget },
            };
        }

        /// <summary>
        /// The player in <paramref name="playerSlot"/> when this machine is the one
        /// that applies effects to it (<see cref="IsVictimLocal"/>), else null.
        /// Slots past int range (a no-player sentinel) never wrap into a real slot.
        /// </summary>
        internal static PlayerControllerB LocalVictimFromSlot(ulong playerSlot)
        {
            if (playerSlot > int.MaxValue)
                return null;

            PlayerControllerB player = FromSlot((int)playerSlot);
            return IsVictimLocal(player) ? player : null;
        }

        /// <summary>
        /// True when NGO client <paramref name="senderClientId"/> owns
        /// <paramref name="player"/>'s slot, so a ServerRpc about that player came
        /// from the machine that applies its effects (the server, for a host dummy).
        /// </summary>
        internal static bool SenderOwnsSlot(ulong senderClientId, PlayerControllerB player)
        {
            return player != null && player.OwnerClientId == senderClientId;
        }
    }
}
