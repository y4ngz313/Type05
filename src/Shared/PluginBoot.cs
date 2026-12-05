using System;
using System.IO;
using System.Reflection;
using BepInEx.Logging;
using UnityEngine;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The start of a creature plugin's <c>Awake</c>: the netcode initializers Unity never
    /// runs for a plugin DLL, and the bundle beside the DLL. Every plugin compiles its own
    /// copy of this folder, so the once-only guard is per DLL.
    /// </summary>
    internal static class PluginBoot
    {
        private static bool _netcodeInitialized;

        /// <summary>
        /// Invokes every static <c>[RuntimeInitializeOnLoadMethod]</c> method of
        /// <paramref name="assembly"/>, once per DLL. Unity fires that attribute only for
        /// assemblies loaded at engine startup and a BepInEx plugin loads later, so the
        /// netcode patcher's generated initializers (RPC tables, NetworkVariable
        /// serializers) would never run. Call it before anything can dispatch an RPC. A type
        /// whose methods cannot be read is skipped. An initializer that throws is logged and
        /// the rest still run, so one bad initializer does not abort <c>Awake</c>.
        /// </summary>
        internal static void InitializeNetcodeRpcs(Assembly assembly, ManualLogSource log)
        {
            if (_netcodeInitialized)
                return;

            _netcodeInitialized = true;
            foreach (Type type in assembly.GetTypes())
            {
                MethodInfo[] methods;
                try
                {
                    methods = type.GetMethods(BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
                }
                catch
                {
                    continue;
                }

                for (int i = 0; i < methods.Length; i++)
                {
                    MethodInfo method = methods[i];
                    if (method.GetCustomAttributes(typeof(RuntimeInitializeOnLoadMethodAttribute), false).Length == 0)
                        continue;

                    try
                    {
                        method.Invoke(null, null);
                    }
                    catch (Exception e)
                    {
                        log?.LogWarning($"[NetcodeInit] {type.Name}.{method.Name} failed: {e.Message}");
                    }
                }
            }
        }

        /// <summary>
        /// Loads the bundle <paramref name="fileName"/> from the folder of
        /// <paramref name="assembly"/>. Returns null, after one error line, when the folder
        /// cannot be resolved, the file is missing or Unity cannot load it. A creature
        /// without its bundle has no prefab to register, so the caller stops there.
        /// </summary>
        internal static AssetBundle LoadBundle(Assembly assembly, string fileName, ManualLogSource log)
        {
            string directory = Path.GetDirectoryName(assembly.Location);
            if (string.IsNullOrEmpty(directory))
            {
                log?.LogError("[Bundle] Could not resolve the plugin assembly directory.");
                return null;
            }

            string path = Path.Combine(directory, fileName);
            if (!File.Exists(path))
            {
                log?.LogError($"[Bundle] Missing asset bundle: {path}");
                return null;
            }

            AssetBundle bundle = AssetBundle.LoadFromFile(path);
            if (bundle == null)
                log?.LogError($"[Bundle] AssetBundle.LoadFromFile returned null for {path}.");
            return bundle;
        }

        /// <summary>
        /// The asset <paramref name="shortName"/> of <paramref name="bundle"/>. When the
        /// short name loads nothing of type <typeparamref name="T"/>, every asset path is
        /// tried in bundle order: one that ends with <paramref name="pathEnding"/>, or whose
        /// file name without extension is <paramref name="shortName"/>, both ignoring case.
        /// Returns null when none loads.
        /// </summary>
        internal static T LoadBundleAsset<T>(AssetBundle bundle, string shortName, string pathEnding) where T : UnityEngine.Object
        {
            T asset = bundle.LoadAsset<T>(shortName);
            if (asset != null)
                return asset;

            foreach (string name in bundle.GetAllAssetNames())
            {
                string normalized = name.Replace('\\', '/');
                string fileName = Path.GetFileNameWithoutExtension(normalized);
                if (normalized.EndsWith(pathEnding, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(fileName, shortName, StringComparison.OrdinalIgnoreCase))
                {
                    asset = bundle.LoadAsset<T>(name);
                    if (asset != null)
                        return asset;
                }
            }

            return null;
        }

        /// <summary>
        /// Logs every asset path of <paramref name="bundle"/> as an error line. Called after
        /// a required asset was not found, so the log shows what the bundle holds instead.
        /// </summary>
        internal static void DumpBundleAssets(AssetBundle bundle, ManualLogSource log)
        {
            if (bundle == null)
                return;

            foreach (string assetName in bundle.GetAllAssetNames())
                log?.LogError("  - " + assetName);
        }
    }
}
