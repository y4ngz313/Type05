using Dawn;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// DawnLib tags of the Anomalies package itself. A tag is the contract two creature
    /// plugins can share: every plugin compiles its own copy of this folder, so a type
    /// declared here is a different type in each DLL, while a <see cref="NamespacedKey"/>
    /// compares by value and is read from the enemy's DawnLib info.
    /// </summary>
    internal static class AnomalyTags
    {
        internal const string Namespace = "y4ngz_monsters";

        /// <summary>
        /// An enemy type the Harmonic's alarm never pulls. The pull overwrites
        /// <c>targetPlayer</c> and the destination, which ends an encounter that lives on
        /// its target or its own destination: Simon Says reads the cleared target as a lost
        /// player and leaves, the Warden gives its check up, the Anklager loses the
        /// destination its behaviour set, and a Hung to Dry spider drops the player it
        /// carries or leaves its web (<see cref="HungToDryTags"/>).
        /// </summary>
        internal static readonly NamespacedKey AlarmImmune = NamespacedKey.From(Namespace, "alarm_immune");

        /// <summary>
        /// An enemy type the Moder never answers with its antlers when it touches the Moder
        /// after an enemy hit: with Hung to Dry loaded, the bunker spider and Hung to Dry's
        /// spiders (<see cref="HungToDryTags"/>), none of which attacks the Moder.
        /// </summary>
        internal static readonly NamespacedKey RetaliationImmune = NamespacedKey.From(Namespace, "retaliation_immune");

        // DawnLib holds the tags per enemy type; a type it has no info for carries none.
        // Called as a static method: as an extension, overload resolution also weighs DawnLib's
        // GetDawnInfo for DunGen types, an assembly the creature projects do not reference.
        internal static bool Has(EnemyType enemyType, NamespacedKey tag)
        {
            DawnEnemyInfo info = enemyType != null ? EnemyTypeExtensions.GetDawnInfo(enemyType) : null;
            return info != null && info.HasTag(tag);
        }
    }
}
