namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The arithmetic of handing a held view back to vanilla's look code (#630). Pure C#, so the
    /// regression suites link it; the Unity side is <c>PlayerLook</c>.
    /// </summary>
    internal static class HeldViewMath
    {
        // The cameraUp range both vanilla look paths keep (PlayerControllerB
        // CalculateNormalLookingInput -80..80, CalculateSmoothLookingInput -80..60), so the first
        // look frame after a release never clamps a handed-back pitch again.
        public const float CameraUpMin = -80f;
        public const float CameraUpMax = 60f;

        // How far a held-view hand-back puts vanilla's last-sent look sum from the current one,
        // far past its 1.5 send threshold (#403 S25).
        public const float StaleSentLookMargin = 90f;

        /// <summary>
        /// How far the local player's camera may sit, at a hold's LateUpdate, from where it was at
        /// the end of the same frame's player Update before the hold reads it as moved by another
        /// owner (#403 S5). Camera shake and head bob are centimetres; a third-person orbit or a
        /// fixed spectator pose is metres.
        /// </summary>
        public const float ExternalCameraMoveMetres = 0.5f;

        /// <summary>
        /// Whether a camera displacement of (<paramref name="dx"/>, <paramref name="dy"/>,
        /// <paramref name="dz"/>) metres is another owner's move rather than shake: strictly longer
        /// than <see cref="ExternalCameraMoveMetres"/>. A non-finite component is not a move, so a
        /// broken reading leaves the hold writing its pose as before.
        /// </summary>
        public static bool CameraMovedByAnotherOwner(float dx, float dy, float dz)
        {
            if (!IsFinite(dx) || !IsFinite(dy) || !IsFinite(dz))
                return false;

            return dx * dx + dy * dy + dz * dz > ExternalCameraMoveMetres * ExternalCameraMoveMetres;
        }

        /// <summary>
        /// Vanilla's cameraUp (positive down) for a view held at <paramref name="pitchUpDegrees"/>
        /// (positive up), inside the range vanilla keeps.
        /// </summary>
        public static float CameraUpForHeldPitch(float pitchUpDegrees)
        {
            float cameraUp = -pitchUpDegrees;
            if (cameraUp < CameraUpMin)
                return CameraUpMin;
            return cameraUp > CameraUpMax ? CameraUpMax : cameraUp;
        }

        /// <summary>
        /// The oldCameraUp that makes vanilla's look-send test, |oldCameraUp + previousYRot -
        /// (cameraUp + bodyWorldYaw)| &gt; 1.5 (PlayerControllerB.PlayerLookInput), see a difference of
        /// <see cref="StaleSentLookMargin"/>, so its next ordinary look update sends the current pair
        /// even when a yaw and pitch handed back together kept the sum (#403 S25). Non-finite input
        /// returns the margin itself, never a non-finite value.
        /// </summary>
        public static float StaleSentCameraUp(float previousYRot, float cameraUp, float bodyWorldYaw)
        {
            float stale = cameraUp + bodyWorldYaw - previousYRot + StaleSentLookMargin;
            return IsFinite(stale) ? stale : StaleSentLookMargin;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }
    }
}
