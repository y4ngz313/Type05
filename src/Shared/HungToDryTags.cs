using System;

namespace Y4NGZMonsters.Shared
{
    // Hung to Dry (BepInEx GUID Militus.HungToDry) makes the bunker spider wrap, carry and hang players and adds six
    // spider types of its own through LethalLib, one of them (Old Tarantula) a copy of the bunker spider. DawnLib
    // registers a LethalLib enemy as lethallib:<enemy name>, because LethalLib records itself as the mod name, so our
    // tags go on those DawnLib keys. Nothing here references, reflects into or calls Hung to Dry. The decision lives in
    // this file so the regression suites link it; DawnLib and the Chainloader lookup are in HungToDryTags.Dawn.cs.
    internal static partial class HungToDryTags
    {
        internal const string PluginGuid = "Militus.HungToDry";

        private static readonly string[] SpiderKeys =
        {
            "lethal_company:bunker_spider",
            "lethallib:jumping_spider",
            "lethallib:tarantula_wolf_spider",
            "lethallib:old_tarantula",
            "lethallib:trapdoor_spider",
            "lethallib:funnel_web_spider",
            "lethallib:orb_weaver",
        };

        // The DawnLib enemy keys our tags go on: the bunker spider and Hung to Dry's spiders while Hung to Dry is
        // loaded, none otherwise.
        internal static string[] EnemyKeys(bool hungToDryLoaded)
        {
            return hungToDryLoaded ? SpiderKeys : Array.Empty<string>();
        }
    }
}
