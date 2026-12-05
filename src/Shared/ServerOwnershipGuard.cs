using BepInEx.Logging;
using Unity.Netcode;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Authority policy for every Anomalies creature: AI decisions run where
    /// <c>IsServer</c> is true, and the server keeps ownership of the NetworkObject
    /// so vanilla's <c>IsOwner</c> paths (base Update, KillEnemyOnOwnerClient,
    /// search routines) run on the same machine. Vanilla can move ownership with
    /// <c>ChangeOwnershipOfEnemy</c>; this guard moves it back once per hand-off.
    /// Call <see cref="Ensure"/> at the top of Update on the server.
    /// </summary>
    internal sealed class ServerOwnershipGuard
    {
        private ulong _reportedForeignOwner = ulong.MaxValue;

        internal void Ensure(EnemyAI enemy, ManualLogSource log)
        {
            if (!enemy.IsServer || !enemy.IsSpawned)
                return;

            ulong owner = enemy.OwnerClientId;
            if (owner == NetworkManager.ServerClientId)
            {
                _reportedForeignOwner = ulong.MaxValue;
                return;
            }

            // ChangeOwnership is synchronous on the server; a failure is an exception,
            // so retrying every frame would only repeat the error.
            if (_reportedForeignOwner == owner)
                return;

            _reportedForeignOwner = owner;
            log?.LogWarning($"[{enemy.GetType().Name}] NetworkObject owner moved to client {owner}; restoring server ownership.");
            enemy.NetworkObject.ChangeOwnership(NetworkManager.ServerClientId);

            // Vanilla's own bookkeeping, so its ChangeOwnershipOfEnemy guard sees the real owner.
            if (StartOfRound.Instance != null
                && StartOfRound.Instance.ClientPlayerList.TryGetValue(NetworkManager.ServerClientId, out int hostPlayerIndex))
            {
                enemy.currentOwnershipOnThisClient = hostPlayerIndex;
                enemy.ChangeEnemyOwnerClientRpc(hostPlayerIndex);
            }
        }
    }
}
