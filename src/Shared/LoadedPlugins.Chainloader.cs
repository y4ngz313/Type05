using System.Reflection;
using BepInEx.Bootstrap;

namespace Y4NGZMonsters.Shared
{
    internal static partial class LoadedPlugins
    {
        // The assembly of the BepInEx plugin guid when Chainloader lists it with a real instance; false for an unlisted
        // guid or a listed plugin whose instance is null. A listed plugin whose component Unity destroyed still counts.
        internal static bool TryGetAssembly(string guid, out Assembly assembly)
        {
            bool listed = Chainloader.PluginInfos.TryGetValue(guid, out BepInEx.PluginInfo info);
            return TryGetAssembly(listed, listed ? info.Instance : null, out assembly);
        }
    }
}
