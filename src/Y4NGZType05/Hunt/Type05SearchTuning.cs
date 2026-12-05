namespace Y4NGZType05
{
    /// <summary>
    /// The search's authored numbers: the personality, the search memory and the lead planner. Distances are metres
    /// (the addon's value in units, 1 u = 0.0254 m, is named beside each) and times are seconds on the rule clock.
    /// </summary>
    internal static class Type05SearchTuning
    {
        // Temper and its modulation.

        /// <summary>Temper is zero at this reactor ratio and above; it rises linearly over TemperSpan to one.</summary>
        public const double TemperStartRatio = 0.55;
        public const double TemperSpan = 0.4;

        /// <summary>The listen after a lost hunt is cut by this share of temper.</summary>
        public const float ListenTemperCut = 0.3f;

        /// <summary>The sense tick is CadenceSeconds at no temper and CadenceTemperCut shorter at full temper.</summary>
        public const double CadenceSeconds = 0.1;
        public const double CadenceTemperCut = 0.03;

        /// <summary>
        /// The sighting threshold is BaseSightThreshold at no temper, the sight rule's own (Type05Sight.FillMultiplier's
        /// default), and is cut by ThresholdTemperCut of temper.
        /// </summary>
        public const float BaseSightThreshold = 1f;
        public const float ThresholdTemperCut = 0.22f;

        /// <summary>The chase factor rises by this per temper; a recognized attacker's chase factor is at least RecognizedChaseFactor.</summary>
        public const float ChaseTemperGain = 0.06f;
        public const float RecognizedChaseFactor = 1.08f;

        // Attacker records and recognition.

        /// <summary>One record per player slot.</summary>
        public const int PlayerSlots = 32;

        public const int AttackCap = 8;

        /// <summary>A holder who hurt the robot less than AttackerSeconds ago is preferred by this factor on the squared distance.</summary>
        public const float AttackerSelectionFactor = 0.85f;
        public const double AttackerSeconds = 300.0;

        /// <summary>A sighting of a recent attacker holds recognition for this long.</summary>
        public const double RecognitionSeconds = 8.0;

        /// <summary>The recognition cue plays when the holder was last seen over CueUnseenSeconds ago and last cued over CueRepeatSeconds ago.</summary>
        public const double CueUnseenSeconds = 5.0;
        public const double CueRepeatSeconds = 25.0;

        /// <summary>A hit from an attacker the robot does not see is heard this far (45 u) from its feet, on the side the hit comes from.</summary>
        public const float HitClueMetres = 1.143f;

        // Sight history and escape habits.

        /// <summary>The sight history keeps its newest HistoryPoints samples, one per HistoryIntervalSeconds; a gap over HistoryGapSeconds clears it.</summary>
        public const int HistoryPoints = 8;
        public const double HistoryIntervalSeconds = 0.25;
        public const double HistoryGapSeconds = 3.0;

        /// <summary>An escape needs a flat movement of EscapeMinMetres (25 u) over the history and a newest sample under EscapeMaxAgeSeconds old, EscapeGapSeconds after the last learned escape.</summary>
        public const float EscapeMinMetres = 0.635f;
        public const double EscapeMaxAgeSeconds = 3.0;
        public const double EscapeGapSeconds = 1.5;

        /// <summary>The escape's cover is the nearest solid prop within EscapeCoverReach (100 u) of the newest sample, among the EscapeCoverLimit nearest within EscapeCoverRadius (180 u).</summary>
        public const float EscapeCoverRadius = 4.572f;
        public const int EscapeCoverLimit = 24;
        public const float EscapeCoverReach = 2.54f;

        /// <summary>A holder's habits: escapes per prop capped at HabitEscapeCap, at most HabitLimit props.</summary>
        public const int HabitEscapeCap = 5;
        public const int HabitLimit = 8;

        /// <summary>A flank needs FlankMinEscapes at a prop whose habit is under FlankHabitSeconds old and within FlankRadius (300 u) of the search origin; at most FlankLeads leads.</summary>
        public const int FlankMinEscapes = 2;
        public const double FlankHabitSeconds = 300.0;
        public const float FlankRadius = 7.62f;
        public const int FlankLeads = 2;

        /// <summary>A flank corner's preliminary score weighs the robot's approach direction by this.</summary>
        public const float FlankApproachWeight = 0.45f;

        // Props that count as cover.

        /// <summary>A prop's longest horizontal span is over PropSpanMin (25 u) and under PropSpanMax (240 u), its height over PropHeightMin (28 u).</summary>
        public const float PropSpanMin = 0.635f;
        public const float PropSpanMax = 6.096f;
        public const float PropHeightMin = 0.7112f;

        /// <summary>A cover corner stands PropPad (12 u) beyond HullHalfWidth from the prop's bounds; its focus is PropFocusHeight (45 u) over the search origin, PropLowFocusHeight (12 u) for a low wide prop.</summary>
        public const float PropPad = 0.3048f;
        public const float PropFocusHeight = 1.143f;
        public const float PropLowFocusHeight = 0.3048f;
        public const float PropLowHeight = 1.2192f;
        public const float PropLowSpan = 0.9144f;

        /// <summary>Cover leads read the CoverLimit nearest props within CoverRadius (280 u) and emit at most CoverLeads corners.</summary>
        public const float CoverRadius = 7.112f;
        public const int CoverLimit = 40;
        public const int CoverLeads = 8;

        // Evidence, failures and seen samples.

        public const int EvidenceLimit = 128;

        /// <summary>Evidence fades as exp(-age / EvidenceDecaySeconds).</summary>
        public const double EvidenceDecaySeconds = 45.0;

        /// <summary>A heard sound's strength with extra noises is clamp(SoundBase + SoundPerLoudness * loudness, SoundMin, SoundMax); otherwise SoundFlat.</summary>
        public const float SoundStrengthBase = 0.35f;
        public const float SoundStrengthPerLoudness = 0.3f;
        public const float SoundStrengthMin = 0.35f;
        public const float SoundStrengthMax = 0.95f;
        public const float SoundStrengthFlat = 0.65f;

        /// <summary>A failed approach is marked for FailedSeconds and costs FailedPenalty.</summary>
        public const double FailedSeconds = 8.0;
        public const float FailedPenalty = 4f;

        /// <summary>Seen samples older than SampleKeepSeconds are pruned; more than SampleLimit clear the table. A sample within SampleRadius (45 u) costs SamplePenalty fading over SampleFadeSeconds.</summary>
        public const double SampleKeepSeconds = 90.0;
        public const int SampleLimit = 16;
        public const float SampleRadius = 1.143f;
        public const float SamplePenalty = 3f;
        public const double SampleFadeSeconds = 45.0;

        /// <summary>A sample is aimed at SampleAim (40 u) over its point, inside the view when its flat direction dots the facing over SampleViewDot.</summary>
        public const float SampleAim = 1.016f;
        public const float SampleViewDot = 0.34f;

        /// <summary>The area an evidence entry or a lookup belongs to: the nearest within AreaRadius (120 u) and under AreaRise (80 u) of height.</summary>
        public const float AreaRadius = 3.048f;
        public const float AreaRise = 2.032f;

        // Hiding memory.

        /// <summary>Remembered hiding areas: at most HidingAreaLimit, each visit adds HidingVisitStep up to HidingVisitCap, within HidingAreaRadius (90 u) of an area.</summary>
        public const int HidingAreaLimit = 64;
        public const float HidingVisitStep = 0.1f;
        public const float HidingVisitCap = 5f;
        public const float HidingAreaRadius = 2.286f;

        /// <summary>A remembered hiding area leads when under HidingAreaSeconds old and within HidingAreaReach (450 u) of the origin; at most HidingAreaLeads.</summary>
        public const double HidingAreaSeconds = 300.0;
        public const float HidingAreaReach = 11.43f;
        public const int HidingAreaLeads = 2;

        /// <summary>A hiding observation needs a crouching player or an observed speed under HidingSlowSpeed (25 u/s).</summary>
        public const float HidingSlowSpeed = 0.635f;

        /// <summary>A holder's hiding kind is learned at most once per KindGateSeconds; a non-open kind's preference becomes min(KindCap, faded + KindStep) and fades over KindFadeSeconds.</summary>
        public const double KindGateSeconds = 8.0;
        public const float KindCap = 3f;
        public const float KindStep = 1f;
        public const double KindFadeSeconds = 600.0;

        /// <summary>The hiding rays: the up ray starts HideUpStart (8 u) over the point and is HideUpLength (64 u) long; the side rays are HideSideHeight (30 u) up and HideSideLength (48 u) long.</summary>
        public const float HideUpStart = 0.2032f;
        public const float HideUpLength = 1.6256f;
        public const float HideSideHeight = 0.762f;
        public const float HideSideLength = 1.2192f;

        /// <summary>Areas the adjacent fallback has visited this search.</summary>
        public const int VisitedLimit = 64;

        /// <summary>The adjacent fallback scores FallbackAgeWeight * min(FallbackAgeCap, seconds since visited) + FallbackHeadingWeight * heading dot - FallbackHeightWeight * height difference (0.1 per u).</summary>
        public const float FallbackAgeWeight = 10f;
        public const double FallbackAgeCap = 30.0;
        public const float FallbackHeadingWeight = 25f;
        public const float FallbackHeightWeight = 3.937008f;

        // The planner.

        /// <summary>An observation older than DirectionSeconds no longer sets a lead's direction.</summary>
        public const double DirectionSeconds = 20.0;

        /// <summary>Prediction and interception need an observation under FreshSeconds old; prediction a speed of PredictionSpeed (20 u/s) and projects PredictionSeconds ahead, at most PredictionReach (140 u).</summary>
        public const double FreshSeconds = 8.0;
        public const float PredictionSpeed = 0.508f;
        public const float PredictionSeconds = 0.8f;
        public const float PredictionReach = 3.556f;

        /// <summary>Branches: breadth-first over the areas to BranchDepth, at most WalkLimit areas, within BranchRadius (700 u) of the origin, each step under AreaRise of height.</summary>
        public const int BranchDepth = 3;
        public const int WalkLimit = 24;
        public const float BranchRadius = 17.78f;
        public const int NeighbourLimit = 12;

        /// <summary>A branch scores BranchAheadWeight * ahead + BranchEvidenceWeight * evidence - penalty - route / BranchRouteScale; the first BranchLeads become leads.</summary>
        public const float BranchAheadWeight = 2f;
        public const float BranchEvidenceWeight = 3f;
        public const float BranchRouteScale = 17.78f;
        public const int BranchLeads = 4;

        /// <summary>
        /// Interception looks at the first InterceptBranches branches of an observation moving at InterceptSpeed (40 u/s)
        /// or faster: the branch is over InterceptAhead (60 u) ahead, under InterceptPenaltyMax of penalty, saves over
        /// InterceptSaving (35 u) and is reached within InterceptEtaSlack seconds of the target's time, with speed floors
        /// RobotSpeedFloor (20 u/s) and ObservedSpeedFloor (40 u/s). Candidates rank by saving plus InterceptBranchWeight (12 u) per branch score.
        /// </summary>
        public const int InterceptBranches = 6;
        public const float InterceptSpeed = 1.016f;
        public const float InterceptAhead = 1.524f;
        public const float InterceptPenaltyMax = 3f;
        public const float InterceptSaving = 0.889f;
        public const float InterceptEtaSlack = 2f;
        public const float InterceptBranchWeight = 0.3048f;
        public const float RobotSpeedFloor = 0.508f;
        public const float ObservedSpeedFloor = 1.016f;

        /// <summary>Hiding spots: areas within SpotRadius (500 u) of the origin, at most SpotLeads; the approach is SpotShift (60 u) toward the origin, the focus SpotFocus (24 u) over the spot.</summary>
        public const float SpotRadius = 12.7f;
        public const int SpotLeads = 6;
        public const float SpotShift = 1.524f;
        public const float SpotFocus = 0.6096f;

        /// <summary>The adjacent areas that lead.</summary>
        public const int AdjacentLeads = 3;

        /// <summary>The base score of each lead kind, in the order of Type05LeadKind.</summary>
        public const float FlankBase = 3f;
        public const float InterceptBase = 2.5f;
        public const float BranchBase = 1.5f;
        public const float PredictionBase = 2f;
        public const float HidingAreaBase = 2f;
        public const float PropCoverBase = 1f;
        public const float HidingSpotBase = 1.2f;
        public const float AdjacentBase = 0.5f;

        /// <summary>A lead's final score: base + ScoreEvidenceWeight * evidence - ScorePenaltyWeight * penalty - distance / ScoreDistanceScale (900 u) + ScoreDirectionWeight * direction + ScoreHidingWeight * kind preference.</summary>
        public const float ScoreEvidenceWeight = 2f;
        public const float ScorePenaltyWeight = 0.5f;
        public const float ScoreDistanceScale = 22.86f;
        public const float ScoreDirectionWeight = 0.8f;
        public const float ScoreHidingWeight = 0.6f;

        /// <summary>Only the first RankLimit ranked leads are considered. At most PathQueries of them get a full route check; the rest are admitted cheaply.</summary>
        public const int RankLimit = 12;
        public const int PathQueries = 4;

        /// <summary>A lead snaps within AdmitRadius (100 u), shifted at most AdmitShift (80 u) and AdmitRise (40 u) of height.</summary>
        public const float AdmitRadius = 2.54f;
        public const float AdmitShift = 2.032f;
        public const float AdmitRise = 1.016f;

        /// <summary>
        /// The robot's hull, the addon's collision box (init.lua:48): HullHalfWidth (40 cm, the addon's 40 / 2.54 u) to
        /// each side, up to HullTop (220 cm plus the 2 u its fit trace starts above the point, server_intelligence.lua:45)
        /// over the point it stands on. A cover corner's pad and the admission fit read it.
        /// </summary>
        public const float HullHalfWidth = 0.4f;
        public const float HullTop = 2.2508f;

        /// <summary>The facility NavMesh's bake radius, the fit's width limit when the robot's agent type has no NavMesh settings to read.</summary>
        public const float FallbackBakeRadius = 0.35f;

        /// <summary>An admitted lead is farther than DuplicateMetres (40 u) from an admitted one and from the origin; its penalty is under AdmitPenaltyMax with investigation memory on.</summary>
        public const float DuplicateMetres = 1.016f;
        public const float OriginMetres = 1.016f;
        public const float AdmitPenaltyMax = 3f;

        /// <summary>A lead whose approach timed out is skipped for TimeoutSeconds in this search; its point is keyed on a KeyCell (8 u) grid; the search keeps TimeoutLimit.</summary>
        public const double TimeoutSeconds = 20.0;
        public const float KeyCell = 0.2032f;
        public const int TimeoutLimit = 16;

        /// <summary>A step's point is farther than StepMinMetres (45 u) from the robot.</summary>
        public const float StepMinMetres = 1.143f;

        /// <summary>A lead's walk may take metres / max(ApproachFloorSpeed, walk speed) + ApproachPadSeconds, clamped to ApproachMinSeconds and ApproachMaxSeconds.</summary>
        public const float ApproachFloorSpeed = 0.508f;
        public const float ApproachPadSeconds = 4f;
        public const float ApproachMinSeconds = 5f;
        public const float ApproachMaxSeconds = 16f;

        /// <summary>A plain lead asks for the lidar when its roll is under LidarRoll; a focus lead whose lidar does not run holds FocusHoldLidar seconds.</summary>
        public const double LidarRoll = 0.5;
        public const float FocusHoldLidar = 2f;

        /// <summary>The watch: a branch of the first WatchBranches with WatchExits exits; arrival within WatchArrival (30 u); WatchApproachSeconds to reach it, WatchStandSeconds from arrival; WatchPauseSeconds between watches, WatchRetrySeconds after none; over WatchMinLeft seconds of search left.</summary>
        public const int WatchBranches = 4;
        public const int WatchExits = 2;
        public const float WatchArrival = 0.762f;
        public const double WatchApproachSeconds = 9.0;
        public const double WatchStandSeconds = 5.0;
        public const double WatchPauseSeconds = 15.0;
        public const double WatchRetrySeconds = 0.75;
        public const double WatchMinLeft = 3.0;

        /// <summary>The watching robot looks WatchLookHeight (50 u) over the origin.</summary>
        public const float WatchLookHeight = 1.27f;

        /// <summary>An inspection's samples: the lead point, its area and up to SampleCorners neighbouring areas.</summary>
        public const int SampleCorners = 4;

        /// <summary>An inspect without a focus, the turn after the initial inspect and the pause's turn look LookMetres (100 u) along their heading.</summary>
        public const float LookMetres = 2.54f;

        /// <summary>After the initial inspect the robot turns GlanceMinDegrees to GlanceMaxDegrees to a random side.</summary>
        public const float GlanceMinDegrees = 20f;
        public const float GlanceMaxDegrees = 60f;

        /// <summary>A step with nowhere to go turns PauseTurnDegrees to the robot's right, then waits PauseSeconds.</summary>
        public const float PauseTurnDegrees = 90f;
        public const double PauseSeconds = 0.3;
    }
}
