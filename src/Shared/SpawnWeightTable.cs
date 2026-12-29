using System;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Authored per-creature spawn weights by moon tier and interior archetype,
    /// plus the resolution arithmetic. Independent of DawnLib and Unity so the
    /// tables can be regression-tested without a game process;
    /// <see cref="ContextualSpawnWeights"/> maps Dawn moons and dungeons onto
    /// <see cref="MoonTier"/> and <see cref="Interior"/>.
    /// </summary>
    internal readonly struct SpawnWeightTable
    {
        /// <summary>Largest weight a creature can report to DawnLib.</summary>
        internal const int MaximumWeight = 100;

        /// <summary>Largest accepted <c>SpawnWeightMultiplier</c> config value.</summary>
        internal const float MaximumMultiplier = 5f;

        /// <summary>Early counterplay on most moons, with a preference for facilities.</summary>
        internal static readonly SpawnWeightTable EyeMonster = new SpawnWeightTable(
            defaultWeight: 4, paid: 6,
            experimentation: 4, assurance: 5, vow: 4, offense: 6, march: 5, adamance: 7,
            embrion: 3, rend: 6, dine: 7, titan: 9, artifice: 9,
            facility: 1f, mansion: 0.75f, mineshaft: 0.75f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Rare on early routes and absent from Experimentation by default.</summary>
        internal static readonly SpawnWeightTable SimonSays = new SpawnWeightTable(
            defaultWeight: 1, paid: 3,
            experimentation: 0, assurance: 1, vow: 1, offense: 3, march: 2, adamance: 3,
            embrion: 1, rend: 3, dine: 4, titan: 6, artifice: 6,
            facility: 1.25f, mansion: 1f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Favours ornate interiors and Dine.</summary>
        internal static readonly SpawnWeightTable Hushdoll = new SpawnWeightTable(
            defaultWeight: 2, paid: 4,
            experimentation: 1, assurance: 2, vow: 3, offense: 2, march: 3, adamance: 4,
            embrion: 2, rend: 6, dine: 8, titan: 4, artifice: 5,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Favours facilities, particularly on industrial routes.</summary>
        internal static readonly SpawnWeightTable Harmonic = new SpawnWeightTable(
            defaultWeight: 4, paid: 6,
            experimentation: 4, assurance: 5, vow: 4, offense: 7, march: 5, adamance: 5,
            embrion: 3, rend: 5, dine: 5, titan: 7, artifice: 8,
            facility: 1f, mansion: 0.75f, mineshaft: 0.5f, other: 0.5f,
            mansionFirst: false, broadInteriorTags: false);

        /// <summary>Favours haunted interiors and Rend.</summary>
        internal static readonly SpawnWeightTable Passenger = new SpawnWeightTable(
            defaultWeight: 1, paid: 3,
            experimentation: 0, assurance: 1, vow: 2, offense: 1, march: 2, adamance: 3,
            embrion: 1, rend: 7, dine: 4, titan: 3, artifice: 5,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>More common around industrial sites and on late routes.</summary>
        internal static readonly SpawnWeightTable Snipjack = new SpawnWeightTable(
            defaultWeight: 3, paid: 5,
            experimentation: 1, assurance: 3, vow: 2, offense: 5, march: 4, adamance: 6,
            embrion: 2, rend: 5, dine: 5, titan: 8, artifice: 9,
            facility: 1f, mansion: 0.75f, mineshaft: 0.5f, other: 0.5f,
            mansionFirst: false, broadInteriorTags: false);

        /// <summary>Rare early, with a preference for manors.</summary>
        internal static readonly SpawnWeightTable CrookedChoir = new SpawnWeightTable(
            defaultWeight: 3, paid: 5,
            experimentation: 2, assurance: 3, vow: 4, offense: 4, march: 5, adamance: 6,
            embrion: 2, rend: 7, dine: 7, titan: 8, artifice: 9,
            facility: 1f, mansion: 20f / 15f, mineshaft: 10f / 15f, other: 10f / 15f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Daytime herds favour Assurance and Offense.</summary>
        internal static readonly SpawnWeightTable BeetleBull = new SpawnWeightTable(
            defaultWeight: 6, paid: 5,
            experimentation: 7, assurance: 15, vow: 10, offense: 13, march: 8, adamance: 12,
            embrion: 2, rend: 1, dine: 1, titan: 0, artifice: 4,
            preferred: Habitat.Open | Habitat.Dry,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Solitary daytime bird most common on Adamance.</summary>
        internal static readonly SpawnWeightTable Crestfowl = new SpawnWeightTable(
            defaultWeight: 7, paid: 6,
            experimentation: 9, assurance: 11, vow: 10, offense: 8, march: 8, adamance: 15,
            embrion: 2, rend: 2, dine: 2, titan: 1, artifice: 6,
            preferred: Habitat.Open | Habitat.Rocky,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Only Vow, March and Artifice by default. A host can opt another moon in.</summary>
        internal static readonly SpawnWeightTable BlindElephant = new SpawnWeightTable(
            defaultWeight: 0, paid: 0,
            experimentation: 0, assurance: 0, vow: 3, offense: 0, march: 5, adamance: 0,
            embrion: 0, rend: 0, dine: 0, titan: 0, artifice: 2,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Daytime pairs favour Vow and March.</summary>
        internal static readonly SpawnWeightTable RingEar = new SpawnWeightTable(
            defaultWeight: 7, paid: 6,
            experimentation: 8, assurance: 7, vow: 18, offense: 6, march: 16, adamance: 11,
            embrion: 2, rend: 4, dine: 4, titan: 1, artifice: 6,
            preferred: Habitat.Open | Habitat.Woodland,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Stalker of forests and snowy wilderness.</summary>
        internal static readonly SpawnWeightTable Moder = new SpawnWeightTable(
            defaultWeight: 4, paid: 6,
            experimentation: 2, assurance: 4, vow: 10, offense: 5, march: 12, adamance: 8,
            embrion: 1, rend: 14, dine: 14, titan: 3, artifice: 6,
            preferred: Habitat.Woodland | Habitat.Snow,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Dusk predator most common on Adamance and Artifice.</summary>
        internal static readonly SpawnWeightTable Gryphon = new SpawnWeightTable(
            defaultWeight: 2, paid: 4,
            experimentation: 0, assurance: 4, vow: 5, offense: 8, march: 6, adamance: 10,
            embrion: 1, rend: 2, dine: 2, titan: 0, artifice: 9,
            preferred: Habitat.Open | Habitat.Rocky,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        // Unchanged moon progression for the other packages.
        internal static readonly SpawnWeightTable Warden = new SpawnWeightTable(
            defaultWeight: 6, paid: 10,
            experimentation: 4, assurance: 6, vow: 6, offense: 8, march: 8, adamance: 10,
            embrion: 8, rend: 11, dine: 11, titan: 13, artifice: 13,
            facility: 1.25f, mansion: 0.75f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        internal static readonly SpawnWeightTable Type05 = new SpawnWeightTable(
            defaultWeight: 3, paid: 8,
            experimentation: 1, assurance: 3, vow: 3, offense: 5, march: 5, adamance: 7,
            embrion: 5, rend: 9, dine: 9, titan: 11, artifice: 11,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        // Dine's own indoor weights add up to about 104, a fraction of the other hard moons', so the three Phenomena
        // creatures weigh little there: together about 7% of its picks, as on those moons.
        internal static readonly SpawnWeightTable BoiledOne = new SpawnWeightTable(
            defaultWeight: 3, paid: 8,
            experimentation: 1, assurance: 3, vow: 3, offense: 5, march: 5, adamance: 7,
            embrion: 5, rend: 9, dine: 2, titan: 11, artifice: 11,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        internal static readonly SpawnWeightTable Anklager = new SpawnWeightTable(
            defaultWeight: 3, paid: 8,
            experimentation: 1, assurance: 3, vow: 3, offense: 5, march: 5, adamance: 7,
            embrion: 5, rend: 9, dine: 2, titan: 11, artifice: 11,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        internal static readonly SpawnWeightTable Locust = new SpawnWeightTable(
            defaultWeight: 6, paid: 10,
            experimentation: 4, assurance: 6, vow: 6, offense: 8, march: 8, adamance: 10,
            embrion: 8, rend: 12, dine: 4, titan: 14, artifice: 14,
            facility: 1f, mansion: 1f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Exact vanilla moons, excluded locations and modded fallbacks.</summary>
        internal enum MoonTier
        {
            /// <summary>No moon context, or a free or unclassified custom moon.</summary>
            Default,
            /// <summary>Company, unimplemented and test moons have zero base weight.</summary>
            Disabled,
            Experimentation,
            Assurance,
            Vow,
            Offense,
            March,
            Adamance,
            Embrion,
            Rend,
            Dine,
            Titan,
            Artifice,
            Liquidation,
            /// <summary>Any other paid moon, including modded moons tagged paid.</summary>
            Paid,
        }

        [Flags]
        internal enum Habitat { Unknown = 0, Open = 1, Woodland = 2, Rocky = 4, Snow = 8, Dry = 16, Barren = 32 }

        /// <summary>Interior archetypes that share one authored multiplier.</summary>
        internal enum Interior
        {
            /// <summary>No dungeon context: multiplier 1.</summary>
            Unknown,
            /// <summary>Facility flows and industrial/mechanical/factory interiors.</summary>
            Facility,
            /// <summary>Mansion flow and gothic/grand/ornate interiors.</summary>
            Mansion,
            /// <summary>Mineshaft flow and cavern/quarry/flooded interiors.</summary>
            Mineshaft,
            /// <summary>Any interior matching none of the archetypes.</summary>
            Other,
        }

        /// <summary>Weight without moon context, and for free moons without a tier.</summary>
        internal readonly int DefaultWeight;
        internal readonly Habitat Preferred;
        private readonly int Paid;
        private readonly int Experimentation, Assurance, Vow, Offense, March, Adamance;
        private readonly int Embrion, Rend, Dine, Titan, Artifice;
        /// <summary>Facility interior multiplier.</summary>
        internal readonly float Facility;
        /// <summary>Mansion interior multiplier.</summary>
        internal readonly float Mansion;
        /// <summary>Mineshaft interior multiplier.</summary>
        internal readonly float Mineshaft;
        /// <summary>Multiplier for interiors matching no archetype.</summary>
        internal readonly float Other;
        /// <summary>Whether an interior matching both mansion and facility counts as mansion.</summary>
        internal readonly bool MansionFirst;
        /// <summary>
        /// Whether the bunker tag counts as facility and the lavish/eerie tags
        /// count as mansion. Harmonic and Snipjack predate those tags and treat
        /// such interiors as <see cref="Interior.Other"/>.
        /// </summary>
        internal readonly bool BroadInteriorTags;

        private SpawnWeightTable(
            int defaultWeight,
            int paid,
            int experimentation,
            int assurance,
            int vow,
            int offense,
            int march,
            int adamance,
            int embrion,
            int rend,
            int dine,
            int titan,
            int artifice,
            float facility,
            float mansion,
            float mineshaft,
            float other,
            bool mansionFirst,
            bool broadInteriorTags,
            Habitat preferred = Habitat.Unknown)
        {
            DefaultWeight = defaultWeight;
            Preferred = preferred;
            Paid = paid;
            Experimentation = experimentation;
            Assurance = assurance;
            Vow = vow;
            Offense = offense;
            March = march;
            Adamance = adamance;
            Embrion = embrion;
            Rend = rend;
            Dine = dine;
            Titan = titan;
            Artifice = artifice;
            Facility = facility;
            Mansion = mansion;
            Mineshaft = mineshaft;
            Other = other;
            MansionFirst = mansionFirst;
            BroadInteriorTags = broadInteriorTags;
        }

        // Explicit terrain tags can reduce the generic custom-moon weight.
        // Absence of tags is not evidence of unsuitable terrain. Mixed terrain
        // only needs one matching tag. Never enable a zero-weight species here.
        internal int GetMoonWeight(MoonTier tier, Habitat actual)
        {
            int weight = GetMoonWeight(tier);
            if ((tier != MoonTier.Default && tier != MoonTier.Paid) || Preferred == Habitat.Unknown ||
                actual == Habitat.Unknown || (actual & Preferred) != 0) return weight;
            return (weight + 1) / 2;
        }

        /// <summary>Returns the authored base weight for a moon tier.</summary>
        internal int GetMoonWeight(MoonTier tier)
        {
            switch (tier)
            {
                case MoonTier.Disabled: return 0;
                case MoonTier.Experimentation: return Experimentation;
                case MoonTier.Assurance: return Assurance;
                case MoonTier.Vow: return Vow;
                case MoonTier.Offense: return Offense;
                case MoonTier.March: return March;
                case MoonTier.Adamance: return Adamance;
                case MoonTier.Embrion: return Embrion;
                case MoonTier.Rend: return Rend;
                case MoonTier.Dine: return Dine;
                case MoonTier.Liquidation: // Retain Titan's weight if a mod implements Liquidation.
                case MoonTier.Titan: return Titan;
                case MoonTier.Artifice: return Artifice;
                case MoonTier.Paid: return Paid;
                default: return DefaultWeight;
            }
        }

        /// <summary>
        /// Picks the archetype for an interior that matched the given groups,
        /// honouring <see cref="MansionFirst"/> when both mansion and facility match.
        /// </summary>
        internal Interior ClassifyInterior(bool isFacility, bool isMansion, bool isMineshaft)
        {
            if (MansionFirst && isMansion)
                return Interior.Mansion;
            if (isFacility)
                return Interior.Facility;
            if (isMansion)
                return Interior.Mansion;
            if (isMineshaft)
                return Interior.Mineshaft;

            return Interior.Other;
        }

        /// <summary>Returns the authored multiplier for an interior archetype.</summary>
        internal float GetInteriorMultiplier(Interior interior)
        {
            switch (interior)
            {
                case Interior.Facility: return Facility;
                case Interior.Mansion: return Mansion;
                case Interior.Mineshaft: return Mineshaft;
                case Interior.Other: return Other;
                default: return 1f;
            }
        }

        /// <summary>
        /// Scales a (possibly user-overridden) moon weight by the interior and
        /// config multipliers. A weight or multiplier of zero disables the
        /// spawn; any positive product rounds to at least 1, so a weight-1 moon
        /// in a half-weight interior can still spawn.
        /// </summary>
        internal static int Scale(int moonWeight, float interiorMultiplier, float configMultiplier)
        {
            if (moonWeight <= 0)
                return 0;

            float multiplier = Math.Max(0f, Math.Min(MaximumMultiplier, configMultiplier));
            float weight = moonWeight * interiorMultiplier * multiplier;
            if (!(weight > 0f))
                return 0;

            return Math.Min(MaximumWeight, Math.Max(1, (int)Math.Round(weight)));
        }
    }
}
