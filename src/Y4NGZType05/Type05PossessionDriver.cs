using BepInEx.Logging;
using Y4NGZMonsters.Shared.Possession;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    /// <summary>
    /// Type-05's Y4NGZCore possession driver (protocol 1). Registers through ExternalPossessionRegistrar so the plugin
    /// builds against Core 1.0.14+ and gracefully no-ops when Core is older than 1.0.20. Server callbacks steer Type-05
    /// under server authority; presentation callbacks supply uniform Channel 1 Green ghost-only outlines on dormant
    /// Type05Body props, instant TransferGeneration camera snaps and dynamic HUD tips.
    /// </summary>
    internal static class Type05PossessionDriver
    {
        internal const string EnemyTypeName = nameof(Type05AI);
        internal const string DisplayName = "Type-05";

        internal static ExternalPossessionDriver Create() => new ExternalPossessionDriver
        {
            EnemyTypeName = EnemyTypeName,
            DisplayName = DisplayName,
            OnPossessionTick = Tick,
            UsesGatedVanillaContactAttack = false,
            AllowsAutomaticVanillaContactAttack = false,
            // Type-05 keeps its own NavMeshAgent on release, so it handles standing smooth turns in place itself.
            SupportsIdleTurnInPlace = false,
            SuppressVanillaDoAIInterval = true,
            SuppressVanillaUpdate = false,
            DefaultOrbitDistance = Type05PossessionRules.CameraDistanceMetres,
            DefaultPivotHeight = Type05PossessionRules.CameraPivotHeightMetres,
            CanPossess = enemy => enemy is Type05AI robot && robot.CanBeAfterlifePossessed,
            OnPossessionStart = (enemy, enemyNetId, controllerClientId, serverNow) =>
                (enemy as Type05AI)?.BeginAfterlifePossession(serverNow),
            OnPossessionEnd = (enemy, enemyNetId) => (enemy as Type05AI)?.EndAfterlifePossession(),
            OnClientLeaseChanged = (enemy, enemyNetId, active) => (enemy as Type05AI)?.OnAfterlifeClientLeaseChanged(active),
            // Type-05 owns its own NavMeshAgent, root warps, wake/HoleWait carve holds, door ops and catches.
            SuspendOffNavMeshRelease = (enemy, enemyNetId) => enemy is Type05AI,
            SuspendSpecialAnimationRelease = (enemy, enemyNetId) => enemy is Type05AI,
            DeferAgentRestoreOnRelease = (enemy, enemyNetId) => enemy is Type05AI,
            TryGetCameraOverride = TryGetCameraOverride,
            BuildHudTips = BuildHudTips,
            CollectGhostOutlineTargets = CollectGhostOutlineTargets,
        };

        internal static void Register(ManualLogSource log)
        {
            ExternalPossessionRegistrar.TryRegister(Create(), message => log?.LogInfo(message), message => log?.LogWarning(message));
        }

        internal static void Unregister()
        {
            ExternalPossessionRegistrar.TryUnregister(EnemyTypeName);
        }

        private static void Tick(object enemy, ulong enemyNetId, ulong controllerClientId, float moveX, float moveY,
            float lookYaw, float lookPitch, int inputFlags, int auxAction, bool allowLethal, float serverNow, float dt)
        {
            (enemy as Type05AI)?.TickAfterlifePossession(moveX, moveY, lookYaw, lookPitch, inputFlags, auxAction, allowLethal, serverNow, dt);
        }

        private static bool TryGetCameraOverride(object enemy, out float pivotX, out float pivotY, out float pivotZ,
            out float pivotHeightOffset, out float desiredDistance, out bool snapImmediate)
        {
            if (enemy is Type05AI robot)
            {
                return robot.TryGetAfterlifeCameraOverride(
                    out pivotX,
                    out pivotY,
                    out pivotZ,
                    out pivotHeightOffset,
                    out desiredDistance,
                    out snapImmediate);
            }

            pivotX = 0f;
            pivotY = 0f;
            pivotZ = 0f;
            pivotHeightOffset = 0f;
            desiredDistance = 0f;
            snapImmediate = false;
            return false;
        }

        private static int BuildHudTips(object enemy, string primaryKey, string secondaryKey, string specialKey,
            string jumpKey, string freeLookKey, string leaveKey, string[] tipsBuffer, out int unaffordableMask)
        {
            unaffordableMask = 0;
            return enemy is Type05AI robot
                ? robot.BuildAfterlifeHudTips(primaryKey, secondaryKey, specialKey, freeLookKey, leaveKey, tipsBuffer, out unaffordableMask)
                : 0;
        }

        private static int CollectGhostOutlineTargets(object enemy, object[] rootsBuffer, out int outlineChannel)
        {
            outlineChannel = Type05PossessionRules.DormantBodyOutlineChannel;
            if (enemy is not Type05AI robot || rootsBuffer == null || rootsBuffer.Length == 0 || !robot.IsSpawned || robot.isEnemyDead)
                return 0;

            return Type05Body.CollectGhostOutlineRoots(robot.State.BodyIndex, rootsBuffer);
        }
    }
}
