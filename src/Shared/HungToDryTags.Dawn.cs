using System.Text;
using BepInEx.Logging;
using Dawn;

namespace Y4NGZMonsters.Shared
{
    internal static partial class HungToDryTags
    {
        // Called from a plugin's Awake on every peer; the plugin declares a soft dependency on PluginGuid so Hung to
        // Dry is listed by then. DawnLib adds the tag when its enemy registry freezes, and the line logged then names
        // each key that carries it and each key DawnLib does not know.
        internal static void Apply(NamespacedKey tag, ManualLogSource log)
        {
            string[] keys = EnemyKeys(LoadedPlugins.TryGetAssembly(PluginGuid, out _));
            if (keys.Length == 0)
                return;

            DawnLib.ApplyTag(new JSONTagDefinition { Tag = tag.ToString(), Values = keys });
            LethalContent.Enemies.OnFreeze += () => log.LogInfo(DescribeTagged(tag, keys));
        }

        private static string DescribeTagged(NamespacedKey tag, string[] keys)
        {
            var tagged = new StringBuilder();
            var missing = new StringBuilder();
            foreach (string key in keys)
            {
                bool carries = LethalContent.Enemies.TryGetValue(NamespacedKey.Parse(key), out DawnEnemyInfo info)
                    && info.HasTag(tag);
                StringBuilder list = carries ? tagged : missing;
                list.Append(list.Length == 0 ? key : ", " + key);
            }
            return $"Hung to Dry loaded: {tag} on [{tagged}]; not in DawnLib's enemy registry: [{missing}].";
        }
    }
}
