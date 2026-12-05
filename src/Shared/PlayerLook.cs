using System.Reflection;
using BepInEx.Logging;
using GameNetcodeStuff;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Vanilla's private look state on a player, for the holds that move a player's view (#630).
    /// <c>cameraUp</c> is the look pitch vanilla's input continues from; <c>oldCameraUp</c> and
    /// <c>previousYRot</c> are the pair it last sent to the other machines. Each field is looked up
    /// once, found or not; a missing one is warned about once and every call on it does nothing,
    /// so a renamed vanilla field costs the hand-back, never the hold.
    /// <para>
    /// Compiled into each plugin assembly (src/Directory.Build.props). The arithmetic is in
    /// <see cref="HeldViewMath"/>.
    /// </para>
    /// </summary>
    internal static class PlayerLook
    {
        private const BindingFlags AnyInstance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        private static FieldInfo _cameraUp;
        private static bool _cameraUpResolved;
        private static FieldInfo _oldCameraUp;
        private static FieldInfo _previousYRot;
        private static bool _sentLookResolved;

        /// <summary>The transform vanilla turns for the player's yaw.</summary>
        internal static Transform BodyOf(PlayerControllerB player)
        {
            return player.thisPlayerBody != null ? player.thisPlayerBody : player.transform;
        }

        /// <summary>
        /// Whether another owner moved the camera since <paramref name="sampleLocalPosition"/>, its
        /// localPosition at the end of this frame's player Update (<see cref="HeldViewMath"/>).
        /// </summary>
        internal static bool CameraMovedByAnotherOwner(Transform camera, Vector3 sampleLocalPosition)
        {
            Vector3 moved = camera.localPosition - sampleLocalPosition;
            return HeldViewMath.CameraMovedByAnotherOwner(moved.x, moved.y, moved.z);
        }

        internal static bool TryReadCameraUp(PlayerControllerB player, ManualLogSource log, out float cameraUp)
        {
            cameraUp = 0f;
            FieldInfo field = CameraUpField(log);
            if (field == null)
                return false;

            cameraUp = (float)field.GetValue(player);
            return true;
        }

        internal static void WriteCameraUp(PlayerControllerB player, ManualLogSource log, float cameraUp)
        {
            FieldInfo field = CameraUpField(log);
            if (field != null)
                field.SetValue(player, cameraUp);
        }

        /// <summary>
        /// Hands a held pitch back: writes <paramref name="cameraUp"/> into vanilla's look pitch
        /// and onto the camera, with the camera's local yaw and roll the caller saved before the
        /// hold, and points a detached look compass the same way. The body's yaw is the caller's.
        /// </summary>
        internal static void HandBackPitch(PlayerControllerB player, ManualLogSource log, float cameraUp,
            float cameraLocalYaw, float cameraLocalRoll)
        {
            WriteCameraUp(player, log, cameraUp);
            if (player.gameplayCamera == null)
                return;

            Transform camera = player.gameplayCamera.transform;
            camera.localEulerAngles = new Vector3(cameraUp, cameraLocalYaw, cameraLocalRoll);
            Transform compass = player.smoothLookTurnCompass;
            if (compass != null && compass.parent == null)
                compass.rotation = camera.rotation;
        }

        /// <summary>
        /// Vanilla sends the owner's look only when |oldCameraUp + previousYRot - (cameraUp + body
        /// yaw)| exceeds 1.5 (PlayerControllerB.PlayerLookInput), and a yaw and pitch handed back
        /// together can keep that sum, leaving peers on the stale yaw (#403 S25). This sets
        /// oldCameraUp so the difference is <see cref="HeldViewMath.StaleSentLookMargin"/>, and
        /// vanilla's next ordinary look update sends the current pair through its own RPC. Nothing is
        /// sent here and nothing is marked sent.
        /// </summary>
        internal static void InvalidateSentLook(PlayerControllerB player, ManualLogSource log)
        {
            if (player.thisPlayerBody == null || !ResolveSentLookFields(log) || !TryReadCameraUp(player, log, out float cameraUp))
                return;

            float previousYRot = (float)_previousYRot.GetValue(player);
            _oldCameraUp.SetValue(player,
                HeldViewMath.StaleSentCameraUp(previousYRot, cameraUp, player.thisPlayerBody.eulerAngles.y));
        }

        private static FieldInfo CameraUpField(ManualLogSource log)
        {
            if (_cameraUpResolved)
                return _cameraUp;

            _cameraUpResolved = true;
            _cameraUp = FindFloatField("cameraUp");
            if (_cameraUp == null)
            {
                log?.LogWarning("PlayerControllerB.cameraUp not found: a released player's look pitch resumes from " +
                                "vanilla's own value.");
            }

            return _cameraUp;
        }

        private static bool ResolveSentLookFields(ManualLogSource log)
        {
            if (!_sentLookResolved)
            {
                _sentLookResolved = true;
                _oldCameraUp = FindFloatField("oldCameraUp");
                _previousYRot = FindFloatField("previousYRot");
                if (_oldCameraUp == null || _previousYRot == null)
                {
                    log?.LogWarning("PlayerControllerB.oldCameraUp or previousYRot not found: a released player's " +
                                    "kept view reaches other players on their next look change.");
                }
            }

            return _oldCameraUp != null && _previousYRot != null;
        }

        private static FieldInfo FindFloatField(string name)
        {
            FieldInfo found = typeof(PlayerControllerB).GetField(name, AnyInstance);
            return found != null && found.FieldType == typeof(float) ? found : null;
        }
    }
}
