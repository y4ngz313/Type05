using System;
using System.Globalization;
using Y4NGZMonsters.Shared.Possession;

namespace Y4NGZType05
{
    /// <summary>What [E] does on a nearby door while a ghost drives Type-05.</summary>
    internal enum Type05PossessionDoorAction : byte
    {
        None = 0,
        Weld = 1,
        Cut = 2,
    }

    /// <summary>What triggered a dormant body's sleeper alert for the possessing ghost.</summary>
    internal enum Type05SleeperAlertKind : byte
    {
        None = 0,
        Nearby = 1,
        Noise = 2,
    }

    /// <summary>Which catch tier [LMB] selects for an eligible front-arc victim.</summary>
    internal enum Type05PossessionCatchTier : byte
    {
        None = 0,
        FullCatch = 1,
        LowGrab = 2,
        Slap = 3,
    }

    /// <summary>Why a ghost's [RMB] body switch is ready or refused.</summary>
    internal enum Type05PossessionSwitchStatus : byte
    {
        Ready = 0,
        Busy = 1,
        NoTarget = 2,
        DoorwayBlocked = 3,
        Cooling = 4,
    }

    /// <summary>
    /// Host-tracked sleeper alert for the possessing ghost: one body index (0-based, or Type05State.NoBody),
    /// what triggered it and when it expires on the rule clock.
    /// </summary>
    internal struct Type05SleeperAlertState
    {
        public int BodyIndex;
        public Type05SleeperAlertKind Kind;
        public double ExpiresAt;

        public void Clear()
        {
            BodyIndex = Type05State.NoBody;
            Kind = Type05SleeperAlertKind.None;
            ExpiresAt = double.NegativeInfinity;
        }

        public void Trigger(int bodyIndex, Type05SleeperAlertKind kind, double now)
        {
            if (bodyIndex < 0 || kind == Type05SleeperAlertKind.None)
                return;

            BodyIndex = bodyIndex;
            Kind = kind;
            ExpiresAt = now + Type05PossessionRules.SleeperAlertDurationSeconds;
        }

        /// <summary>Clears the alert when expired, matching the active body or no longer eligible; returns whether one stays active.</summary>
        public bool Refresh(double now, int activeBodyIndex, bool targetStillEligible)
        {
            if (Kind == Type05SleeperAlertKind.None || BodyIndex < 0 || BodyIndex == activeBodyIndex
                || !targetStillEligible || now >= ExpiresAt)
            {
                Clear();
                return false;
            }

            return true;
        }
    }

    /// <summary>Unpacked server-to-ghost HUD snapshot carried in a single 32-bit NetworkVariable.</summary>
    internal readonly struct Type05PossessionHudState
    {
        public readonly bool CanCatch;
        public readonly bool LethalAllowed;
        public readonly bool SwitchBusy;
        public readonly bool SwitchCooling;
        public readonly bool DoorwayBlocked;
        public readonly bool LampOn;
        public readonly bool LampCooling;
        public readonly bool ChassisRebooting;
        public readonly Type05PossessionDoorAction DoorAction;
        public readonly int TargetBodyNumber;
        public readonly int AlertBodyNumber;
        public readonly Type05SleeperAlertKind AlertKind;

        public Type05PossessionHudState(
            bool canCatch,
            bool lethalAllowed,
            bool switchBusy,
            bool switchCooling,
            bool doorwayBlocked,
            bool lampOn,
            bool lampCooling,
            bool chassisRebooting,
            Type05PossessionDoorAction doorAction,
            int targetBodyNumber,
            int alertBodyNumber,
            Type05SleeperAlertKind alertKind)
        {
            CanCatch = canCatch;
            LethalAllowed = lethalAllowed;
            SwitchBusy = switchBusy;
            SwitchCooling = switchCooling;
            DoorwayBlocked = doorwayBlocked;
            LampOn = lampOn;
            LampCooling = lampCooling;
            ChassisRebooting = chassisRebooting;
            DoorAction = doorAction;
            TargetBodyNumber = targetBodyNumber;
            AlertBodyNumber = alertBodyNumber;
            AlertKind = alertKind;
        }
    }

