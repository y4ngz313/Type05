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

        /// <summary>Eye Monster: readable counterplay, present from early moons.</summary>
        internal static readonly SpawnWeightTable EyeMonster = new SpawnWeightTable(
            defaultWeight: 5,
            experimentation: 3, assuranceVow: 5, offenseMarchEmbrion: 7,
            adamance: 9, rendDine: 11, titanArtificeLiquidation: 13, paid: 10,
            facility: 1f, mansion: 0.75f, mineshaft: 0.75f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Simon Says: rare early, favours facility layouts.</summary>
        internal static readonly SpawnWeightTable SimonSays = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1.25f, mansion: 1f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Hushdoll: rare early, favours ornate and eerie interiors.</summary>
        internal static readonly SpawnWeightTable Hushdoll = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Warden: common on every normal moon, favours facility layouts.</summary>
        internal static readonly SpawnWeightTable Warden = new SpawnWeightTable(
            defaultWeight: 6,
            experimentation: 4, assuranceVow: 6, offenseMarchEmbrion: 8,
            adamance: 10, rendDine: 11, titanArtificeLiquidation: 13, paid: 10,
            facility: 1.25f, mansion: 0.75f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Type-05: starts from the Hushdoll's numbers.</summary>
        internal static readonly SpawnWeightTable Type05 = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Harmonic: passive, common, facility-leaning.</summary>
        internal static readonly SpawnWeightTable Harmonic = new SpawnWeightTable(
            defaultWeight: 6,
            experimentation: 4, assuranceVow: 6, offenseMarchEmbrion: 8,
            adamance: 10, rendDine: 12, titanArtificeLiquidation: 14, paid: 10,
            facility: 1f, mansion: 0.75f, mineshaft: 0.5f, other: 0.5f,
            mansionFirst: false, broadInteriorTags: false);

        /// <summary>Passenger: rare early, favours haunted mansion-like interiors.</summary>
        internal static readonly SpawnWeightTable Passenger = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Boiled One: starts from the Passenger's numbers as the other intangible inside haunt.</summary>
        internal static readonly SpawnWeightTable BoiledOne = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Anklager: starts from the Boiled One's numbers as the other unkillable inside watcher.</summary>
        internal static readonly SpawnWeightTable Anklager = new SpawnWeightTable(
            defaultWeight: 3,
            experimentation: 1, assuranceVow: 3, offenseMarchEmbrion: 5,
            adamance: 7, rendDine: 9, titanArtificeLiquidation: 11, paid: 8,
            facility: 1f, mansion: 1.25f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>Snipjack: below Harmonic early, clear late-moon presence.</summary>
        internal static readonly SpawnWeightTable Snipjack = new SpawnWeightTable(
            defaultWeight: 4,
            experimentation: 2, assuranceVow: 4, offenseMarchEmbrion: 6,
            adamance: 8, rendDine: 10, titanArtificeLiquidation: 12, paid: 9,
            facility: 1f, mansion: 0.75f, mineshaft: 0.5f, other: 0.5f,
            mansionFirst: false, broadInteriorTags: false);

        /// <summary>Locust: starts from the Kettleman's numbers as the other single lethal inside hunter.</summary>
        internal static readonly SpawnWeightTable Locust = new SpawnWeightTable(
            defaultWeight: 6,
            experimentation: 4, assuranceVow: 6, offenseMarchEmbrion: 8,
            adamance: 10, rendDine: 12, titanArtificeLiquidation: 14, paid: 10,
            facility: 1f, mansion: 1f, mineshaft: 0.5f, other: 0.75f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Crooked Choir: facility 15, manor 20, mineshaft/unknown 10 on normal moons.</summary>
        internal static readonly SpawnWeightTable CrookedChoir = new SpawnWeightTable(
            defaultWeight: 15,
            experimentation: 15, assuranceVow: 15, offenseMarchEmbrion: 15,
            adamance: 15, rendDine: 15, titanArtificeLiquidation: 15, paid: 15,
            facility: 1f, mansion: 20f / 15f, mineshaft: 10f / 15f, other: 10f / 15f,
            mansionFirst: true, broadInteriorTags: true);

        /// <summary>
        /// Beetle Bull: daytime herd grazer, common on open moons (Assurance, Vow, Adamance),
        /// rare on Rend/Dine and Titan. It lives outside, so every interior multiplier is 1.
        /// </summary>
        internal static readonly SpawnWeightTable BeetleBull = new SpawnWeightTable(
            defaultWeight: 15,
            experimentation: 12, assuranceVow: 25, offenseMarchEmbrion: 20,
            adamance: 25, rendDine: 4, titanArtificeLiquidation: 3, paid: 12,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>
        /// Crestfowl: a solitary daytime bird, most common on the open temperate moons (Assurance, Vow, Adamance),
        /// rare in snow and on the late moons. It lives outside, so every interior multiplier is 1.
        /// </summary>
        internal static readonly SpawnWeightTable Crestfowl = new SpawnWeightTable(
            defaultWeight: 10,
            experimentation: 10, assuranceVow: 20, offenseMarchEmbrion: 16,
            adamance: 22, rendDine: 4, titanArtificeLiquidation: 4, paid: 10,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        // Both roam outdoors. The elephant is a rare singleton, the hares arrive in pairs.
        internal static readonly SpawnWeightTable BlindElephant = new SpawnWeightTable(
            defaultWeight: 5, experimentation: 3, assuranceVow: 8, offenseMarchEmbrion: 10,
            adamance: 8, rendDine: 3, titanArtificeLiquidation: 2, paid: 5,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        internal static readonly SpawnWeightTable RingEar = new SpawnWeightTable(
            defaultWeight: 14, experimentation: 12, assuranceVow: 22, offenseMarchEmbrion: 18,
            adamance: 20, rendDine: 8, titanArtificeLiquidation: 6, paid: 12,
            facility: 1f, mansion: 1f, mineshaft: 1f, other: 1f,
            mansionFirst: false, broadInteriorTags: true);

        /// <summary>Moon groups that share one authored weight.</summary>
        internal enum MoonTier
        {
            /// <summary>No moon context, or a free moon without an authored tier.</summary>
            Default,
            /// <summary>Company, unimplemented and test moons: never spawns.</summary>
            Disabled,
            /// <summary>Experimentation.</summary>
            Experimentation,
            /// <summary>Assurance and Vow.</summary>
            AssuranceVow,
            /// <summary>Offense, March and Embrion.</summary>
            OffenseMarchEmbrion,
            /// <summary>Adamance.</summary>
            Adamance,
            /// <summary>Rend and Dine.</summary>
            RendDine,
            /// <summary>Titan, Artifice and Liquidation.</summary>
            TitanArtificeLiquidation,
            /// <summary>Any other paid moon, including modded moons tagged paid.</summary>
            Paid,
        }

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
        /// <summary>Experimentation weight.</summary>
        internal readonly int Experimentation;
        /// <summary>Assurance and Vow weight.</summary>
        internal readonly int AssuranceVow;
        /// <summary>Offense, March and Embrion weight.</summary>
        internal readonly int OffenseMarchEmbrion;
        /// <summary>Adamance weight.</summary>
        internal readonly int Adamance;
        /// <summary>Rend and Dine weight.</summary>
        internal readonly int RendDine;
        /// <summary>Titan, Artifice and Liquidation weight.</summary>
        internal readonly int TitanArtificeLiquidation;
        /// <summary>Weight for other paid moons.</summary>
        internal readonly int Paid;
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
            int experimentation,
            int assuranceVow,
            int offenseMarchEmbrion,
            int adamance,
            int rendDine,
            int titanArtificeLiquidation,
            int paid,
            float facility,
            float mansion,
            float mineshaft,
            float other,
            bool mansionFirst,
            bool broadInteriorTags)
        {
            DefaultWeight = defaultWeight;
            Experimentation = experimentation;
            AssuranceVow = assuranceVow;
            OffenseMarchEmbrion = offenseMarchEmbrion;
            Adamance = adamance;
            RendDine = rendDine;
            TitanArtificeLiquidation = titanArtificeLiquidation;
            Paid = paid;
            Facility = facility;
            Mansion = mansion;
            Mineshaft = mineshaft;
            Other = other;
            MansionFirst = mansionFirst;
            BroadInteriorTags = broadInteriorTags;
        }

        /// <summary>Returns the authored base weight for a moon tier.</summary>
        internal int GetMoonWeight(MoonTier tier)
        {
            switch (tier)
            {
                case MoonTier.Disabled: return 0;
                case MoonTier.Experimentation: return Experimentation;
                case MoonTier.AssuranceVow: return AssuranceVow;
                case MoonTier.OffenseMarchEmbrion: return OffenseMarchEmbrion;
                case MoonTier.Adamance: return Adamance;
                case MoonTier.RendDine: return RendDine;
                case MoonTier.TitanArtificeLiquidation: return TitanArtificeLiquidation;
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
