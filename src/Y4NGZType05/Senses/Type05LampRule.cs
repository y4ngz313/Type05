using System;

namespace Y4NGZType05
{
    /// <summary>Visual intensity level for Type-05's head eye emissives.</summary>
    internal enum Type05EyeVisualMode : byte
    {
        Off = 0,
        Dim = 1,
        Bright = 2,
    }

    /// <summary>
    /// Host auto-lamp hysteresis rules (ambient light / facility power -> HeadLampOn) and per-machine eye/hold
    /// dimming classification. Unity-free so regression tests cover every threshold and transition.
    /// </summary>
    internal static class Type05LampRule
    {
        /// <summary>Ambient lux at or below which the auto head lamp turns ON (out of Type05AmbientLight.FullLux = 10).</summary>
        public const float LuxOn = 2.5f;

        /// <summary>Ambient lux at or above which the auto head lamp turns OFF when facility power is on.</summary>
        public const float LuxOff = 4.5f;

        /// <summary>Minimum interval between host ambient probes for auto-lamp toggling, in seconds.</summary>
        public const double ProbeIntervalSeconds = 0.3;

        /// <summary>Forward look-ahead distance for the auto-lamp probe so the lamp lights before entering a dark hallway.</summary>
        public const float LookAheadMetres = 3.5f;

        /// <summary>Emissive multiplier for each eye visual mode.</summary>
        public const float EmissiveOff = 0f;
        public const float EmissiveDim = 0.2f;
        public const float EmissiveBright = 1f;

        /// <summary>
        /// Decides whether the head lamp should be on given its current state, facility power, and measured ambient lux.
        /// Uses hysteresis between LuxOn and LuxOff to prevent flickering at room boundaries.
        /// </summary>
        public static bool ShouldLampBeOn(bool currentlyOn, bool powerOff, float ambientLux)
        {
            if (powerOff)
                return true;

            if (!float.IsFinite(ambientLux))
                return currentlyOn;

            if (currentlyOn)
                return ambientLux < LuxOff;

            return ambientLux <= LuxOn;
        }

        /// <summary>
        /// True while the robot is grabbing or holding a victim (execution, standing throw, or low grab — both Reserved
        /// approach/reach and Held), during which the head lamp dims with zero volumetrics and a subtle local fill light
        /// illuminates Type-05 instead of blinding the victim.
        /// </summary>
        public static bool IsHoldDimmed(Type05Phase phase, Type05CatchStage catchStage) =>
            phase == Type05Phase.Attacking
            && (catchStage == Type05CatchStage.Reserved || catchStage == Type05CatchStage.Held);

        /// <summary>Visual eye emissive mode for a robot in the given phase, catch stage and head lamp state.</summary>
        public static Type05EyeVisualMode EyeMode(Type05Phase phase, Type05CatchStage catchStage, bool headLampOn)
        {
            switch (phase)
            {
                case Type05Phase.Dormant:
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                case Type05Phase.Dead:
                    return Type05EyeVisualMode.Off;
            }

            if (IsHoldDimmed(phase, catchStage))
                return Type05EyeVisualMode.Dim;

            return headLampOn ? Type05EyeVisualMode.Bright : Type05EyeVisualMode.Dim;
        }

        /// <summary>Emissive color scale factor for mode.</summary>
        public static float EmissiveScale(Type05EyeVisualMode mode) => mode switch
        {
            Type05EyeVisualMode.Bright => EmissiveBright,
            Type05EyeVisualMode.Dim => EmissiveDim,
            _ => EmissiveOff,
        };
    }
}