    /// <summary>
    /// Unity-free rules for an Afterlife ghost possessing Type-05: dormant body outline filtering, aim-cone and aux-key
    /// body selection, doorway-safe [RMB] body switching, sleeper alerts, state-driven walk/pursuit/idle locomotion,
    /// [LMB] catch tiering with allowLethal safety, [E] context door weld/cut vs headlamp toggle, camera snap detection
    /// and zero-allocation HUD formatting.
    /// </summary>
    internal static class Type05PossessionRules
    {
        /// <summary>Uniform ghost-only Core outline channel for all dormant Type05Body props (Channel 1 Green).</summary>
        internal const int DormantBodyOutlineChannel = 1;

        internal const float CameraDistanceMetres = 5.2f;
        internal const float CameraPivotHeightMetres = 2.2f;

        internal const float HandoverCooldownSeconds = 5.0f;
        internal const double SleeperAlertDurationSeconds = 6.0;
        internal const double ManualSelectHoldSeconds = 4.0;
        internal const float LampToggleCooldownSeconds = 0.75f;

        internal const float AimConeDegrees = 35f;
        internal const float BodyAimHeightOffsetMetres = 1.25f;

        internal const float StandingTurnDegreesPerSecond = Type05BodyTuning.StandingTurnRate;
        internal const float IdleTurnDeadZoneDegrees = 2f;
        internal const float StopIdleSpeedThreshold = 0.15f;

        internal const float CatchFrontHalfAngleDegrees = 65f;
        internal const float SlapTriggerReachMetres = 2.15f;

        internal const float DoorInteractMaxDistanceMetres = 3.5f;
        internal const float DoorInteractMaxVerticalMetres = 2.2f;
        internal const float DoorInteractHalfAngleDegrees = 70f;
        internal const float DoorInteractCloseOverrideMetres = 1.6f;

        internal const int AuxActionNone = 0;
        internal const int AuxActionSlotMin = 1;
        internal const int AuxActionSlotMax = 9;
        internal const int AuxActionCycleNext = 10;

        // Packed 32-bit HUD layout.
        private const uint FlagCanCatch = 1u << 0;
        private const uint FlagLethalAllowed = 1u << 1;
        private const uint FlagSwitchBusy = 1u << 2;
        private const uint FlagSwitchCooling = 1u << 3;
        private const uint FlagDoorwayBlocked = 1u << 4;
        private const uint FlagLampOn = 1u << 5;
        private const uint FlagLampCooling = 1u << 6;
        private const uint FlagChassisRebooting = 1u << 7;
        private const int DoorActionShift = 8;
        private const uint DoorActionMask = 0x3u;
        private const int TargetBodyShift = 10;
        private const uint BodyNumberMask = 0x3Fu;
        private const int AlertBodyShift = 16;
        private const int AlertKindShift = 22;
        private const uint AlertKindMask = 0x3u;

        // Zero-allocation HUD caches (rebuilt only when key labels or body numbers change).
        private static readonly PossessionHudLine CatchExecuteTip = new PossessionHudLine("Catch / execute");
        private static readonly PossessionHudLine SlapThrowTip = new PossessionHudLine("Slap / throw");
        private static readonly PossessionHudLine SwitchBusyTip = new PossessionHudLine("Switch body");
        private static readonly PossessionHudLine SwitchNoneTip = new PossessionHudLine("No dormant bodies");
        private static readonly PossessionHudLine SwitchDoorwayTip = new PossessionHudLine("Clear doorway to switch");
        private static readonly PossessionHudLine SwitchCoolingTip = new PossessionHudLine("Switch cooling");
        private static readonly PossessionHudLine WeldDoorTip = new PossessionHudLine("Weld door");
        private static readonly PossessionHudLine CutWeldTip = new PossessionHudLine("Cut weld");
        private static readonly PossessionHudLine LampOnTip = new PossessionHudLine("Headlamp on");
        private static readonly PossessionHudLine LampOffTip = new PossessionHudLine("Headlamp off");
        private static readonly PossessionHudLine FreeLookTip = new PossessionHudLine("Free-look", hold: true);
        private static readonly PossessionHudLine LeaveTip = new PossessionHudLine("Leave monster");
        private static readonly string PursuitTip = PossessionMath.HudLine("Pursuit stride", "Shift");
        private const string ChassisRebootingLine = "Chassis : Rebooting";

