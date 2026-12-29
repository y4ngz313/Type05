using System;
using Dawn;
using Habitat = Y4NGZMonsters.Shared.SpawnWeightTable.Habitat;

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
            var tier = GetMoonTier(context.Moon);
            bool custom = tier == SpawnWeightTable.MoonTier.Default || tier == SpawnWeightTable.MoonTier.Paid;
            var terrain = custom && _table.Preferred != Habitat.Unknown ? GetHabitat(context.Moon) : Habitat.Unknown;
            int moonWeight = _table.GetMoonWeight(tier, terrain);
            moonWeight = _moonOverrides.Resolve(context.Moon, moonWeight);
            float interiorMultiplier = _table.GetInteriorMultiplier(GetInterior(context.Dungeon));
            return SpawnWeightTable.Scale(moonWeight, interiorMultiplier, _multiplier());
        }

        private static Habitat GetHabitat(DawnMoonInfo moon)
        {
            if (moon == null) return Habitat.Unknown;
            var tags = Habitat.Unknown;
            if (moon.HasTag(Tags.Plains) || moon.HasTag(Tags.Valley)) tags |= Habitat.Open;
            if (moon.HasTag(Tags.Forest) || moon.HasTag(Tags.Marsh)) tags |= Habitat.Woodland;
            if (moon.HasTag(Tags.Rocky) || moon.HasTag(Tags.Canyon)) tags |= Habitat.Rocky;
            if (moon.HasTag(Tags.Tundra)) tags |= Habitat.Snow;
            if (moon.HasTag(Tags.Desert)) tags |= Habitat.Dry;
            if (moon.HasTag(Tags.Wasteland)) tags |= Habitat.Barren;
            return tags;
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
            if (KeyEquals(key, MoonKeys.Assurance))
                return SpawnWeightTable.MoonTier.Assurance;
            if (KeyEquals(key, MoonKeys.Vow))
                return SpawnWeightTable.MoonTier.Vow;
            if (KeyEquals(key, MoonKeys.Offense))
                return SpawnWeightTable.MoonTier.Offense;
            if (KeyEquals(key, MoonKeys.March))
                return SpawnWeightTable.MoonTier.March;
            if (KeyEquals(key, MoonKeys.Adamance))
                return SpawnWeightTable.MoonTier.Adamance;
            if (KeyEquals(key, MoonKeys.Embrion))
                return SpawnWeightTable.MoonTier.Embrion;
            if (KeyEquals(key, MoonKeys.Rend))
                return SpawnWeightTable.MoonTier.Rend;
            if (KeyEquals(key, MoonKeys.Dine))
                return SpawnWeightTable.MoonTier.Dine;
            if (KeyEquals(key, MoonKeys.Titan))
                return SpawnWeightTable.MoonTier.Titan;
            if (KeyEquals(key, MoonKeys.Artifice))
                return SpawnWeightTable.MoonTier.Artifice;
            if (KeyEquals(key, MoonKeys.Liquidation))
                return SpawnWeightTable.MoonTier.Liquidation;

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
