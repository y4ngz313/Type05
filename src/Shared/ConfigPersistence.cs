using System;
using System.IO;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Batches config binding into one disk write, then guarantees that later
    /// changes made by config UIs are saved by BepInEx.
    /// </summary>
    internal sealed class ConfigPersistence : IDisposable
    {
        private readonly ConfigFile _config;
        private readonly ManualLogSource _log;
        private readonly string _creatureName;
        private readonly bool _configExisted;
        private readonly bool _autosaveWasEnabled;
        private bool _disposed;

        private ConfigPersistence(ConfigFile config, ManualLogSource log, string creatureName)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _log = log;
            _creatureName = string.IsNullOrWhiteSpace(creatureName) ? "Creature" : creatureName;
            _configExisted = File.Exists(config.ConfigFilePath);
            _autosaveWasEnabled = config.SaveOnConfigSet;

            config.SaveOnConfigSet = false;
        }

        internal static ConfigPersistence BeginBinding(
            ConfigFile config,
            ManualLogSource log,
            string creatureName)
        {
            return new ConfigPersistence(config, log, creatureName);
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            _config.SaveOnConfigSet = true;

            if (!_autosaveWasEnabled)
            {
                _log?.LogWarning(
                    $"[{_creatureName}] Config autosave was disabled before binding. " +
                    "It has been enabled so changes made through config UIs persist.");
            }

            try
            {
                _config.Save();
            }
            catch (Exception exception)
            {
                _log?.LogError(
                    $"[{_creatureName}] Could not save config '{_config.ConfigFilePath}': " +
                    exception.Message);
                // Do not rethrow: Dispose runs inside the binding using-block,
                // so a throw here would replace any binding exception.
                return;
            }

            if (!_configExisted)
                _log?.LogInfo($"[{_creatureName}] Created config '{_config.ConfigFilePath}'.");
        }
    }
}
