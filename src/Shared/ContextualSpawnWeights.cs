using System;
using Dawn;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Contextual DawnLib spawn policy shared by every creature. Maps the Dawn
    /// moon and dungeon onto a <see cref="SpawnWeightTable"/>, applies the
    /// user's moon overrides to the authored weight, then scales by interior
    /// and the live <c>SpawnWeightMultiplier</c>. Each creature derives a thin
    /// sealed class that supplies its table and display name.
    /// </summary>
    internal abstract class ContextualSpawnWeights : IWeighted, IContextualWeighted<SpawnWeightContext>
    {
        private readonly SpawnWeightTable _table;
        private readonly Func<float> _multiplier;
        private readonly MoonWeightOverrides _moonOverrides;

        /// <summary>Creates the policy for one creature.</summary>
        protected ContextualSpawnWeights(
            SpawnWeightTable table,
            string creatureName,
            Func<float> multiplier,
            Func<string> moonOverrides,
            Action<string> logWarning)
        {
            _table = table;
            _multiplier = multiplier ?? throw new ArgumentNullException(nameof(multiplier));
            _moonOverrides = new MoonWeightOverrides(moonOverrides, logWarning, creatureName);
        }

        /// <summary>Weight used when DawnLib provides no moon or dungeon context.</summary>
        public int GetWeight()
        {
            return SpawnWeightTable.Scale(_table.DefaultWeight, 1f, _multiplier());
        }

        /// <summary>Weight for the given moon and dungeon, after moon overrides.</summary>
        public int GetWeight(SpawnWeightContext context)
        {
            int moonWeight = _table.GetMoonWeight(GetMoonTier(context.Moon));
            moonWeight = _moonOverrides.Resolve(context.Moon, moonWeight);
            float interiorMultiplier = _table.GetInteriorMultiplier(GetInterior(context.Dungeon));
            return SpawnWeightTable.Scale(moonWeight, interiorMultiplier, _multiplier());
        }

        private static SpawnWeightTable.MoonTier GetMoonTier(DawnMoonInfo moon)
        {
            if (moon == null)
                return SpawnWeightTable.MoonTier.Default;

            NamespacedKey<DawnMoonInfo> key = moon.TypedKey;
            if (moon.HasTag(Tags.Company)
                || moon.HasTag(Tags.Unimplemented)
                || KeyEquals(key, MoonKeys.Test))
            {
                return SpawnWeightTable.MoonTier.Disabled;
            }

            if (KeyEquals(key, MoonKeys.Experimentation))
                return SpawnWeightTable.MoonTier.Experimentation;
            if (KeyEquals(key, MoonKeys.Assurance)
                || KeyEquals(key, MoonKeys.Vow))
            {
                return SpawnWeightTable.MoonTier.AssuranceVow;
            }
            if (KeyEquals(key, MoonKeys.Offense)
                || KeyEquals(key, MoonKeys.March)
                || KeyEquals(key, MoonKeys.Embrion))
            {
                return SpawnWeightTable.MoonTier.OffenseMarchEmbrion;
            }
            if (KeyEquals(key, MoonKeys.Adamance))
                return SpawnWeightTable.MoonTier.Adamance;
            if (KeyEquals(key, MoonKeys.Rend)
                || KeyEquals(key, MoonKeys.Dine))
            {
                return SpawnWeightTable.MoonTier.RendDine;
            }
            if (KeyEquals(key, MoonKeys.Titan)
                || KeyEquals(key, MoonKeys.Artifice)
                || KeyEquals(key, MoonKeys.Liquidation))
            {
                return SpawnWeightTable.MoonTier.TitanArtificeLiquidation;
            }

            return moon.HasTag(Tags.Paid)
                ? SpawnWeightTable.MoonTier.Paid
                : SpawnWeightTable.MoonTier.Default;
        }

        private SpawnWeightTable.Interior GetInterior(DawnDungeonInfo dungeon)
        {
            if (dungeon == null)
                return SpawnWeightTable.Interior.Unknown;

            NamespacedKey<DawnDungeonInfo> key = dungeon.TypedKey;
            bool broadTags = _table.BroadInteriorTags;
            bool isFacility = KeyEquals(key, DungeonKeys.FacilityFlow)
                || KeyEquals(key, DungeonKeys.FacilityFlowThreeExits)
                || KeyEquals(key, DungeonKeys.FacilityFlowExtraLarge)
                || dungeon.HasTag(Tags.Industrial)
                || dungeon.HasTag(Tags.Mechanical)
                || dungeon.HasTag(Tags.Factory)
                || (broadTags && dungeon.HasTag(Tags.Bunker));
            bool isMansion = KeyEquals(key, DungeonKeys.MansionFlow)
                || dungeon.HasTag(Tags.Gothic)
                || dungeon.HasTag(Tags.Grand)
                || dungeon.HasTag(Tags.Ornate)
                || (broadTags && (dungeon.HasTag(Tags.Lavish) || dungeon.HasTag(Tags.Eerie)));
            bool isMineshaft = KeyEquals(key, DungeonKeys.MineshaftFlow)
                || dungeon.HasTag(Tags.Cavern)
                || dungeon.HasTag(Tags.Quarry)
                || dungeon.HasTag(Tags.Flooded);

            return _table.ClassifyInterior(isFacility, isMansion, isMineshaft);
        }

        private static bool KeyEquals<T>(NamespacedKey<T> left, NamespacedKey<T> right)
            where T : INamespaced
        {
            return left != null && right != null && left.Equals(right);
        }
    }
}
