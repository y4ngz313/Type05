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
        /// its target: Simon Says reads the cleared target as a lost player and leaves,
        /// and the Warden gives its check up.
        /// </summary>
        internal static readonly NamespacedKey AlarmImmune = NamespacedKey.From(Namespace, "alarm_immune");
    }
}
