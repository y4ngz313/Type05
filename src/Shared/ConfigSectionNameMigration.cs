using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx.Configuration;
using BepInEx.Logging;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Removes the old numeric sorting prefixes from public config section names
    /// without discarding values from an existing config file.
    /// </summary>
    internal static class ConfigSectionNameMigration
    {
        private static readonly IReadOnlyDictionary<string, string> SectionNames =
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                { "00 - General", "General" },
                { "10 - Spawning", "Spawning" },
                { "20 - Core Stats", "Core Stats" },
                { "20 - Video", "Video" },
                { "30 - Detection", "Detection" },
                { "30 - Encounter Pacing", "Encounter Pacing" },
                { "30 - Encounter Rules", "Encounter Rules" },
                { "40 - Movement", "Movement" },
                { "50 - Combat", "Combat" },
                { "60 - Abilities", "Abilities" },
                { "60 - Presentation", "Presentation" },
                { "60 - Audio", "Audio" },
                { "70 - Audio and Presentation", "Audio and Presentation" },
                { "99 - Diagnostics", "Diagnostics" },
            };

        private static readonly Regex NumberedSectionHeader = new Regex(
            @"^(?<leading>[ \t]*)\[(?<section>00 - General|10 - Spawning|20 - Core Stats|20 - Video|30 - Detection|30 - Encounter Pacing|30 - Encounter Rules|40 - Movement|50 - Combat|60 - Abilities|60 - Presentation|60 - Audio|70 - Audio and Presentation|99 - Diagnostics)\](?<trailing>[ \t]*)(?<carriage>\r?)$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.Multiline);

        internal static bool TryMigrate(ConfigFile config, ManualLogSource log, string creatureName)
        {
            string path = config.ConfigFilePath;
            if (!File.Exists(path))
                return false;

            string backupPath = null;
            try
            {
                string original = File.ReadAllText(path);
                string migrated = RenameSectionHeaders(original, out int replacementCount);
                if (replacementCount == 0)
                    return false;

                backupPath = GetBackupPath(path);
                File.Copy(path, backupPath, false);
                File.WriteAllText(path, migrated, new UTF8Encoding(false));
                config.Reload();

                log?.LogInfo(
                    $"[{creatureName}] Removed numeric prefixes from {replacementCount} config section header(s). " +
                    $"The previous config is backed up at '{backupPath}'.");
                return true;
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
                            $"Automatic restore also failed ({restoreException.Message}). " +
                            $"Restore '{backupPath}' manually before editing the config.";
                    }
                }

                log?.LogWarning(
                    $"[{creatureName}] Could not remove numeric config section prefixes: {exception.Message} {recovery}");
                return false;
            }
        }

        internal static string RenameSectionHeaders(string text, out int replacementCount)
        {
            int count = 0;
            string migrated = NumberedSectionHeader.Replace(text, match =>
            {
                string oldName = match.Groups["section"].Value;
                if (!SectionNames.TryGetValue(oldName, out string newName))
                    return match.Value;

                count++;
                return match.Groups["leading"].Value
                    + "[" + newName + "]"
                    + match.Groups["trailing"].Value
                    + match.Groups["carriage"].Value;
            });

            replacementCount = count;
            return migrated;
        }

        private static string GetBackupPath(string configPath)
        {
            string candidate = configPath + ".pre-section-names.bak";
            int suffix = 1;
            while (File.Exists(candidate))
            {
                candidate = configPath + $".pre-section-names.{suffix}.bak";
                suffix++;
            }

            return candidate;
        }
    }
}
