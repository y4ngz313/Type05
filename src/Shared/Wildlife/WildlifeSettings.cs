using BepInEx.Configuration;
using BepInEx.Logging;

namespace Y4NGZMonsters.Shared
{
    // Compiled into each wildlife DLL, with a separate config per plugin GUID.
    internal sealed class WildlifeSettings
    {
        internal readonly bool Elephant;
        internal readonly string Name;
        internal readonly ConfigEntry<bool> Enabled, CrushEnabled, ScrapEnabled, DrinkEnabled;
        internal readonly ConfigEntry<float> WalkSpeed, SpawnWeightMultiplier, PowerLevel;
        internal readonly ConfigEntry<int> MaxCount;
        internal readonly ConfigEntry<string> MoonWeightOverrides;

        internal WildlifeSettings(ConfigFile config, ManualLogSource log, string name, bool elephant)
        {
            Name = name;
            Elephant = elephant;
            using (ConfigPersistence.BeginBinding(config, log, name))
            {
                Enabled = config.Bind("General", "Enabled", true,
                    "Allow natural daytime spawns. The prefab stays registered on all peers.");
                SpawnWeightMultiplier = config.Bind("Spawning", "SpawnWeightMultiplier", 1f,
                    new ConfigDescription("Host multiplier for daytime spawns.", new AcceptableValueRange<float>(0f, 5f)));
                MoonWeightOverrides = config.Bind("Spawning", "MoonWeightOverrides", "",
                    "Comma-separated moon weights, e.g. Vow:12,March:8. Zero disables a moon.");
                PowerLevel = config.Bind("Spawning", "PowerLevel", elephant ? 1f : 0.5f,
                    new ConfigDescription("Daytime power cost per individual.", new AcceptableValueRange<float>(0.1f, 10f)));
                if (!elephant)
                    MaxCount = config.Bind("Spawning", "MaxCount", 4,
                        new ConfigDescription("Maximum hares. Even caps allow pairs, odd caps spawn singly. Applies on restart.",
                            new AcceptableValueRange<int>(1, 12)));
                WalkSpeed = config.Bind("Behavior", "WalkSpeed", elephant ? 1.7f : 1.8f,
                    new ConfigDescription("Roaming speed in metres per second.", new AcceptableValueRange<float>(0.5f, 3f)));
                if (elephant)
                {
                    CrushEnabled = config.Bind("Behavior", "CrushEnabled", true, "Allow landing feet to crush living creatures.");
                    ScrapEnabled = config.Bind("Behavior", "ScrapEnabled", true, "Inspect and carry loose outdoor scrap.");
                    DrinkEnabled = config.Bind("Behavior", "DrinkEnabled", true, "Drink and shower at reachable water.");
                }
            }
        }
    }
}
