using System;

namespace Y4NGZType05
{
    /// <summary>
    /// Turning in place with the 90-degree turn clips. The clips do not keep the turn, so the transform turns over the
    /// clip and reaches the new yaw exactly at its end. Degrees, positive turns right; a yaw it returns lies in 0 to
    /// below 360, as Unity reports the transform's yaw.
    /// </summary>
    internal static class Type05TurnPlan
    {
        /// <summary>A remaining turn of TurnClipThreshold or more plays a turn clip.</summary>
        public static bool NeedsClip(float remaining) => Math.Abs(remaining) >= Type05BodyTuning.TurnClipThreshold;

        /// <summary>The turn one clip makes: the remaining turn, at most TurnClipMaxStep either way.</summary>
        public static float Step(float remaining) => Math.Clamp(remaining, -Type05BodyTuning.TurnClipMaxStep, Type05BodyTuning.TurnClipMaxStep);

        /// <summary>RotateRight for a positive step, RotateLeft otherwise.</summary>
        public static Type05Clip ClipFor(float step) => step > 0f ? Type05Clip.RotateRight : Type05Clip.RotateLeft;

        /// <summary>The yaw elapsed seconds into a turn clip of clipLength that turns step from fromYaw, wrapped into 0 to below 360.</summary>
        public static float YawAt(float fromYaw, float step, float elapsed, float clipLength)
        {
            float progress = clipLength > 0f ? Math.Clamp(elapsed / clipLength, 0f, 1f) : 1f;
            return Wrap(fromYaw + step * progress);
        }

        /// <summary>A remaining turn above GlanceAbove turns the head first.</summary>
        public static bool NeedsGlance(float remaining) => Math.Abs(remaining) > Type05BodyTuning.GlanceAbove;

        private static float Wrap(float yaw)
        {
            float wrapped = yaw % 360f;
            if (wrapped < 0f)
                wrapped += 360f;
            return wrapped < 360f ? wrapped : 0f;
        }
    }
}
