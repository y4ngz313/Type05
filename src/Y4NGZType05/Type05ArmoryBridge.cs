using System;
using System.Reflection;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>
    /// The optional question to Better Armory about a player's quiet shoes. No compile-time reference: the plugin is looked up
    /// once, at the first footstep a robot can hear, after every plugin has loaded. Without Better Armory, or with one too
    /// old to answer, every step is as loud as the hearing table says.
    /// </summary>
    internal static class Type05ArmoryBridge
    {
        private const string PluginGuid = "com.y4ngz.betterarmory";

        private static Func<int, float> _share;
        private static bool _resolved;

        /// <summary>Host: the share of this player slot's steps that is heard, 1 without quiet shoes.</summary>
        internal static float StepNoiseShare(int slot)
        {
            if (!_resolved)
                Resolve();
            if (_share == null)
                return 1f;

            try
            {
                return _share(slot);
            }
            catch (Exception e)
            {
                _share = null;
                Plugin.Log.LogWarning("[Type05] Better Armory's step noise failed; steps are heard in full from here on: " + e.GetBaseException().Message);
                return 1f;
            }
        }

        private static void Resolve()
        {
            _resolved = true;
            if (!LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly armory))
                return;

            try
            {
                _share = Type05StepShare.Bind(armory);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("[Type05] Better Armory's step noise is unavailable: " + e.GetBaseException().Message);
            }
        }
    }
}
