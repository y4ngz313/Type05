using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Rewrites a creature's pre-DawnLib config file into the current layout once,
    /// carrying user values forward and backing up the original file.
    /// </summary>
    internal static class LegacyConfigMigrator
    {
        /// <summary>
        /// Entry every current creature config binds. A file that already holds it, under
        /// <c>Spawning</c> or a numbered <c>NN - Spawning</c> section, is in the current
        /// layout and is never migrated again.
        /// </summary>
        internal static readonly ConfigDefinition CurrentLayoutMarker =
            new ConfigDefinition("Spawning", "SpawnWeightMultiplier");

        /// <summary>
        /// True when <paramref name="section"/> and <paramref name="key"/> name the current-layout
        /// marker: <c>SpawnWeightMultiplier</c> under <c>Spawning</c> or any numbered
        /// <c>NN - Spawning</c> section (the pre-rename layout).
        /// </summary>
        internal static bool IsCurrentLayoutMarker(string section, string key)
        {
            if (!string.Equals(key, CurrentLayoutMarker.Key, StringComparison.Ordinal))
                return false;

            string markerSection = CurrentLayoutMarker.Section;
            if (string.Equals(section, markerSection, StringComparison.Ordinal))
                return true;

            // Numbered form: one or more digits, " - ", then the unnumbered section name.
            int prefixLength = section.Length - markerSection.Length - 3;
            if (prefixLength <= 0
                || !section.EndsWith(markerSection, StringComparison.Ordinal)
                || string.CompareOrdinal(section, prefixLength, " - ", 0, 3) != 0)
            {
                return false;
            }

            for (int i = 0; i < prefixLength; i++)
            {
                if (section[i] < '0' || section[i] > '9')
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Migrates <paramref name="config"/> when its file is in the legacy layout described
        /// by <paramref name="spec"/>. Returns true only when the file was rewritten.
        /// </summary>
        internal static bool TryMigrate(ConfigFile config, ManualLogSource log, LegacyMigrationSpec spec)
        {
            string path = config.ConfigFilePath;
            if (!File.Exists(path))
                return false;

            LegacyConfigValues values;
            string backupPath = null;
            try
            {
                values = LegacyConfigValues.Read(path);
                if (values.ContainsCurrentLayoutMarker() || !spec.IsLegacy(values))
                    return false;

                var writer = new MigratedConfigWriter(values);
                spec.Build(values, writer);
                if (!writer.HasWritten(CurrentLayoutMarker))
                {
                    throw new InvalidOperationException(
                        $"The migrated config does not contain {CurrentLayoutMarker.Section}.{CurrentLayoutMarker.Key}.");
                }

                backupPath = GetBackupPath(path, spec.CreatureName);
                File.Copy(path, backupPath, false);
                File.WriteAllText(path, writer.ToString(), new UTF8Encoding(false));
                config.Reload();
            }
            catch (Exception exception)
            {
                string recovery = "The original config was not modified.";
                if (!string.IsNullOrEmpty(backupPath) && File.Exists(backupPath))
                {
                    try
                    {
                        File.Copy(backupPath, path, true);
                        config.Reload();
                        recovery = "The original config was restored from its backup.";
                    }
                    catch (Exception restoreException)
                    {
                        recovery =
                            $"Automatic restore also failed: {restoreException.GetBaseException().Message}. " +
                            $"Recover manually from {backupPath}.";
                    }
                }

                log?.LogWarning(
                    $"[{spec.CreatureName}] Could not migrate legacy config: {exception.GetBaseException().Message} {recovery}");
                return false;
            }

            log?.LogInfo(
                $"[{spec.CreatureName}] Migrated legacy config to the compact DawnLib layout. Backup: {backupPath}");

            List<string> customizedDroppedKeys = spec.FindCustomizedDroppedKeys(values);
            if (customizedDroppedKeys.Count > 0)
            {
                log?.LogWarning(
                    $"[{spec.CreatureName}] These customized legacy settings are now authored source tuning and were not carried forward: "
                    + string.Join(", ", customizedDroppedKeys));
            }

            return true;
        }

        private static string GetBackupPath(string configPath, string creatureName)
        {
            string first = configPath + ".pre-dawn.bak";
            if (!File.Exists(first))
                return first;

            for (int suffix = 2; suffix < 1000; suffix++)
            {
                string candidate = configPath + $".pre-dawn.{suffix}.bak";
                if (!File.Exists(candidate))
                    return candidate;
            }

            throw new IOException($"Could not allocate a {creatureName} config backup filename.");
        }
    }

    /// <summary>
    /// One creature's legacy config layout: the entries that identify it, the entries
    /// that were dropped, and how to write the current layout from it.
    /// </summary>
    internal sealed class LegacyMigrationSpec
    {
        private readonly IReadOnlyList<ConfigDefinition> _legacyDefinitions;
        private readonly IReadOnlyList<string> _legacySections;
        private readonly IReadOnlyDictionary<ConfigDefinition, string> _removedDefaults;
        private readonly Action<LegacyConfigValues, MigratedConfigWriter> _build;

        /// <summary>
        /// Creates a spec. Every trigger (legacy definitions, legacy sections and removed
        /// entries) must name something the current config never binds.
        /// </summary>
        /// <param name="creatureName">Name used in log lines and backup errors.</param>
        /// <param name="legacyDefinitions">Legacy-only entries whose presence marks a legacy file.</param>
        /// <param name="legacySections">Legacy-only sections whose presence marks a legacy file.</param>
        /// <param name="removedDefaults">Legacy entries with no current equivalent, keyed to their old defaults.</param>
        /// <param name="build">Writes the current-layout entries from the legacy values.</param>
        internal LegacyMigrationSpec(
            string creatureName,
            IReadOnlyList<ConfigDefinition> legacyDefinitions,
            IReadOnlyList<string> legacySections,
            IReadOnlyDictionary<ConfigDefinition, string> removedDefaults,
            Action<LegacyConfigValues, MigratedConfigWriter> build)
        {
            CreatureName = creatureName;
            _legacyDefinitions = legacyDefinitions ?? Array.Empty<ConfigDefinition>();
            _legacySections = legacySections ?? Array.Empty<string>();
            _removedDefaults = removedDefaults ?? new Dictionary<ConfigDefinition, string>();
            _build = build ?? throw new ArgumentNullException(nameof(build));
        }

        /// <summary>Name used in log lines and backup errors.</summary>
        internal string CreatureName { get; }

        /// <summary>True when the file contains any legacy-only definition or section.</summary>
        internal bool IsLegacy(LegacyConfigValues values)
        {
            for (int i = 0; i < _legacyDefinitions.Count; i++)
            {
                if (values.Contains(_legacyDefinitions[i]))
                    return true;
            }

            for (int i = 0; i < _legacySections.Count; i++)
            {
                if (values.ContainsSection(_legacySections[i]))
                    return true;
            }

            foreach (ConfigDefinition definition in _removedDefaults.Keys)
            {
                if (values.Contains(definition))
                    return true;
            }

            return false;
        }

        /// <summary>Writes the current-layout entries for <paramref name="values"/>.</summary>
        internal void Build(LegacyConfigValues values, MigratedConfigWriter writer)
        {
            _build(values, writer);
        }

        /// <summary>Removed entries whose file value differs from the old default.</summary>
        internal List<string> FindCustomizedDroppedKeys(LegacyConfigValues values)
        {
            var customized = new List<string>();
            foreach (KeyValuePair<ConfigDefinition, string> removed in _removedDefaults)
            {
                if (!values.TryGet(removed.Key, out string actual)
                    || ValuesEquivalent(actual, removed.Value))
                {
                    continue;
                }

                customized.Add($"{removed.Key.Section}.{removed.Key.Key}");
            }

            customized.Sort(StringComparer.OrdinalIgnoreCase);
            return customized;
        }

        private static bool ValuesEquivalent(string left, string right)
        {
            if (string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase))
                return true;

            return float.TryParse(left, NumberStyles.Float, CultureInfo.InvariantCulture, out float leftNumber)
                && float.TryParse(right, NumberStyles.Float, CultureInfo.InvariantCulture, out float rightNumber)
                && Math.Abs(leftNumber - rightNumber) < 0.0001f;
        }
    }

    /// <summary>
    /// Raw entries of a config file, with numbered sections (for example "40 - Movement")
    /// also reachable under their current unnumbered names.
    /// </summary>
    internal sealed class LegacyConfigValues
    {
        private readonly Dictionary<(string Section, string Key), string> _values =
            new Dictionary<(string Section, string Key), string>();
        private readonly Dictionary<(string Section, string Key), string> _numberedValues =
            new Dictionary<(string Section, string Key), string>();
        private readonly HashSet<string> _sections = new HashSet<string>(StringComparer.Ordinal);

        private LegacyConfigValues()
        {
        }

        /// <summary>Reads every <c>key = value</c> line of the file at <paramref name="path"/>.</summary>
        internal static LegacyConfigValues Read(string path)
        {
            var result = new LegacyConfigValues();
            string section = string.Empty;
            string currentName = null;

            foreach (string rawLine in File.ReadAllLines(path))
            {
                string line = rawLine.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal))
                    continue;

                if (line.StartsWith("[", StringComparison.Ordinal)
                    && line.EndsWith("]", StringComparison.Ordinal))
                {
                    section = line.Substring(1, line.Length - 2);
                    result._sections.Add(section);
                    string renamed = ConfigSectionNameMigration.RenameSectionHeaders(line, out int renameCount);
                    currentName = renameCount > 0 ? renamed.Substring(1, renamed.Length - 2) : null;
                    continue;
                }

                int separator = line.IndexOf('=');
                if (separator <= 0)
                    continue;

                string key = line.Substring(0, separator).Trim();
                string value = line.Substring(separator + 1).Trim();
                result._values[(section, key)] = value;
                if (currentName != null)
                    result._numberedValues[(currentName, key)] = value;
            }

            return result;
        }

        /// <summary>True when the file has exactly this section and key.</summary>
        internal bool Contains(ConfigDefinition definition)
        {
            return _values.ContainsKey((definition.Section, definition.Key));
        }

        /// <summary>True when the file has a header for exactly this section.</summary>
        internal bool ContainsSection(string section)
        {
            return _sections.Contains(section);
        }

        /// <summary>
        /// True when the file has the current-layout marker in any accepted section
        /// (see <see cref="LegacyConfigMigrator.IsCurrentLayoutMarker"/>).
        /// </summary>
        internal bool ContainsCurrentLayoutMarker()
        {
            foreach ((string Section, string Key) entry in _values.Keys)
            {
                if (LegacyConfigMigrator.IsCurrentLayoutMarker(entry.Section, entry.Key))
                    return true;
            }

            return false;
        }

        /// <summary>Reads exactly this section and key.</summary>
        internal bool TryGet(ConfigDefinition definition, out string value)
        {
            return _values.TryGetValue((definition.Section, definition.Key), out value);
        }

        /// <summary>
        /// Finds the value for a current entry: the unnumbered section first, then its
        /// numbered predecessor, then each legacy definition in order. Null when absent.
        /// </summary>
        internal string Find(string section, string key, params ConfigDefinition[] legacy)
        {
            if (_values.TryGetValue((section, key), out string value))
                return value;
            if (_numberedValues.TryGetValue((section, key), out value))
                return value;

            for (int i = 0; i < legacy.Length; i++)
            {
                if (_values.TryGetValue((legacy[i].Section, legacy[i].Key), out value))
                    return value;
            }

            return null;
        }
    }

    /// <summary>
    /// Builds the migrated config text. Entries without a value are omitted so the
    /// current <c>Bind</c> default applies to them.
    /// </summary>
    internal sealed class MigratedConfigWriter
    {
        private readonly LegacyConfigValues _values;
        private readonly StringBuilder _text = new StringBuilder();
        private readonly HashSet<(string Section, string Key)> _written =
            new HashSet<(string Section, string Key)>();
        private string _section;

        internal MigratedConfigWriter(LegacyConfigValues values)
        {
            _values = values;
        }

        /// <summary>Writes one entry; a null value is skipped.</summary>
        internal void Write(string section, string key, string value)
        {
            if (value == null)
                return;

            if (!string.Equals(section, _section, StringComparison.Ordinal))
            {
                if (_text.Length > 0)
                    _text.AppendLine();

                _text.Append('[').Append(section).AppendLine("]");
                _section = section;
            }

            _text.Append(key).Append(" = ").AppendLine(value);
            _written.Add((section, key));
        }

        /// <summary>Writes a current entry from the value <see cref="LegacyConfigValues.Find"/> returns.</summary>
        internal void Carry(string section, string key, params ConfigDefinition[] legacy)
        {
            Write(section, key, _values.Find(section, key, legacy));
        }

        /// <summary>
        /// Writes <c>Spawning.SpawnWeightMultiplier</c>: an existing multiplier, else the
        /// legacy absolute weight divided by <paramref name="legacyBaseWeight"/> and clamped
        /// to the bound 0-5 range, else 1.
        /// </summary>
        internal void CarrySpawnWeightMultiplier(ConfigDefinition legacyWeight, float legacyBaseWeight)
        {
            string multiplier = _values.Find(
                LegacyConfigMigrator.CurrentLayoutMarker.Section,
                LegacyConfigMigrator.CurrentLayoutMarker.Key);
            if (string.IsNullOrWhiteSpace(multiplier))
            {
                multiplier = "1";
                if (_values.TryGet(legacyWeight, out string weightText)
                    && float.TryParse(weightText, NumberStyles.Float, CultureInfo.InvariantCulture, out float weight))
                {
                    float normalized = Math.Max(0f, Math.Min(5f, weight / legacyBaseWeight));
                    multiplier = normalized.ToString("0.###", CultureInfo.InvariantCulture);
                }
            }

            Write(
                LegacyConfigMigrator.CurrentLayoutMarker.Section,
                LegacyConfigMigrator.CurrentLayoutMarker.Key,
                multiplier);
        }

        /// <summary>True when an entry for exactly this section and key was written.</summary>
        internal bool HasWritten(ConfigDefinition definition)
        {
            return _written.Contains((definition.Section, definition.Key));
        }

        /// <summary>The migrated config text.</summary>
        public override string ToString()
        {
            return _text.ToString();
        }
    }
}
