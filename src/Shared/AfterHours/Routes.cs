using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace AfterHours
{
    internal static class Routes
    {
        // Living controlled players, including Debug Tools host dummies. Catches address players by
        // slot (playerClientId) so a host dummy never collides with the host's own NGO client id.
        // Vanilla's disconnectedMidGame is never read: it is never cleared, and whoever joins next in that slot has it too.
        internal static bool Alive(PlayerControllerB p) => p && !p.isPlayerDead && p.isPlayerControlled;
        // A player who left: a disconnect clears both flags, a death only one.
        internal static bool Left(PlayerControllerB p) => !p.isPlayerControlled && !p.isPlayerDead;
        internal static bool Inside(PlayerControllerB p) => Alive(p) && p.isInsideFactory;
        // Whom an enemy may pick, chase or strike: vanilla's rule without its zones, which the routes here replace.
        // A mod that patches that rule (Hung to Dry's wrapped players, Debug Tools' mob ignore) keeps its players out.
        private static readonly System.Func<EnemyAI, PlayerControllerB, bool> VanillaTargetable = (enemy, p) =>
            enemy.PlayerIsTargetable(p, cannotBeInShip: false, overrideInsideFactoryCheck: true, checkForMineshaftStartTile: false);
        internal static bool Targetable(EnemyAI enemy, PlayerControllerB p) => Rules.MayTarget(Alive(p), enemy, p, VanillaTargetable);
        internal static bool IsLocalPlayer(PlayerControllerB p)
        {
            var local = GameNetworkManager.Instance?.localPlayerController;
            return p && local && ReferenceEquals(p, local);
        }
        internal static Vector3 Eye(PlayerControllerB p) =>
            p && p.gameplayCamera ? p.gameplayCamera.transform.position : (p ? p.transform.position + Vector3.up * 1.55f : Vector3.zero);
        // Resolves a player slot (playerClientId) to a living player, including host dummies.
        internal static PlayerControllerB Slot(ulong slot)
        {
            if (slot > int.MaxValue) return null;
            var player = VictimRpc.FromSlot((int)slot);
            return Alive(player) && player.playerClientId == slot ? player : null;
        }
        // Resolves an NGO ServerRpc sender client id to its human player (never a host dummy).
        internal static PlayerControllerB Sender(ulong sender)
        {
            var player = VictimRpc.FromActualClientId(sender);
            return Alive(player) && !VictimRpc.IsHostDummy(player) && player.OwnerClientId == sender ? player : null;
        }

        internal static bool Clear(Vector3 a, Vector3 b) =>
            !Physics.Linecast(a, b, StartOfRound.Instance.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore);

        internal static bool Sample(Vector3 pos, float radius, out Vector3 nav)
        {
            bool ok = NavMesh.SamplePosition(pos, out NavMeshHit hit, radius, NavMesh.AllAreas);
            nav = hit.position;
            return ok;
        }

        internal static bool Complete(Vector3 from, Vector3 to)
        {
            var path = new NavMeshPath();
            return NavMesh.CalculatePath(from, to, NavMesh.AllAreas, path) && path.status == NavMeshPathStatus.PathComplete;
        }

#if ENSEMBLE
        // Only a flashlight held in the hands and switched on counts. Type 2 is the laser pointer.
        private static bool Shining(PlayerControllerB p) =>
            p.currentlyHeldObjectServer is FlashlightItem light && light && light.isBeingUsed &&
            !light.isPocketed && light.flashlightTypeID != 2;
#endif

        internal static bool Beam(Vector3 face)
        {
            foreach (var p in StartOfRound.Instance.allPlayerScripts)
            {
                if (!Inside(p) || !p.gameplayCamera) continue;
#if ENSEMBLE
                if (!Shining(p)) continue;
#else
                var light = p.currentlyHeldObjectServer as FlashlightItem;
                if (!(light && light.isBeingUsed) && !(p.helmetLight && p.helmetLight.enabled)) continue;
#endif
                var aim = p.gameplayCamera.transform;
                var delta = face - aim.position;
                if (delta.sqrMagnitude < 13 * 13 && Vector3.Dot(delta.normalized, aim.forward) > .974f &&
                    Clear(aim.position, face)) return true;
            }
            return false;
        }

        internal static void Configure(NavMeshAgent nav)
        {
            nav.acceleration = 55;
            nav.angularSpeed = 570;
            nav.radius = .33f;
            nav.height = 1.95f;
            nav.stoppingDistance = .15f;
            nav.autoBraking = true;
        }
    }
}
