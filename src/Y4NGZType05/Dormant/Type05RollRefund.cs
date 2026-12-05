using System;

namespace Y4NGZType05
{
    internal static class Type05RollRefund
    {
        /// <summary>
        /// A declined roll gives back the power it charged the way a vanilla inside death does
        /// (EnemyAI.OnDestroy: currentEnemyPower = Max(currentEnemyPower - PowerLevel, 0)); the no-deaths power and
        /// numberSpawned stay.
        /// </summary>
        public static float PowerAfterDecline(float currentEnemyPower, float powerLevel) => Math.Max(currentEnemyPower - powerLevel, 0f);
    }
}
