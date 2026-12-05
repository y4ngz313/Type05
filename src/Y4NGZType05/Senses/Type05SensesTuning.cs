namespace Y4NGZType05
{
    /// <summary>
    /// The senses' authored numbers and the defaults and bounds of their config keys. Constants that are distances or
    /// speeds are the addon's values in its units (u, 1 u = 0.0254 m), converted through Type05BodyTuning.Metres where
    /// they are used; config defaults and bounds are metres. Angles are degrees, times seconds.
    /// </summary>
    internal static class Type05SensesTuning
    {
        /// <summary>SightRange, the farthest a fully lit player is seen: 1000 u.</summary>
        public const float DefaultSightRange = 25.4f;
        public const float MinSightRange = 2.54f;
        public const float MaxSightRange = 152.4f;

        public const bool DefaultSightLight = true;

        /// <summary>LampRange, how far its own lamp lights a player: 1000 u.</summary>
        public const float DefaultLampRange = 25.4f;
        public const float MinLampRange = 2.54f;
        public const float MaxLampRange = 76.2f;

        /// <summary>LampBeamWidth, the lamp's full beam angle.</summary>
        public const float DefaultLampBeamWidth = 70f;
        public const float MinLampBeamWidth = 25f;
        public const float MaxLampBeamWidth = 100f;

        /// <summary>HuntScanBrightness, the scan picture's brightness while it verifies, in the addon's brightness units (hunt_scan_brightness).</summary>
        public const float DefaultHuntScanBrightness = 2.5f;
        public const float MinHuntScanBrightness = 0.1f;
        public const float MaxHuntScanBrightness = 16f;

        /// <summary>SearchScanBrightness, the scan picture's brightness while it inspects in a search, in the addon's brightness units (scan_brightness).</summary>
        public const float DefaultSearchScanBrightness = 4f;
        public const float MinSearchScanBrightness = 0.1f;
        public const float MaxSearchScanBrightness = 16f;

        /// <summary>HearingRange, the range of a noise of loudness 1: 800 u.</summary>
        public const float DefaultHearingRange = 20.32f;
        public const float MinHearingRange = 2.54f;
        public const float MaxHearingRange = 152.4f;

        /// <summary>GunfireHearingRange: 4500 u.</summary>
        public const float DefaultGunfireHearingRange = 114.3f;
        public const float MinGunfireHearingRange = 2.54f;
        public const float MaxGunfireHearingRange = 304.8f;

        /// <summary>VoiceHearingRange: 1500 u; 0 turns voice off.</summary>
        public const float DefaultVoiceHearingRange = 38.1f;
        public const float MinVoiceHearingRange = 0f;
        public const float MaxVoiceHearingRange = 101.6f;

        public const bool DefaultExtraNoises = true;
        public const bool DefaultSoundClues = true;

        /// <summary>In the dark the sight range is at most this.</summary>
        public const float DarkRangeUnits = 350f;

        /// <summary>The lamp lights a player at least this much, more the nearer the player is.</summary>
        public const float LampLightFloor = 0.2f;

        /// <summary>A gaze angle up to this sees centrally; up to PeripheralAngle it sees at the edge.</summary>
        public const float CentralAngle = 70f;
        public const float PeripheralAngle = 100f;

        /// <summary>A player this near is always central.</summary>
        public const float CloseCentralUnits = 80f;

        /// <summary>A central player nearer than this in clear view fills at least PointBlankRate.</summary>
        public const float PointBlankUnits = 125f;
        public const float PointBlankRate = 3.4f;

        /// <summary>The rate at zero distance and at the range edge.</summary>
        public const float NearRate = 2.4f;
        public const float FarRate = 0.35f;

        /// <summary>The rate's light factor is LitFloor + LitSpan x lit.</summary>
        public const float LitFloor = 0.25f;
        public const float LitSpan = 0.75f;

        /// <summary>The rate through partial cover, which blocks the line to the eye but not to the centre.</summary>
        public const float CoverExposure = 0.6f;

        public const float CrouchFactor = 0.6f;

        /// <summary>Faster than FastSpeedUnits per second fills FastFactor; slower than StillSpeedUnits, StillFactor.</summary>
        public const float FastSpeedUnits = 150f;
        public const float FastFactor = 1.25f;
        public const float StillSpeedUnits = 10f;
        public const float StillFactor = 0.8f;

        public const float PeripheralFactor = 0.25f;

        /// <summary>A gauge of a player only seen at the edge stops here.</summary>
        public const float PeripheralCap = 0.6f;

        public const float SearchingFill = 1.4f;
        public const float ChasedFill = 2.5f;

        /// <summary>The sighting threshold divides the fill and never drops below this.</summary>
        public const float MinSightThreshold = 0.2f;

        /// <summary>The gauge level that sees a player and the level that glimpses one.</summary>
        public const float SightLevel = 1f;
        public const float GlimpseLevel = 0.35f;

        /// <summary>A tick's dt is at most this many seconds.</summary>
        public const double MaxTickSeconds = 0.5;

        /// <summary>A gauge holds this long after its last positive rate, then drains DrainPerSecond.</summary>
        public const double DrainDelaySeconds = 0.65;
        public const float DrainPerSecond = 0.8f;

        /// <summary>A glimpse is followed by a pause of this many seconds before the next.</summary>
        public const double GlimpseCooldownSeconds = 3.0;

        /// <summary>A glimpse clue is rounded to this grid.</summary>
        public const float GlimpseGridUnits = 48f;

        /// <summary>Sound and voice behind a wall are heard within this share of the range; gunfire within GunfireWallFactor.</summary>
        public const float WallFactor = 0.45f;
        public const float GunfireWallFactor = 0.7f;

        /// <summary>The heard place is off by up to ClueErrorShare of the distance, at most ClueErrorMaxUnits.</summary>
        public const float ClueErrorShare = 0.15f;
        public const float ClueErrorMaxUnits = 120f;

        /// <summary>The range's floor in the error's distance ratio.</summary>
        public const float ClueRangeFloorUnits = 1f;

        /// <summary>An error below this leaves the place exact.</summary>
        public const float ClueErrorMinUnits = 8f;

        /// <summary>A NavMesh point for a heard place is kept only within this height of the true place.</summary>
        public const float ClueHeightUnits = 48f;

        /// <summary>A heard place that was offset snaps to the nearest NavMesh point within this.</summary>
        public const float ClueSnapUnits = 96f;

        /// <summary>Loudness of each noise the host passes to the hearing rule.</summary>
        public const float FootstepCrouchedLoudness = 0.15f;
        public const float FootstepWalkingLoudness = 0.55f;
        public const float FootstepSprintingLoudness = 1.2f;
        public const float DoorLoudness = 0.6f;
        public const float FlashlightClickLoudness = 0.4f;
        public const float VoiceLoudness = 0.5f;
        public const float GunshotLoudness = 2f;
        public const float ExplosionLoudness = 2f;
        public const float BulletHitLoudness = 2f;
        public const float OtherHitLoudness = 1.1f;

        /// <summary>
        /// Lethal Company values, with no addon equivalent: the loudness of a hard landing, a dropped item and a shovel
        /// hit; a crouched hard landing is HardLandingCrouchFactor as loud.
        /// </summary>
        public const float HardLandingLoudness = 1f;
        public const float HardLandingCrouchFactor = 0.6f;
        public const float DroppedItemLoudness = 0.5f;
        public const float ShovelHitLoudness = 0.8f;

        /// <summary>A shooter's next gunshot is refused until this long after their last admitted one.</summary>
        public const double ShotgunRepeatSeconds = 0.12;

        /// <summary>An item dropped again is refused until this long after its last admitted drop.</summary>
        public const double DroppedItemRepeatSeconds = 0.5;

        /// <summary>An explosion is refused within ExplosionRepeatSeconds of the last admitted one and nearer to it than ExplosionRepeatUnits.</summary>
        public const double ExplosionRepeatSeconds = 0.5;
        public const float ExplosionRepeatUnits = 128f;

        /// <summary>An explosion is a noise when its damage range is at least this.</summary>
        public const float ExplosionMinRangeUnits = 64f;

        /// <summary>Each machine checks its own player's speaking every VoiceReportSeconds; the host accepts at most one pulse per slot every VoiceAcceptSeconds.</summary>
        public const double VoiceReportSeconds = 0.5;
        public const double VoiceAcceptSeconds = 0.25;

        /// <summary>The wall test's line ends this far above the noise, in metres: a Lethal Company value.</summary>
        public const float HearingWallRaise = 0.3f;

        /// <summary>An investigation stops this long when a noise starts it, this long at least when a glimpse does.</summary>
        public const double InvestigateStopSeconds = 1.0;
        public const double GlimpseStopSeconds = 1.2;

        /// <summary>The body turns toward a glimpse only when it is farther than this in the plane and further than TurnMinAngle off the forward.</summary>
        public const float TurnMinDistanceUnits = 30f;
        public const float TurnMinAngle = 15f;

        /// <summary>The investigation ends within this straight distance of the clue, in metres: 100 cm.</summary>
        public const float ArrivalReach = 1f;

        /// <summary>A player nearer than ScanMinMetres or farther than ScanMaxMetres is hunted without a scan; both bounds scan.</summary>
        public const float ScanMinMetres = 3f;
        public const float ScanMaxMetres = 15f;

        /// <summary>A verify scans for ScanSeconds, waits GraceSeconds more, then decides.</summary>
        public const double ScanSeconds = 3.0;
        public const double GraceSeconds = 0.5;
    }

    /// <summary>The config-backed senses values.</summary>
    internal readonly struct Type05SensesSettings
    {
        public readonly float SightRange;
        public readonly bool SightLight;
        public readonly float LampRange;
        public readonly float LampBeamWidth;
        public readonly float HearingRange;
        public readonly float GunfireHearingRange;
        public readonly float VoiceHearingRange;
        public readonly bool ExtraNoises;
        public readonly bool SoundClues;

        public Type05SensesSettings(float sightRange, bool sightLight, float lampRange, float lampBeamWidth, float hearingRange,
            float gunfireHearingRange, float voiceHearingRange, bool extraNoises, bool soundClues)
        {
            SightRange = sightRange;
            SightLight = sightLight;
            LampRange = lampRange;
            LampBeamWidth = lampBeamWidth;
            HearingRange = hearingRange;
            GunfireHearingRange = gunfireHearingRange;
            VoiceHearingRange = voiceHearingRange;
            ExtraNoises = extraNoises;
            SoundClues = soundClues;
        }

        public static Type05SensesSettings Default => new Type05SensesSettings(
            Type05SensesTuning.DefaultSightRange, Type05SensesTuning.DefaultSightLight,
            Type05SensesTuning.DefaultLampRange, Type05SensesTuning.DefaultLampBeamWidth,
            Type05SensesTuning.DefaultHearingRange, Type05SensesTuning.DefaultGunfireHearingRange,
            Type05SensesTuning.DefaultVoiceHearingRange, Type05SensesTuning.DefaultExtraNoises,
            Type05SensesTuning.DefaultSoundClues);
    }
}
