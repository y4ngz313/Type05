using System;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Ways to ask vanilla <c>EnemyAI.PlayerIsTargetable</c> (the <c>judge</c>) with one of its inputs set aside.
    /// The judge stays the vanilla method, so a mod that patches it (Hung to Dry for wrapped players, Debug Tools'
    /// mob ignore) still refuses its players. Free of game types so regression suites can link this file.
    /// </summary>
    internal static class PlayerTargetableRules
    {
        /// <summary>
        /// Judges <paramref name="player"/> with the creature's own hold on them set aside: when
        /// <paramref name="hold"/> (the player's <c>inAnimationWithEnemy</c>) is <paramref name="self"/> it is
        /// cleared for the question and put back after it, also when the judge throws. Another enemy's hold
        /// stays, so the judge refuses that player.
        /// </summary>
        internal static bool JudgeWithOwnHoldAside<THolder, TPlayer>(
            ref THolder hold, THolder self, TPlayer player, Func<THolder, TPlayer, bool> judge)
            where THolder : class
        {
            if (!ReferenceEquals(hold, self))
                return judge(self, player);

            hold = null;
            try
            {
                return judge(self, player);
            }
            finally
            {
                hold = self;
            }
        }

        /// <summary>
        /// Judges <paramref name="player"/> with <paramref name="enemyIsOutside"/> (the creature's
        /// <c>isOutside</c>) cleared for the question and put back after it, also when the judge throws. Vanilla
        /// then skips its closed-ship-doors partition, which reads <c>StartOfRound.Instance</c>, so a creature
        /// with its own ship rules keeps them. The judge must pass <c>overrideInsideFactoryCheck: true</c> and
        /// <c>checkForMineshaftStartTile: false</c>, or vanilla applies its indoor zone rules to an outdoor creature.
        /// </summary>
        internal static bool JudgeWithOutsideAside<TEnemy, TPlayer>(
            ref bool enemyIsOutside, TEnemy self, TPlayer player, Func<TEnemy, TPlayer, bool> judge)
        {
            if (!enemyIsOutside)
                return judge(self, player);

            enemyIsOutside = false;
            try
            {
                return judge(self, player);
            }
            finally
            {
                enemyIsOutside = true;
            }
        }
    }
}
