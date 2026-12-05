using BepInEx.Configuration;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    internal sealed class Type05Config
    {
        private const string SectionGeneral = "General";
        private const string SectionSpawning = "Spawning";
        private const string SectionMovement = "Movement";
        private const string SectionSenses = "Senses";
        private const string SectionDamage = "Damage";
        private const string SectionHunt = "Hunt";
        private const string SectionPersonality = "Personality";
        private const string SectionCatch = "Catch";
        private const string SectionDirector = "Director";
        private const string SectionDoors = "Doors";
        private const string SectionHandover = "Handover";

        public ConfigEntry<bool> Enabled { get; }
        public ConfigEntry<bool> DebugLogging { get; }
        public ConfigEntry<float> SpawnWeightMultiplier { get; }
        public ConfigEntry<string> MoonWeightOverrides { get; }
        public ConfigEntry<float> PowerLevel { get; }
        public ConfigEntry<int> DormantBodiesLowRisk { get; }
        public ConfigEntry<int> DormantBodiesMediumRisk { get; }
        public ConfigEntry<int> DormantBodiesHighRisk { get; }
        public ConfigEntry<float> WakeDelayMinMinutes { get; }
        public ConfigEntry<float> WakeDelayMaxMinutes { get; }
        public ConfigEntry<float> WalkSpeed { get; }
        public ConfigEntry<bool> HeadLook { get; }
        public ConfigEntry<bool> MovementVariants { get; }
        public ConfigEntry<float> SightRange { get; }
        public ConfigEntry<bool> SightLight { get; }
        public ConfigEntry<float> LampRange { get; }
        public ConfigEntry<float> LampBeamWidth { get; }
        public ConfigEntry<float> HuntScanBrightness { get; }
        public ConfigEntry<float> HearingRange { get; }
        public ConfigEntry<float> GunfireHearingRange { get; }
        public ConfigEntry<float> VoiceHearingRange { get; }
        public ConfigEntry<bool> ExtraNoises { get; }
        public ConfigEntry<bool> SoundClues { get; }
        public ConfigEntry<float> ReactorHealth { get; }
        public ConfigEntry<float> PlateHealth { get; }
        public ConfigEntry<float> Armour { get; }
        public ConfigEntry<bool> PlateDebris { get; }
        public ConfigEntry<bool> HurtAnimations { get; }
        public ConfigEntry<bool> ElectricalFault { get; }
        public ConfigEntry<float> RecoverySeconds { get; }
        public ConfigEntry<bool> Destructible { get; }
        public ConfigEntry<float> CorpseLifetimeSeconds { get; }
        public ConfigEntry<float> HuntSpeed { get; }
        public ConfigEntry<float> ChaseBurstFactor { get; }
        public ConfigEntry<float> PostGrabBurstSeconds { get; }
        public ConfigEntry<float> FirstSpotBurstSeconds { get; }
        public ConfigEntry<float> FirstSpotBurstCooldownSeconds { get; }
        public ConfigEntry<float> ChaseMomentumSeconds { get; }
        public ConfigEntry<float> SearchSeconds { get; }
        public ConfigEntry<bool> Scan { get; }
        public ConfigEntry<bool> PursuitLook { get; }
        public ConfigEntry<bool> Personality { get; }
        public ConfigEntry<bool> PersonalityListening { get; }
        public ConfigEntry<float> PersonalityListenSeconds { get; }
        public ConfigEntry<int> ThrowDamage { get; }
        public ConfigEntry<int> SlapDamage { get; }
        public ConfigEntry<float> ThrowSlowSeconds { get; }
        public ConfigEntry<float> SlapSlowSeconds { get; }
        public ConfigEntry<float> ThrowDistance { get; }
        public ConfigEntry<float> ThrowSpeed { get; }
        public ConfigEntry<float> ThrowLift { get; }
        public ConfigEntry<float> ThrowTurnSpeed { get; }
        public ConfigEntry<bool> ContextualAttacks { get; }
        public ConfigEntry<float> SearchScanBrightness { get; }
        public ConfigEntry<bool> SearchLidar { get; }
        public ConfigEntry<bool> SearchTactics { get; }
        public ConfigEntry<bool> SearchMemory { get; }
        public ConfigEntry<bool> InvestigationMemory { get; }
        public ConfigEntry<bool> PredictiveSearch { get; }
        public ConfigEntry<bool> HidingMemory { get; }
        public ConfigEntry<bool> PersonalityLearning { get; }
        public ConfigEntry<bool> PersonalityRecognition { get; }
        public ConfigEntry<bool> PersonalityDamage { get; }
        public ConfigEntry<bool> FatalAttacks { get; }
        public ConfigEntry<bool> KillOnFirstGrab { get; }
        public ConfigEntry<int> ExecutionHealthPercent { get; }
        public ConfigEntry<bool> ExecutionAfterThrow { get; }
        public ConfigEntry<bool> LowGrab { get; }
        public ConfigEntry<float> LowGrabWatchSeconds { get; }
        public ConfigEntry<bool> DirectorEnabled { get; }
        public ConfigEntry<int> DirectorStrength { get; }
        public ConfigEntry<float> DirectorIntervalSeconds { get; }
        public ConfigEntry<float> DirectorRadius { get; }
        public ConfigEntry<float> DirectorReliefSeconds { get; }
        public ConfigEntry<bool> AdaptivePressure { get; }
        public ConfigEntry<bool> ColdTrails { get; }
        public ConfigEntry<bool> DoorInteraction { get; }
        public ConfigEntry<bool> DoorSealing { get; }
        public ConfigEntry<float> DoorWorkSeconds { get; }
        public ConfigEntry<int> WeldIntegrity { get; }
        public ConfigEntry<float> DoorStrikeVolume { get; }
        public ConfigEntry<float> TakeoverDistance { get; }
        public ConfigEntry<float> TransferDelay { get; }
        public ConfigEntry<float> ProximityWake { get; }
        public ConfigEntry<bool> Ambush { get; }

        public Type05WakeWindow WakeWindow => Type05WakeWindow.FromMinutes(WakeDelayMinMinutes.Value, WakeDelayMaxMinutes.Value);

        public Type05SensesSettings Senses => new Type05SensesSettings(SightRange.Value, SightLight.Value, LampRange.Value, LampBeamWidth.Value,
            HearingRange.Value, GunfireHearingRange.Value, VoiceHearingRange.Value, ExtraNoises.Value, SoundClues.Value);

        public Type05Config(ConfigFile config)
        {
            using (ConfigPersistence.BeginBinding(config, Plugin.Log, "Type-05"))
            {
                Enabled = config.Bind(SectionGeneral, "Enabled", true,
                    "Enable the Type-05 encounter. Host-only: the host's value decides whether it spawns; every install still registers the creature so clients stay in sync.");
                DebugLogging = config.Bind(SectionGeneral, "DebugLogging", false,
                    "Emit verbose diagnostic logs (per-footstep audio cues, leg summaries, state transitions and ambient light samples). Off by default to avoid log bloat and GC allocations.");
                SpawnWeightMultiplier = config.Bind(SectionSpawning, "SpawnWeightMultiplier", 1f,
                    new ConfigDescription(
                        "Multiplier applied to the Type-05's contextual moon/interior spawn policy. 0 disables natural spawns.",
                        new AcceptableValueRange<float>(0f, 5f)));
                MoonWeightOverrides = config.Bind(
                    SectionSpawning,
                    "MoonWeightOverrides",
                    string.Empty,
                    "Optional comma-separated base moon weights, e.g. Experimentation:8,Offense:15 or namespace:moon=12. Use 0 to disable a moon; unlisted moons keep authored defaults.");
                PowerLevel = config.Bind(SectionSpawning, "PowerLevel", 3f,
                    new ConfigDescription(
                        "Indoor enemy power budget cost for each Type-05.",
                        new AcceptableValueRange<float>(0.5f, 20f)));
                DormantBodiesLowRisk = config.Bind(SectionSpawning, "DormantBodiesLowRisk", Type05DormantTuning.DefaultBodiesLowRisk,
                    new ConfigDescription(
                        "Number of dormant Type-05 bodies standing on moons of risk level D or C, counting the one that wakes.",
                        new AcceptableValueRange<int>(Type05DormantTuning.MinBodies, Type05DormantTuning.MaxBodies)));
                DormantBodiesMediumRisk = config.Bind(SectionSpawning, "DormantBodiesMediumRisk", Type05DormantTuning.DefaultBodiesMediumRisk,
                    new ConfigDescription(
                        "Number of dormant Type-05 bodies standing on moons of risk level B or A, and on any moon whose label is none of D, C, B, A or S, counting the one that wakes.",
                        new AcceptableValueRange<int>(Type05DormantTuning.MinBodies, Type05DormantTuning.MaxBodies)));
                DormantBodiesHighRisk = config.Bind(SectionSpawning, "DormantBodiesHighRisk", Type05DormantTuning.DefaultBodiesHighRisk,
                    new ConfigDescription(
                        "Number of dormant Type-05 bodies standing on moons of risk level S and above (S, S+, S++), counting the one that wakes.",
                        new AcceptableValueRange<int>(Type05DormantTuning.MinBodies, Type05DormantTuning.MaxBodies)));
                WakeDelayMinMinutes = config.Bind(SectionSpawning, "WakeDelayMinMinutes", Type05DormantTuning.DefaultWakeDelayMinMinutes,
                    new ConfigDescription(
                        "A dormant body never comes online sooner than a time picked at random between WakeDelayMinMinutes and WakeDelayMaxMinutes, counted from the moment the ship has landed; a spawn roll before that waits until then. A minimum above the maximum is read as the two swapped.",
                        new AcceptableValueRange<float>(Type05DormantTuning.WakeDelayFloorMinutes, Type05DormantTuning.WakeDelayCeilingMinutes)));
                WakeDelayMaxMinutes = config.Bind(SectionSpawning, "WakeDelayMaxMinutes", Type05DormantTuning.DefaultWakeDelayMaxMinutes,
                    new ConfigDescription(
                        "The latest end of the random wake delay, in minutes after the ship has landed. See WakeDelayMinMinutes.",
                        new AcceptableValueRange<float>(Type05DormantTuning.WakeDelayFloorMinutes, Type05DormantTuning.WakeDelayCeilingMinutes)));
                WalkSpeed = config.Bind(SectionMovement, "WalkSpeed", 2.5f,
                    new ConfigDescription(
                        "Walking speed in metres per second while it works.",
                        new AcceptableValueRange<float>(1f, 6f)));
                HeadLook = config.Bind(SectionMovement, "HeadLook", true,
                    "The head looks along the path while it walks, leads its turns with a glance and, with PursuitLook, follows the player it chases. Off: it does none of these. The look at a clue it investigates, at a player it scans or round a search happens either way.");
                MovementVariants = config.Bind(SectionMovement, "MovementVariants", Type05DamageTuning.DefaultMovementVariants,
                    "Varies its movement: hit on the chest plate while walking, it cycles through its three stumble animations; a chase from a standstill starts with a lunge, and each chase alternates between its two chase gaits. Off: it picks one of two stumbles at random, never lunges and keeps one chase gait.");
                SightRange = config.Bind(SectionSenses, "SightRange", Type05SensesTuning.DefaultSightRange,
                    new ConfigDescription(
                        "How far it can see a fully lit player, in metres. In the dark it sees at most 8.89 m.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinSightRange, Type05SensesTuning.MaxSightRange)));
                SightLight = config.Bind(SectionSenses, "SightLight", Type05SensesTuning.DefaultSightLight,
                    "Light matters to its eyes: a player in the dark is seen only from close, a lit player from afar. Off: every player counts as fully lit.");
                LampRange = config.Bind(SectionSenses, "LampRange", Type05SensesTuning.DefaultLampRange,
                    new ConfigDescription(
                        "How far its own lamp lights a player in front of it, in metres. A player in the beam is seen as if lit.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinLampRange, Type05SensesTuning.MaxLampRange)));
                LampBeamWidth = config.Bind(SectionSenses, "LampBeamWidth", Type05SensesTuning.DefaultLampBeamWidth,
                    new ConfigDescription(
                        "How wide its lamp's beam is, in degrees.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinLampBeamWidth, Type05SensesTuning.MaxLampBeamWidth)));
                HuntScanBrightness = config.Bind(SectionSenses, "HuntScanBrightness", Type05SensesTuning.DefaultHuntScanBrightness,
                    new ConfigDescription(
                        "How bright the scan picture is that it projects while it checks a player, in the original addon's brightness units.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinHuntScanBrightness, Type05SensesTuning.MaxHuntScanBrightness)));
                HearingRange = config.Bind(SectionSenses, "HearingRange", Type05SensesTuning.DefaultHearingRange,
                    new ConfigDescription(
                        "How far it hears a loud noise, in metres. A sprinting player is heard at 1.2 times this, a walking player at 0.55 times and a crouching player at 0.15 times.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinHearingRange, Type05SensesTuning.MaxHearingRange)));
                GunfireHearingRange = config.Bind(SectionSenses, "GunfireHearingRange", Type05SensesTuning.DefaultGunfireHearingRange,
                    new ConfigDescription(
                        "How far it hears gunshots, explosions and shots that hit it, in metres.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinGunfireHearingRange, Type05SensesTuning.MaxGunfireHearingRange)));
                VoiceHearingRange = config.Bind(SectionSenses, "VoiceHearingRange", Type05SensesTuning.DefaultVoiceHearingRange,
                    new ConfigDescription(
                        "How far it hears a talking player, in metres. 0 turns voice off.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinVoiceHearingRange, Type05SensesTuning.MaxVoiceHearingRange)));
                ExtraNoises = config.Bind(SectionSenses, "ExtraNoises", Type05SensesTuning.DefaultExtraNoises,
                    "It hears doors being used and flashlights being clicked, as well as footsteps, voices and gunfire.");
                SoundClues = config.Bind(SectionSenses, "SoundClues", Type05SensesTuning.DefaultSoundClues,
                    "A noise leads it to a place off by a distance error that grows with how far the noise is. Off: it goes straight to where the noise was made.");
                ReactorHealth = config.Bind(SectionDamage, "ReactorHealth", Type05DamageTuning.DefaultReactorHealth,
                    new ConfigDescription(
                        "How much damage its reactor takes before it shuts down. A shovel hit does 1.",
                        new AcceptableValueRange<float>(Type05DamageTuning.MinReactorHealth, Type05DamageTuning.MaxReactorHealth)));
                PlateHealth = config.Bind(SectionDamage, "PlateHealth", Type05DamageTuning.DefaultPlateHealth,
                    new ConfigDescription(
                        "How much damage its chest plate takes before it falls off. Chest hits wear the plate down first and only the rest reaches the reactor; with the plate gone they reach it in full. 0: it has no plate.",
                        new AcceptableValueRange<float>(Type05DamageTuning.MinPlateHealth, Type05DamageTuning.MaxPlateHealth)));
                Armour = config.Bind(SectionDamage, "Armour", Type05DamageTuning.DefaultArmour,
                    new ConfigDescription(
                        "The share of a hit's damage that reaches the reactor when the hit lands anywhere but the chest.",
                        new AcceptableValueRange<float>(Type05DamageTuning.MinArmour, Type05DamageTuning.MaxArmour)));
                PlateDebris = config.Bind(SectionDamage, "PlateDebris", Type05DamageTuning.DefaultPlateDebris,
                    "The chest plate drops to the floor as a loose part when it breaks. Off: it just vanishes.");
                HurtAnimations = config.Bind(SectionDamage, "HurtAnimations", Type05DamageTuning.DefaultHurtAnimations,
                    "It flinches when hit. Off: hits never make it flinch.");
                ElectricalFault = config.Bind(SectionDamage, "ElectricalFault", Type05DamageTuning.DefaultElectricalFault,
                    "Sparks fly from its core while it shuts down or dies. Off: no sparks.");
                RecoverySeconds = config.Bind(SectionDamage, "RecoverySeconds", Type05DamageTuning.DefaultRecoverySeconds,
                    new ConfigDescription(
                        "Seconds from the moment its reactor runs out until it reboots, its 7-second shutdown included. Below 7 the shutdown is cut short.",
                        new AcceptableValueRange<float>(Type05DamageTuning.MinRecoverySeconds, Type05DamageTuning.MaxRecoverySeconds)));
                Destructible = config.Bind(SectionDamage, "Destructible", Type05DamageTuning.DefaultDestructible,
                    "The first time its reactor runs out it falls and dies for good, and the body stays. Off: it shuts down and reboots instead.");
                CorpseLifetimeSeconds = config.Bind(SectionDamage, "CorpseLifetimeSeconds", Type05DamageTuning.DefaultCorpseLifetimeSeconds,
                    new ConfigDescription(
                        "With Destructible on, seconds the body lies after it dies before it is removed. 0 keeps it.",
                        new AcceptableValueRange<float>(Type05DamageTuning.MinCorpseLifetimeSeconds, Type05DamageTuning.MaxCorpseLifetimeSeconds)));
                HuntSpeed = config.Bind(SectionHunt, "HuntSpeed", Type05HuntTuning.DefaultHuntSpeed,
                    new ConfigDescription(
                        "How fast it chases, in metres per second: it runs 1.1 times this after a player, and 1.5 times faster again while that player looks away from it. Host-only.",
                        new AcceptableValueRange<float>(Type05HuntTuning.MinHuntSpeed, Type05HuntTuning.MaxHuntSpeed)));
                ChaseBurstFactor = config.Bind(SectionHunt, "ChaseBurstFactor", Type05HuntTuning.DefaultChaseBurstFactor,
                    new ConfigDescription(
                        "Temporary speed surge factor applied on top of base chase speed (HuntSpeed * 1.1), overriding the 1.5x look-away factor while active (default 1.85 gives ~5.1 m/s). 1 disables bursts. Host-only.",
                        new AcceptableValueRange<float>(Type05HuntTuning.MinChaseBurstFactor, Type05HuntTuning.MaxChaseBurstFactor)));
                PostGrabBurstSeconds = config.Bind(SectionHunt, "PostGrabBurstSeconds", Type05HuntTuning.DefaultPostGrabBurstSeconds,
                    new ConfigDescription(
                        "Seconds the robot surges faster after resuming pursuit from a non-fatal throw or slap. 0 disables. Host-only.",
                        new AcceptableValueRange<float>(0f, Type05HuntTuning.MaxPostGrabBurstSeconds)));
                FirstSpotBurstSeconds = config.Bind(SectionHunt, "FirstSpotBurstSeconds", Type05HuntTuning.DefaultFirstSpotBurstSeconds,
                    new ConfigDescription(
                        "Seconds the robot surges faster when it first spots a player and begins a hunt (gated by FirstSpotBurstCooldownSeconds). 0 disables. Host-only.",
                        new AcceptableValueRange<float>(0f, Type05HuntTuning.MaxFirstSpotBurstSeconds)));
                FirstSpotBurstCooldownSeconds = config.Bind(SectionHunt, "FirstSpotBurstCooldownSeconds", Type05HuntTuning.DefaultFirstSpotBurstCooldownSeconds,
                    new ConfigDescription(
                        "Minimum seconds between first-spot speed bursts so toggling line of sight cannot keep the surge permanently active. Host-only.",
                        new AcceptableValueRange<float>(0f, Type05HuntTuning.MaxFirstSpotBurstCooldownSeconds)));
                ChaseMomentumSeconds = config.Bind(SectionHunt, "ChaseMomentumSeconds", Type05HuntTuning.DefaultChaseMomentumSeconds,
                    new ConfigDescription(
                        "For this many seconds after it loses sight of a player it still follows where they really go; after that only the trail they leave. Host-only.",
                        new AcceptableValueRange<float>(Type05HuntTuning.MinChaseMomentumSeconds, Type05HuntTuning.MaxChaseMomentumSeconds)));
                SearchSeconds = config.Bind(SectionHunt, "SearchSeconds", Type05HuntTuning.DefaultSearchSeconds,
                    new ConfigDescription(
                        "How long it searches after it loses a player or fails to recognise one, in seconds; every new clue starts the time again. Host-only.",
                        new AcceptableValueRange<float>(Type05HuntTuning.MinSearchSeconds, Type05HuntTuning.MaxSearchSeconds)));
                Scan = config.Bind(SectionSenses, "Scan", Type05HuntTuning.DefaultScan,
                    "It stops to scan a player it is unsure of before it hunts them, and while it searches it projects its scan picture as it inspects a place and may scan the places it checks. Off: it hunts them at once and searches without any scan picture; the inspect animation where it lost the player still plays. Host-only.");
                PursuitLook = config.Bind(SectionMovement, "PursuitLook", Type05HuntTuning.DefaultPursuitLook,
                    "While it chases, its head follows the player, or the trail ahead when it cannot see them; needs HeadLook on. Host-only.");
                Personality = config.Bind(SectionPersonality, "Personality", Type05HuntTuning.DefaultPersonality,
                    "It shows personal habits, such as stopping to listen after it loses a player. Off: none of them. Host-only.");
                PersonalityListening = config.Bind(SectionPersonality, "PersonalityListening", Type05HuntTuning.DefaultPersonalityListening,
                    "After it loses a player it stands still and listens for a moment before it searches. Host-only.");
                PersonalityListenSeconds = config.Bind(SectionPersonality, "PersonalityListenSeconds", Type05HuntTuning.DefaultPersonalityListenSeconds,
                    new ConfigDescription(
                        "How long it stands and listens after it loses a player, in seconds. Host-only.",
                        new AcceptableValueRange<float>(Type05HuntTuning.MinPersonalityListenSeconds, Type05HuntTuning.MaxPersonalityListenSeconds)));
                ThrowDamage = config.Bind(SectionCatch, "ThrowDamage", Type05CatchTuning.DefaultThrowDamage,
                    new ConfigDescription(
                        "How much health a thrown player loses when the throw hurts them, at the moment the robot's throw animation lands the hit. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<int>(Type05CatchTuning.MinThrowDamage, Type05CatchTuning.MaxThrowDamage)));
                SlapDamage = config.Bind(SectionCatch, "SlapDamage", Type05CatchTuning.DefaultSlapDamage,
                    new ConfigDescription(
                        "How much health a slapped player loses. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<int>(Type05CatchTuning.MinSlapDamage, Type05CatchTuning.MaxSlapDamage)));
                ThrowSlowSeconds = config.Bind(SectionCatch, "ThrowSlowSeconds", Type05CatchTuning.DefaultThrowSlowSeconds,
                    new ConfigDescription(
                        "Seconds a player is movement-hindered after landing from an initial grab-and-throw. 0 disables. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinThrowSlowSeconds, Type05CatchTuning.MaxThrowSlowSeconds)));
                SlapSlowSeconds = config.Bind(SectionCatch, "SlapSlowSeconds", Type05CatchTuning.DefaultSlapSlowSeconds,
                    new ConfigDescription(
                        "Seconds a player is movement-hindered after being slapped. 0 disables. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinSlapSlowSeconds, Type05CatchTuning.MaxSlapSlowSeconds)));
                ThrowDistance = config.Bind(SectionCatch, "ThrowDistance", Type05CatchTuning.DefaultThrowDistance,
                    new ConfigDescription(
                        "How far it throws a player, in metres; a wall or a drop shortens the throw. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinThrowDistance, Type05CatchTuning.MaxThrowDistance)));
                ThrowSpeed = config.Bind(SectionCatch, "ThrowSpeed", Type05CatchTuning.DefaultThrowSpeed,
                    new ConfigDescription(
                        "The fastest sideways speed of a throw, in metres per second. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinThrowSpeed, Type05CatchTuning.MaxThrowSpeed)));
                ThrowLift = config.Bind(SectionCatch, "ThrowLift", Type05CatchTuning.DefaultThrowLift,
                    new ConfigDescription(
                        "How fast a thrown player is sent upwards, in metres per second; a low ceiling lowers it. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinThrowLift, Type05CatchTuning.MaxThrowLift)));
                ThrowTurnSpeed = config.Bind(SectionCatch, "ThrowTurnSpeed", Type05CatchTuning.DefaultThrowTurnSpeed,
                    new ConfigDescription(
                        "How fast it turns, in degrees per second, to face the way it will throw while it holds a player. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinThrowTurnSpeed, Type05CatchTuning.MaxThrowTurnSpeed)));
                ContextualAttacks = config.Bind(SectionCatch, "ContextualAttacks", Type05CatchTuning.DefaultContextualAttacks,
                    "It fits its attack to the space: where a standing player would not fit in its hands it picks the player up low instead. Off: it always uses the standing throw. The host's value governs and is frozen when a catch starts.");
                SearchScanBrightness = config.Bind(SectionSenses, "SearchScanBrightness", Type05SensesTuning.DefaultSearchScanBrightness,
                    new ConfigDescription(
                        "How bright the scan picture is that it projects while it inspects a place during a search, in the original addon's brightness units. Host-only.",
                        new AcceptableValueRange<float>(Type05SensesTuning.MinSearchScanBrightness, Type05SensesTuning.MaxSearchScanBrightness)));
                SearchLidar = config.Bind(SectionSenses, "SearchLidar", true,
                    "During a search it sometimes stops at a place it checks, plays an inspect animation and projects its scan picture over it; needs Scan on. Off: it only stands and looks at those places. Host-only.");
                SearchTactics = config.Bind(SectionHunt, "SearchTactics", true,
                    "After it inspects the place where it lost a player, it works through the likeliest places they went: the rooms next door, hiding places, cover and the way they were heading. Off: it waits there a few seconds and goes back to work. Host-only.");
                SearchMemory = config.Bind(SectionHunt, "SearchMemory", true,
                    "When it has no likely place left to check it walks on to the nearby spots it has not been to for the longest, in the direction the player went. Off: it picks a nearby spot at random. Host-only.");
                InvestigationMemory = config.Bind(SectionHunt, "InvestigationMemory", true,
                    "It remembers where it saw or heard players and which places it already checked or could not reach, and searches the fresh leads first. Off: it ranks places without that memory. Host-only.");
                PredictiveSearch = config.Bind(SectionHunt, "PredictiveSearch", true,
                    "It searches ahead of where a player was running, tries to cut them off on a shorter route, and sometimes stands at a junction watching the place it lost them. Off: none of these. Host-only.");
                HidingMemory = config.Bind(SectionHunt, "HidingMemory", true,
                    "It remembers where players crouched or stood still and the kinds of hiding places they like, and checks those and the cover near where it lost them. Off: it forgets them. Host-only.");
                PersonalityLearning = config.Bind(SectionPersonality, "PersonalityLearning", true,
                    "It learns which piece of cover each player tends to escape round and checks its sides first the next time it loses them; needs Personality and SearchTactics on. Host-only.");
                PersonalityRecognition = config.Bind(SectionPersonality, "PersonalityRecognition", true,
                    "For five minutes it remembers a player who hurt it: it prefers them over other players it sees, and for a few seconds after it spots them it chases a little faster and may call out; needs Personality and SearchTactics on. Host-only.");
                PersonalityDamage = config.Bind(SectionPersonality, "PersonalityDamage", true,
                    "Once its reactor is below about half, the more damaged it is the angrier it gets: it listens for less time, notices players sooner and chases a little faster; needs Personality and SearchTactics on. Host-only.");
                FatalAttacks = config.Bind(SectionCatch, "FatalAttacks", Type05CatchTuning.DefaultFatalAttacks,
                    "It can kill: a player it catches who is not under cover may be lifted by the neck and punched, as ExecutionHealthPercent, ExecutionAfterThrow and KillOnFirstGrab decide. Off: it only throws and slaps. The host's value governs and is frozen when a catch starts.");
                KillOnFirstGrab = config.Bind(SectionCatch, "KillOnFirstGrab", Type05CatchTuning.DefaultKillOnFirstGrab,
                    "With FatalAttacks on, every catch of a player who is not under cover kills, the first one too. The host's value governs and is frozen when a catch starts.");
                ExecutionHealthPercent = config.Bind(SectionCatch, "ExecutionHealthPercent", Type05CatchTuning.DefaultExecutionHealthPercent,
                    new ConfigDescription(
                        "With FatalAttacks on, a caught player with this much health or less, out of a full 100, is killed. 0: health never decides it. The host's value governs and is frozen when a catch starts.",
                        new AcceptableValueRange<int>(Type05CatchTuning.MinExecutionHealthPercent, Type05CatchTuning.MaxExecutionHealthPercent)));
                ExecutionAfterThrow = config.Bind(SectionCatch, "ExecutionAfterThrow", Type05CatchTuning.DefaultExecutionAfterThrow,
                    "With FatalAttacks on, a player who already lived through one of its throws or slaps is killed the next time it catches them. The host's value governs and is frozen when a catch starts.");
                LowGrab = config.Bind(SectionCatch, "LowGrab", Type05CatchTuning.DefaultLowGrab,
                    "It goes after a player hiding under cover nearby: it comes close and pulls them out low, or, when it cannot get close, waits and watches for them. Off: it hunts them like any other player. Host-only.");
                LowGrabWatchSeconds = config.Bind(SectionCatch, "LowGrabWatchSeconds", Type05CatchTuning.DefaultLowGrabWatchSeconds,
                    new ConfigDescription(
                        "How long it waits watching a player under cover it cannot get close to before it gives up and searches, in seconds; needs LowGrab on. Host-only.",
                        new AcceptableValueRange<float>(Type05CatchTuning.MinLowGrabWatchSeconds, Type05CatchTuning.MaxLowGrabWatchSeconds)));
                DirectorEnabled = config.Bind(SectionDirector, "DirectorEnabled", Type05DirectorTuning.DefaultEnabled,
                    "A director paces it: while it works it is sent to search near players it has not met for a while, it backs off from a player it has pressed hard for a time, and it goes back to places where it lost someone. Off: none of this. Host-only.");
                DirectorStrength = config.Bind(SectionDirector, "DirectorStrength", Type05DirectorTuning.DefaultStrength,
                    new ConfigDescription(
                        "How hard the director pushes, from 1 (gentle: it searches wider, less often, and rests longer) to 4 (relentless: closer, more often, shorter rests). Host-only.",
                        new AcceptableValueRange<int>(Type05DirectorTuning.MinStrength, Type05DirectorTuning.MaxStrength)));
                DirectorIntervalSeconds = config.Bind(SectionDirector, "DirectorIntervalSeconds", Type05DirectorTuning.DefaultIntervalSeconds,
                    new ConfigDescription(
                        "Seconds between the director's searches near a player, before DirectorStrength and the player's situation change it. Host-only.",
                        new AcceptableValueRange<float>(Type05DirectorTuning.MinIntervalSeconds, Type05DirectorTuning.MaxIntervalSeconds)));
                DirectorRadius = config.Bind(SectionDirector, "DirectorRadius", Type05DirectorTuning.DefaultRadius,
                    new ConfigDescription(
                        "How far from a player, in metres, the director sends it to search, before DirectorStrength and the player's situation change it. Host-only.",
                        new AcceptableValueRange<float>(Type05DirectorTuning.MinRadius, Type05DirectorTuning.MaxRadius)));
                DirectorReliefSeconds = config.Bind(SectionDirector, "DirectorReliefSeconds", Type05DirectorTuning.DefaultReliefSeconds,
                    new ConfigDescription(
                        "The longest break, in seconds, the director gives after a long chase or catch before it sends the robot searching again; needs AdaptivePressure on. 0: no break. Host-only.",
                        new AcceptableValueRange<float>(Type05DirectorTuning.MinReliefSeconds, Type05DirectorTuning.MaxReliefSeconds)));
                AdaptivePressure = config.Bind(SectionDirector, "AdaptivePressure", Type05DirectorTuning.DefaultAdaptivePressure,
                    "The director adapts: it searches closer to players who keep escaping, picks players it has chased less, and gives a short break after a long chase; needs SearchTactics on. Off: none of these. Host-only.");
                ColdTrails = config.Bind(SectionDirector, "ColdTrails", Type05DirectorTuning.DefaultColdTrails,
                    "When a search runs out without finding anyone, the director has it come back to that place a minute or two later. Off: it never returns. Host-only.");
                DoorInteraction = config.Bind(SectionDoors, "DoorInteraction", true,
                    "It works on doors: it welds players into one-exit rooms and cuts locked or welded doors on its route. Off: it neither seals nor cuts. Host-only.");
                DoorSealing = config.Bind(SectionDoors, "DoorSealing", true,
                    "It welds a player it saw run into a one-exit room shut in. Off: it starts no new seal and stops one it is making; a weld already finished stays, and it still cuts doors; needs DoorInteraction and SearchTactics on. Host-only.");
                DoorWorkSeconds = config.Bind(SectionDoors, "DoorWorkSeconds", Type05DoorTuning.WorkSecondsDefault,
                    new ConfigDescription(
                        "How long it takes to weld a door shut or to cut one open, in seconds. Host-only.",
                        new AcceptableValueRange<float>(Type05DoorTuning.WorkSecondsMin, Type05DoorTuning.WorkSecondsMax)));
                WeldIntegrity = config.Bind(SectionDoors, "WeldIntegrity", Type05DoorTuning.WeldIntegrityDefault,
                    new ConfigDescription(
                        "How strong a weld is. Each press of Interact on it takes 25 off, and it breaks at 0. Host-only.",
                        new AcceptableValueRange<int>(Type05DoorTuning.WeldIntegrityMin, Type05DoorTuning.WeldIntegrityMax)));
                DoorStrikeVolume = config.Bind(SectionDoors, "DoorStrikeVolume", Type05DoorTuning.StrikeVolumeDefault,
                    new ConfigDescription(
                        "How loud the sound of a press on a weld is, from 0 (silent) to 1. Host-only.",
                        new AcceptableValueRange<float>(Type05DoorTuning.StrikeVolumeMin, Type05DoorTuning.StrikeVolumeMax)));
                TakeoverDistance = config.Bind(SectionHandover, "TakeoverDistance", Type05HandoverTuning.TakeoverDefault,
                    new ConfigDescription(
                        "How far, in metres, from a hunted player another body may take over; the radius grows from a quarter of this value up to it with the chase distance. Host-only.",
                        new AcceptableValueRange<float>(Type05HandoverTuning.TakeoverMin, Type05HandoverTuning.TakeoverMax)));
                TransferDelay = config.Bind(SectionHandover, "TransferDelay", Type05HandoverTuning.TransferDelayDefault,
                    new ConfigDescription(
                        "The shortest chase or search, in seconds, before another body may take over; never under 3 seconds. Host-only.",
                        new AcceptableValueRange<float>(Type05HandoverTuning.TransferDelayMin, Type05HandoverTuning.TransferDelayMax)));
                ProximityWake = config.Bind(SectionHandover, "ProximityWake", Type05HandoverTuning.ProximityWakeDefault,
                    new ConfigDescription(
                        "How close, in metres, a player must come to a sleeping body for it to wake after the first wake; a hunted player's noise reaches 1.4 times this far. Host-only.",
                        new AcceptableValueRange<float>(Type05HandoverTuning.ProximityWakeMin, Type05HandoverTuning.ProximityWakeMax)));
                Ambush = config.Bind(SectionHandover, "Ambush", Type05HandoverTuning.AmbushDefault,
                    "A sleeping body ahead of a fleeing player may take over and wait for them. Off: it never does; needs SearchTactics and PredictiveSearch on. Host-only.");
            }
        }
    }
}
