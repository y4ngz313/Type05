using System.Reflection;

namespace Y4NGZMonsters.Shared
{
    // Another mod's plugin, looked up after Awake. With BepInEx [Chainloader] HideManagerGameObject false, another mod can
    // destroy BepInEx's shared manager object mid-session and every BaseUnityPlugin component dies with it. A destroyed
    // component compares equal to null through UnityEngine.Object's overloaded ==, yet the managed object and its assembly
    // live on, so the mod is still loaded. The instance is therefore tested by reference, never through that operator.
    // The decision on a plain object lives here so the regression suite links it; the Chainloader lookup is in
    // LoadedPlugins.Chainloader.cs.
    internal static partial class LoadedPlugins
    {
        // The assembly of a plugin that is listed with a real (reference non-null) instance. instance is typed object, so
        // the test below is a reference comparison whatever its runtime type overloads.
        internal static bool TryGetAssembly(bool listed, object instance, out Assembly assembly)
        {
            assembly = listed && instance != null ? instance.GetType().Assembly : null;
            return assembly != null;
        }
    }
}
