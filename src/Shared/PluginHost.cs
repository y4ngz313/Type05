using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    // The plugin's own root object: hidden from GameObject.Find, kept across scene loads and nobody else's to destroy.
    // Coroutines and components that must outlive the plugin component run on it, and its destroy is the plugin's
    // teardown (PluginLifetime).
    internal sealed class PluginHost : MonoBehaviour
    {
        private PluginLifetime _lifetime;

        internal static PluginHost Create(string objectName, PluginLifetime lifetime)
        {
            var hostObject = new GameObject(objectName) { hideFlags = HideFlags.HideAndDontSave };
            DontDestroyOnLoad(hostObject);
            PluginHost host = hostObject.AddComponent<PluginHost>();
            host._lifetime = lifetime;
            return host;
        }

        private void OnApplicationQuit() => _lifetime.MarkApplicationQuitting();

        private void OnDestroy() => _lifetime.OnHostDestroyed();
    }
}
