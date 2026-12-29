using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Where this machine's player hears from, for a tone that depends on distance and walls. A dead player hears from
    /// the spectator camera; his own camera stays with his body, which vanilla keeps outside the map.
    /// </summary>
    internal static class LocalListener
    {
        /// <summary>False while there is no listener, as when the game is still loading.</summary>
        internal static bool TryGetPosition(out Vector3 position)
        {
            StartOfRound round = StartOfRound.Instance;
            Component ear = round == null ? null : round.audioListener != null ? round.audioListener : (Component)round.activeCamera;
            position = ear != null ? ear.transform.position : default;
            return ear != null;
        }

        /// <summary>The player this machine hears beside: its own while he lives, then the one he watches, or null.</summary>
        internal static PlayerControllerB Companion()
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            return local != null && local.isPlayerDead ? local.spectatedPlayerScript : local;
        }
    }
}