        private static readonly PossessionHudLine[] SwitchToBodyTips = BuildSwitchToBodyLines();
        private static readonly string[] AlertNearbyLines = BuildAlertLines("nearby");
        private static readonly string[] AlertNoiseLines = BuildAlertLines("noise");

        private static PossessionHudLine[] BuildSwitchToBodyLines()
        {
            var lines = new PossessionHudLine[Type05DormantTuning.MaxBodies + 1];
            for (int n = 1; n < lines.Length; n++)
                lines[n] = new PossessionHudLine("Switch to Body #" + n.ToString(CultureInfo.InvariantCulture));
            return lines;
        }

        private static string[] BuildAlertLines(string kind)
        {
            var lines = new string[Type05DormantTuning.MaxBodies + 1];
            for (int n = 1; n < lines.Length; n++)
                lines[n] = "Sleeper alert : Body #" + n.ToString(CultureInfo.InvariantCulture) + " (" + kind + ")";
            return lines;
        }

        /// <summary>
        /// Phases a ghost may start possessing Type-05 in: Dormant (wakes it on takeover) through awake work/inspect
        /// phases; never mid-catch, mid-weld, hurt, shutdown, dying or dead.
        /// </summary>
        internal static bool CanPossessPhase(Type05Phase phase)
        {
            switch (phase)
            {
                case Type05Phase.Dormant:
                case Type05Phase.Waking:
                case Type05Phase.Idle:
                case Type05Phase.Walking:
                case Type05Phase.Turning:
                case Type05Phase.Working:
                case Type05Phase.Inspecting:
                    return true;
                default:
                    return false;
            }
        }

        internal static bool CanPossess(bool spawned, bool alive, bool ventDone, bool stunned, bool declined, Type05Phase phase) =>
            spawned && alive && ventDone && !stunned && !declined && CanPossessPhase(phase);

        /// <summary>
        /// Whether a dormant Type05Body prop should receive the uniform Channel 1 Green ghost-only outline:
        /// spawned, active in hierarchy, locally shown (renderers enabled), not the active robot's body and not
        /// Active or Destroyed. Resting, Sleep and cooling Shutdown props are included.
        /// </summary>
        internal static bool ShouldOutlineBody(bool spawned, bool activeInHierarchy, bool shown, int bodyIndex, int activeBodyIndex, Type05BodyMode mode)
        {
            if (!spawned || !activeInHierarchy || !shown || bodyIndex < 0 || bodyIndex == activeBodyIndex)
                return false;

            return mode != Type05BodyMode.Active && mode != Type05BodyMode.Destroyed;
        }

        /// <summary>
        /// Pure test helper mirroring Type05Body.CollectGhostOutlineRoots: writes up to output.Length eligible body
        /// indices with zero allocations and sets outlineChannel to DormantBodyOutlineChannel (1 = Green).
        /// </summary>
        internal static int CollectOutlineBodyIndices(
            int activeBodyIndex,
            bool[] spawned,
            bool[] activeInHierarchy,
            bool[] shown,
            Type05BodyMode[] modes,
            int count,
            int[] output,
            out int outlineChannel)
        {
            outlineChannel = DormantBodyOutlineChannel;
            if (output == null || output.Length == 0 || count <= 0)
                return 0;

            int written = 0;
            int limit = Math.Min(count, Math.Min(spawned.Length, Math.Min(activeInHierarchy.Length, Math.Min(shown.Length, modes.Length))));
            for (int i = 0; i < limit && written < output.Length; i++)
            {
                if (ShouldOutlineBody(spawned[i], activeInHierarchy[i], shown[i], i, activeBodyIndex, modes[i]))
                    output[written++] = i;
            }

            return written;
        }

