using System;

namespace Y4NGZType05
{
    /// <summary>How brightly a player is lit as the robot's eyes see it.</summary>
    internal static class Type05LightRule
    {
        /// <summary>
        /// 0 (dark) to 1 (fully lit). 1 when light does not matter or the player carries a lit light. Otherwise the
        /// ambient level, 0 when the power is off, raised to the robot's own lamp (when headLampOn is true) if the
        /// player stands within LampRange, inside the beam (half its width either side of the gaze) and in clear line
        /// from the lamp. The lamp gives 0.2 at its range and 1 at the robot.
        /// </summary>
        public static float Lit(in Type05SensesSettings settings, bool playerLightOn, float ambient, bool powerOff,
            float lampDistance, float lampGazeAngle, bool lampLineClear, bool headLampOn = true)
        {
            if (!settings.SightLight || playerLightOn)
            {
                return 1f;
            }

            float lit = powerOff ? 0f : Math.Clamp(ambient, 0f, 1f);
            if (headLampOn && lit < 1f && lampDistance < settings.LampRange && lampGazeAngle <= settings.LampBeamWidth / 2f && lampLineClear)
            {
                float lamp = Type05Sight.Lerp(1f, Type05SensesTuning.LampLightFloor, lampDistance / settings.LampRange);
                lit = Math.Max(lit, lamp);
            }

            return lit;
        }
    }
}
