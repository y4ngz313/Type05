using Dawn;

namespace Y4NGZMonsters.Shared
{
    internal static class DawnMoonWeightOverrides
    {
        internal static int Resolve(
            this MoonWeightOverrides overrides,
            DawnMoonInfo moon,
            int authoredWeight)
        {
            if (overrides == null || moon == null)
                return authoredWeight;

            return overrides.Resolve(
                moon.TypedKey?.ToString(),
                moon.TypedKey?.Key,
                moon.GetConfigName(),
                moon.GetNumberlessPlanetName(),
                authoredWeight);
        }
    }
}