        /// <summary>True while locomotion is held by wake, HoleWait carve clearing, catch attack, door work, damage or stun.</summary>
        internal static bool IsMovementLocked(Type05Phase phase, bool handoverWake, bool doorBusy, bool stunned, bool waitingForNavMesh)
        {
            if (handoverWake || doorBusy || stunned || waitingForNavMesh)
                return true;

            switch (phase)
            {
                case Type05Phase.Dormant:
                case Type05Phase.Waking:
                case Type05Phase.Hurt:
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                case Type05Phase.Dead:
                case Type05Phase.Attacking:
                case Type05Phase.Welding:
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>True when Type-05 is free for [LMB] catch, [RMB] switch or [E] door/lamp actions.</summary>
        internal static bool IsActionFree(Type05Phase phase, bool firstWakeDone, bool handoverWake, bool catchBusy, bool doorBusy, bool stunned)
        {
            if (!firstWakeDone || handoverWake || catchBusy || doorBusy || stunned)
                return false;

            return phase == Type05Phase.Idle || phase == Type05Phase.Walking || phase == Type05Phase.Turning || phase == Type05Phase.Working;
        }

        /// <summary>Authentic walk vs [Shift] pursuit gait speed and clip for possessed movement.</summary>
        internal static float ResolveMoveGait(bool sprintHeld, float walkSpeed, float huntSpeed, out Type05Clip clip)
        {
            if (sprintHeld)
            {
                clip = Type05Clip.WalkChase1;
                return Type05HuntMind.ChaseSpeed(huntSpeed, away: true, personality: 1f, burstFactor: 1f);
            }

            clip = Type05Clip.Walk;
            return walkSpeed;
        }

        /// <summary>Smooth idle yaw step toward lookYaw at authentic StandingTurnRate, respecting the dead zone.</summary>
        internal static float StepIdleYaw(float currentYaw, float lookYaw, float dt)
        {
            if (!float.IsFinite(currentYaw) || !float.IsFinite(lookYaw) || !float.IsFinite(dt) || dt <= 0f)
                return currentYaw;

            float delta = (lookYaw - currentYaw) % 360f;
            if (delta > 180f)
                delta -= 360f;
            else if (delta < -180f)
                delta += 360f;
            if (Math.Abs(delta) <= IdleTurnDeadZoneDegrees)
                return currentYaw;

            float step = StandingTurnDegreesPerSecond * dt;
            return currentYaw + Math.Max(-step, Math.Min(step, delta));
        }

        /// <summary>Unit forward direction of Unity's Quaternion.Euler(pitchDeg, yawDeg, 0) * Vector3.forward.</summary>
        internal static void LookDirection(float lookYawDeg, float lookPitchDeg, out float dirX, out float dirY, out float dirZ)
        {
            if (!float.IsFinite(lookYawDeg))
                lookYawDeg = 0f;
            if (!float.IsFinite(lookPitchDeg))
                lookPitchDeg = 0f;

            double yaw = lookYawDeg * (Math.PI / 180.0);
            double pitch = lookPitchDeg * (Math.PI / 180.0);
            double cosPitch = Math.Cos(pitch);
            dirX = (float)(Math.Sin(yaw) * cosPitch);
            dirY = (float)(-Math.Sin(pitch));
            dirZ = (float)(Math.Cos(yaw) * cosPitch);
        }

        /// <summary>
        /// Selects which eligible dormant body [RMB] will jump into:
        /// 1) Direct [1]-[9] or [Tab] cycle pins a specific eligible body for ManualSelectHoldSeconds;
        /// 2) Otherwise, the eligible body with smallest angular deviation within AimConeDegrees (35 deg) of the look ray;
        /// 3) Fallback: the best-aligned eligible body overall so [RMB] always shows a deterministic target when one exists.
        /// Returns -1 when no dormant body is eligible.
        /// </summary>
        internal static int SelectTargetBody(
            Type05BodyLedger ledger,
            double clipNow,
            double ruleNow,
            Type05Point rayOrigin,
            float lookYawDeg,
            float lookPitchDeg,
            int auxAction,
            ref int pinnedBody,
            ref double manualSelectUntil)
        {
            if (ledger == null || !ledger.Ready)
            {
                pinnedBody = Type05State.NoBody;
                manualSelectUntil = double.NegativeInfinity;
                return Type05State.NoBody;
            }

            if (pinnedBody >= 0 && !ledger.Eligible(pinnedBody, clipNow))
            {
                pinnedBody = Type05State.NoBody;
                manualSelectUntil = double.NegativeInfinity;
            }

            if (auxAction == AuxActionCycleNext)
            {
                int next = NextEligibleBody(ledger, clipNow, pinnedBody);
                if (next >= 0)
                {
                    pinnedBody = next;
                    manualSelectUntil = ruleNow + ManualSelectHoldSeconds;
                }
            }
            else if (auxAction >= AuxActionSlotMin && auxAction <= AuxActionSlotMax)
            {
                int requested = auxAction - 1;
                if (ledger.Eligible(requested, clipNow))
                {
                    pinnedBody = requested;
                    manualSelectUntil = ruleNow + ManualSelectHoldSeconds;
                }
            }

            if (pinnedBody >= 0 && ruleNow < manualSelectUntil && ledger.Eligible(pinnedBody, clipNow))
                return pinnedBody;

            LookDirection(lookYawDeg, lookPitchDeg, out float dirX, out float dirY, out float dirZ);
            float cosCone = (float)Math.Cos(AimConeDegrees * (Math.PI / 180.0));

            int bestConeBody = Type05State.NoBody;
            float bestConeDot = float.NegativeInfinity;
            float bestConeDistSqr = float.PositiveInfinity;

            int bestAnyBody = Type05State.NoBody;
            float bestAnyDot = float.NegativeInfinity;
            float bestAnyDistSqr = float.PositiveInfinity;

            for (int i = 0; i < ledger.Count; i++)
            {
                if (!ledger.Eligible(i, clipNow))
                    continue;

                ref readonly Type05BodyState shown = ref ledger.Record(i).Shown;
                float dx = shown.X - rayOrigin.X;
                float dy = (shown.Y + BodyAimHeightOffsetMetres) - rayOrigin.Y;
                float dz = shown.Z - rayOrigin.Z;
                float distSqr = dx * dx + dy * dy + dz * dz;
                float dot;
                if (distSqr > 1e-6f)
                {
                    float invDist = 1f / (float)Math.Sqrt(distSqr);
                    dot = (dx * dirX + dy * dirY + dz * dirZ) * invDist;
                }
                else
                {
                    dot = 1f;
                }

                if (dot >= cosCone && IsBetterCandidate(dot, distSqr, bestConeDot, bestConeDistSqr))
                {
                    bestConeBody = i;
                    bestConeDot = dot;
                    bestConeDistSqr = distSqr;
                }

                if (IsBetterCandidate(dot, distSqr, bestAnyDot, bestAnyDistSqr))
                {
                    bestAnyBody = i;
                    bestAnyDot = dot;
                    bestAnyDistSqr = distSqr;
                }
            }

            int chosen = bestConeBody >= 0 ? bestConeBody : bestAnyBody;
            pinnedBody = chosen;
            return chosen;
        }

        private static bool IsBetterCandidate(float dot, float distSqr, float bestDot, float bestDistSqr)
        {
            const float DotTieEpsilon = 1e-4f;
            if (dot > bestDot + DotTieEpsilon)
                return true;
            return Math.Abs(dot - bestDot) <= DotTieEpsilon && distSqr < bestDistSqr;
        }

        /// <summary>Next eligible body index after <paramref name="currentSelection"/> in ascending wrap-around order, or -1.</summary>
        internal static int NextEligibleBody(Type05BodyLedger ledger, double clipNow, int currentSelection)
        {
            if (ledger == null || !ledger.Ready || ledger.Count <= 0)
                return Type05State.NoBody;

            int start = currentSelection >= 0 && currentSelection < ledger.Count ? currentSelection : -1;
            for (int step = 1; step <= ledger.Count; step++)
            {
                int candidate = (start + step) % ledger.Count;
                if (ledger.Eligible(candidate, clipNow))
                    return candidate;
            }

            return Type05State.NoBody;
        }

        /// <summary>Evaluates whether [RMB] body switch is ready, or why it refuses without spending cooldown.</summary>
        internal static Type05PossessionSwitchStatus EvaluateSwitchStatus(
            bool actionFree,
            bool roundOpen,
            int targetBody,
            bool retireSpotClear,
            bool cooldownReady)
        {
            if (!actionFree || !roundOpen)
                return Type05PossessionSwitchStatus.Busy;
            if (targetBody < 0)
                return Type05PossessionSwitchStatus.NoTarget;
            if (!retireSpotClear)
                return Type05PossessionSwitchStatus.DoorwayBlocked;
            if (!cooldownReady)
                return Type05PossessionSwitchStatus.Cooling;
            return Type05PossessionSwitchStatus.Ready;
        }

        /// <summary>
        /// Tracks TransferGeneration on the possessing client: initializes without snapping on the first frame, then
        /// returns true once on each generation increment so the 3rd-person chase camera snaps crisply to the new body.
        /// </summary>
        internal static bool ShouldSnapCamera(int currentGeneration, ref bool initialized, ref int lastGeneration)
        {
            if (!initialized)
            {
                initialized = true;
                lastGeneration = currentGeneration;
                return false;
            }

            if (currentGeneration != lastGeneration)
            {
                lastGeneration = currentGeneration;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Classifies [LMB] reach against an eligible front-arc victim:
        /// FullCatch inside authentic hunt ready reach (&lt; 1.15 m), LowGrab when under cover inside LowReach,
        /// Slap inside SlapTriggerReachMetres (2.15 m), else None.
        /// </summary>
        internal static Type05PossessionCatchTier ClassifyCatchTier(Type05Point robotFeet, Type05Point victimFeet, bool underCover)
        {
            float distance = Type05Point.Distance(robotFeet, victimFeet);
            if (Type05HuntMind.InReach(true, distance))
                return Type05PossessionCatchTier.FullCatch;
            if (underCover && Type05LowGrabRules.LowReach(robotFeet, victimFeet))
                return Type05PossessionCatchTier.LowGrab;
            if (distance <= SlapTriggerReachMetres)
                return Type05PossessionCatchTier.Slap;
            return Type05PossessionCatchTier.None;
        }

        /// <summary>
        /// Resolves the catch action for a possessed [LMB] strike while enforcing the snapshotted allowLethal flag:
        /// when allowLethal is false, Execute is never selected (downgraded to Throw/LowThrow/Slap).
        /// </summary>
        internal static Type05CatchAction SelectPossessedCatchAction(
            Type05PossessionCatchTier tier,
            float yawDifference,
            bool low,
            bool underCover,
            bool allowLethal,
            bool executionCandidate,
            bool contextual,
            bool standingBlocked,
            Random random)
        {
            switch (tier)
            {
                case Type05PossessionCatchTier.FullCatch:
                {
                    bool execute = allowLethal && executionCandidate;
                    Type05CatchAction action = Type05CatchRules.Select(yawDifference, low, underCover, execute, contextual, standingBlocked, random);
                    if (!allowLethal && action == Type05CatchAction.Execute)
                        return low || standingBlocked ? Type05CatchAction.LowThrow : Type05CatchAction.Throw;
                    return action;
                }
                case Type05PossessionCatchTier.LowGrab:
                    return Type05CatchAction.LowThrow;
                case Type05PossessionCatchTier.Slap:
                    return random.Next(2) == 0 ? Type05CatchAction.SlapLeft : Type05CatchAction.SlapRight;
                default:
                    return Type05CatchAction.None;
            }
        }

        /// <summary>Decides whether [E] should Weld or Cut a nearby door group (or None when unavailable).</summary>
        internal static Type05PossessionDoorAction ClassifyDoorAction(
            bool doorInteractionEnabled,
            bool doorSealingEnabled,
            bool locked,
            bool welded,
            bool held,
            bool sealing)
        {
            if (!doorInteractionEnabled || sealing)
                return Type05PossessionDoorAction.None;
            if (welded || locked)
                return Type05PossessionDoorAction.Cut;
            if (!held && doorSealingEnabled)
                return Type05PossessionDoorAction.Weld;
            return Type05PossessionDoorAction.None;
        }

        /// <summary>1-based display number (1..63) for a body index, or 0 for Type05State.NoBody.</summary>
        internal static int BodyDisplayNumber(int bodyIndex) =>
            bodyIndex >= 0 && bodyIndex < Type05DormantTuning.MaxBodies ? bodyIndex + 1 : 0;

        /// <summary>Packs the host's possession HUD state into one 32-bit word for replication.</summary>
        internal static uint PackHud(in Type05PossessionHudState hud)
        {
            uint packed = 0u;
            if (hud.CanCatch) packed |= FlagCanCatch;
            if (hud.LethalAllowed) packed |= FlagLethalAllowed;
            if (hud.SwitchBusy) packed |= FlagSwitchBusy;
            if (hud.SwitchCooling) packed |= FlagSwitchCooling;
            if (hud.DoorwayBlocked) packed |= FlagDoorwayBlocked;
            if (hud.LampOn) packed |= FlagLampOn;
            if (hud.LampCooling) packed |= FlagLampCooling;
            if (hud.ChassisRebooting) packed |= FlagChassisRebooting;

            packed |= ((uint)hud.DoorAction & DoorActionMask) << DoorActionShift;
            packed |= ((uint)Math.Clamp(hud.TargetBodyNumber, 0, (int)BodyNumberMask) & BodyNumberMask) << TargetBodyShift;
            packed |= ((uint)Math.Clamp(hud.AlertBodyNumber, 0, (int)BodyNumberMask) & BodyNumberMask) << AlertBodyShift;
            packed |= ((uint)hud.AlertKind & AlertKindMask) << AlertKindShift;
            return packed;
        }

        /// <summary>Unpacks a replicated 32-bit HUD word.</summary>
        internal static Type05PossessionHudState UnpackHud(uint packed) => new Type05PossessionHudState(
            canCatch: (packed & FlagCanCatch) != 0u,
            lethalAllowed: (packed & FlagLethalAllowed) != 0u,
            switchBusy: (packed & FlagSwitchBusy) != 0u,
            switchCooling: (packed & FlagSwitchCooling) != 0u,
            doorwayBlocked: (packed & FlagDoorwayBlocked) != 0u,
            lampOn: (packed & FlagLampOn) != 0u,
            lampCooling: (packed & FlagLampCooling) != 0u,
            chassisRebooting: (packed & FlagChassisRebooting) != 0u,
            doorAction: (Type05PossessionDoorAction)((packed >> DoorActionShift) & DoorActionMask),
            targetBodyNumber: (int)((packed >> TargetBodyShift) & BodyNumberMask),
            alertBodyNumber: (int)((packed >> AlertBodyShift) & BodyNumberMask),
            alertKind: (Type05SleeperAlertKind)((packed >> AlertKindShift) & AlertKindMask));

        /// <summary>
        /// Formats dynamic possession HUD lines from the replicated word and live rebound key labels, allocating
        /// nothing in steady state. Returns the number of lines written.
        /// </summary>
        internal static int BuildHudTips(
            uint packedHud,
            string primaryKey,
            string secondaryKey,
            string specialKey,
            string freeLookKey,
            string leaveKey,
            string[] buffer,
            out int unaffordableMask)
        {
            unaffordableMask = 0;
            if (buffer == null || buffer.Length == 0)
                return 0;

            Type05PossessionHudState hud = UnpackHud(packedHud);
            int count = 0;

            // 1. [LMB] Catch / execute (or Slap / throw when lethal possession is off).
            PossessionHudLine primaryTip = hud.LethalAllowed ? CatchExecuteTip : SlapThrowTip;
            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, primaryTip.For(primaryKey), !hud.CanCatch);

            // 2. [RMB] Atomic body switching with live target number and doorway/cooldown feedback.
            string switchLine;
            bool switchDim;
            if (hud.ChassisRebooting || hud.SwitchBusy)
            {
                switchLine = SwitchBusyTip.For(secondaryKey);
                switchDim = true;
            }
            else if (hud.TargetBodyNumber <= 0)
            {
                switchLine = SwitchNoneTip.For(secondaryKey);
                switchDim = true;
            }
            else if (hud.DoorwayBlocked)
            {
                switchLine = SwitchDoorwayTip.For(secondaryKey);
                switchDim = true;
            }
            else if (hud.SwitchCooling)
            {
                switchLine = SwitchCoolingTip.For(secondaryKey);
                switchDim = true;
            }
            else
            {
                int n = Math.Min(hud.TargetBodyNumber, SwitchToBodyTips.Length - 1);
                switchLine = SwitchToBodyTips[n].For(secondaryKey);
                switchDim = false;
            }

            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, switchLine, switchDim);

            // 3. [E] Contextual plasma-torch door Weld / Cut, or Headlamp toggle away from doors.
            PossessionHudLine specialTip;
            bool specialDim;
            if (hud.DoorAction == Type05PossessionDoorAction.Weld)
            {
                specialTip = WeldDoorTip;
                specialDim = !hud.CanCatch;
            }
            else if (hud.DoorAction == Type05PossessionDoorAction.Cut)
            {
                specialTip = CutWeldTip;
                specialDim = !hud.CanCatch;
            }
            else
            {
                specialTip = hud.LampOn ? LampOffTip : LampOnTip;
                specialDim = !hud.CanCatch || hud.LampCooling;
            }

            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, specialTip.For(specialKey), specialDim);

            // 4. Optional live status line (rebooting chassis or active sleeper proximity/noise alert).
            if (hud.ChassisRebooting)
            {
                PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, ChassisRebootingLine, unaffordable: true);
            }
            else if (hud.AlertBodyNumber > 0 && hud.AlertBodyNumber < AlertNearbyLines.Length)
            {
                if (hud.AlertKind == Type05SleeperAlertKind.Nearby)
                    PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, AlertNearbyLines[hud.AlertBodyNumber], unaffordable: false);
                else if (hud.AlertKind == Type05SleeperAlertKind.Noise)
                    PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, AlertNoiseLines[hud.AlertBodyNumber], unaffordable: false);
            }

            // 5-7. Pursuit stride, Free-look and Leave monster.
            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, PursuitTip, hud.ChassisRebooting || hud.SwitchBusy);
            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, FreeLookTip.For(freeLookKey), unaffordable: false);
            PossessionMath.AppendHudLine(buffer, ref count, ref unaffordableMask, LeaveTip.For(leaveKey), unaffordable: false);
            return count;
        }
    }
}
