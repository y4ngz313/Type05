using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// A hold's hide of the local player's own first-person arms and body (#630): the arms
    /// disabled, the body on vanilla's local shadows-only mode. The body's enabled flag, LODs and
    /// layers are left alone. Call the hides on every held frame, since other code writes both
    /// renderers on its own edges; <see cref="Restore"/> gives back what the first hide saw.
    /// One value per hold; the bookkeeping is <see cref="RendererHide"/>.
    /// </summary>
    internal struct OwnRendererHide
    {
        private RendererHide _arms;
        private RendererHide _body;

        internal void HideArms(PlayerControllerB player)
        {
            SkinnedMeshRenderer arms = player.thisPlayerModelArms;
            if (arms != null && _arms.Hide(arms.enabled ? 1 : 0, 0))
                arms.enabled = false;
        }

        internal void HideBody(PlayerControllerB player)
        {
            SkinnedMeshRenderer body = player.thisPlayerModel;
            if (body != null && _body.Hide((int)body.shadowCastingMode, (int)ShadowCastingMode.ShadowsOnly))
                body.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
        }

        /// <summary>
        /// Ends both hides. The renderers go back to their own values unless
        /// <paramref name="othersOwnState"/>: a player dead, or no longer this machine's controlled
        /// local player, whose renderers vanilla's death and camera-control edges (and a
        /// first-person body mod) own. A null player ends the hides and writes nothing.
        /// </summary>
        internal void Restore(PlayerControllerB player, bool othersOwnState)
        {
            SkinnedMeshRenderer arms = player != null ? player.thisPlayerModelArms : null;
            if (_arms.Restore(othersOwnState, out int armsEnabled) && arms != null)
                arms.enabled = armsEnabled != 0;

            SkinnedMeshRenderer body = player != null ? player.thisPlayerModel : null;
            if (_body.Restore(othersOwnState, out int bodyShadows) && body != null)
                body.shadowCastingMode = (ShadowCastingMode)bodyShadows;
        }
    }
}
