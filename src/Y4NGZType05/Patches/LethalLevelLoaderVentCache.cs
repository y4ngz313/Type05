using System;
using System.Reflection;
using HarmonyLib;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05.Patches
{
    /// <summary>
    /// LethalLevelLoader remembers the vent in its SpawnEnemyFromVent prefix and reports the enemy of the next
    /// SpawnEnemyGameObject as spawned from it. A Type-05 roll that spawns no robot at once forgets that vent
    /// here. Without LethalLevelLoader this does nothing.
    /// </summary>
    internal static class LethalLevelLoaderVentCache
    {
        private const string PluginGuid = "imabatby.lethallevelloader";
        private const string TypeName = "LethalLevelLoader.EventPatches";
        private const string FieldName = "cachedSelectedVent";

        private static FieldInfo _field;
        private static bool _resolved;

        /// <summary>Forgets vent when LethalLevelLoader holds it.</summary>
        internal static void Clear(EnemyVent vent)
        {
            FieldInfo field = Field();
            if (field != null && ReferenceEquals(field.GetValue(null), vent))
                field.SetValue(null, null);
        }

        // Looked up in LethalLevelLoader's own assembly: AccessTools.TypeByName would scan every loaded type and
        // log HarmonyX's own warning when the mod is absent.
        private static FieldInfo Field()
        {
            if (_resolved)
                return _field;

            _resolved = true;
            Type type = LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly assembly)
                ? assembly.GetType(TypeName, false)
                : null;
            FieldInfo field = type != null ? AccessTools.Field(type, FieldName) : null;
            _field = field != null && field.IsStatic ? field : null;
            Plugin.Log.LogInfo(_field != null
                ? $"[Type05] LethalLevelLoader vent cache found ({TypeName}.{FieldName}); a roll that spawns no robot clears it."
                : $"[Type05] LethalLevelLoader vent cache not found ({TypeName}.{FieldName}); nothing to clear.");
            return _field;
        }
    }
}
