using System;
using System.Reflection;
using BepInEx.Bootstrap;
using GameNetcodeStuff;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>
    /// The execution's optional BloodFX head crush. BloodFX is a soft dependency with no compile-time reference: whether it is
    /// installed (its GUID among BepInEx's plugins) and its two calls are read once, by reflection, at the first kill. BloodFX
    /// absent, listed with no instance, a call missing or a failed bind leaves both calls unbound, and the head crush is never
    /// asked; the kill's cause and velocity then follow from whether it is installed (Type05CatchRules.ExecutionKill).
    /// </summary>
    internal static class Type05BloodFxBridge
    {
        private const string PluginGuid = "com.y4ngz.bloodfx";
        private const string GibApiTypeName = "Y4NGZCompany.Experience.BloodFX.BloodFXGibApi";

        private static bool _resolved;
        private static bool _installed;
        private static Func<string, int> _limbMask;
        private static Func<PlayerControllerB, string, int, bool> _requestGib;

        /// <summary>
        /// The victim's own machine, in the frame of the kill and before it: asks BloodFX to tag the victim's death as the
        /// creature head crush. installed says BloodFX's GUID is among BepInEx's plugins, bound or not; resolved says both
        /// calls are bound; mask is the authorized fixed limb mask, -1 when unknown. True only when BloodFX took the request.
        /// </summary>
        internal static bool TryHeadCrush(PlayerControllerB victim, out bool installed, out bool resolved, out int mask)
        {
            if (!_resolved)
                Resolve();
            installed = _installed;
            resolved = _requestGib != null;
            return Type05CatchRules.TryHeadCrush(_limbMask, _requestGib, victim, out mask);
        }

        private static void Resolve()
        {
            _resolved = true;
            string reason;
            try
            {
                reason = Bind();
            }
            catch (Exception exception)
            {
                reason = "bind " + exception.GetType().Name;
            }

            if (reason != null)
            {
                _limbMask = null;
                _requestGib = null;
            }

            Plugin.Log.LogInfo($"[Type05] bloodfx bridge resolved {(_requestGib != null ? 1 : 0)} reason {reason ?? "ok"}");
        }

        // Notes whether BloodFX is installed and binds both calls, or returns what is missing.
        private static string Bind()
        {
            _installed = Chainloader.PluginInfos.ContainsKey(PluginGuid);
            if (!_installed)
                return "absent";

            if (!LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly assembly))
                return "instance";

            Type api = assembly.GetType(GibApiTypeName, false);
            if (api == null)
                return "type";

            MethodInfo limbMask = api.GetMethod("AuthorizedFixedLimbMask", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(string) }, null);
            MethodInfo requestGib = api.GetMethod("RequestGib", BindingFlags.Public | BindingFlags.Static, null,
                new[] { typeof(PlayerControllerB), typeof(string), typeof(int) }, null);
            if (limbMask == null || limbMask.ReturnType != typeof(int))
                return "mask-method";
            if (requestGib == null || requestGib.ReturnType != typeof(bool))
                return "request-method";

            _limbMask = (Func<string, int>)Delegate.CreateDelegate(typeof(Func<string, int>), limbMask);
            _requestGib = (Func<PlayerControllerB, string, int, bool>)Delegate.CreateDelegate(typeof(Func<PlayerControllerB, string, int, bool>),
                requestGib);
            return null;
        }
    }
}
