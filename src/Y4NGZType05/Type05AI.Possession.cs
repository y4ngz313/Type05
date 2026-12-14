using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Y4NGZMonsters.Shared.Possession;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    /// <summary>
    /// Type-05 under an Afterlife possession lease (Type05PossessionDriver). Server: stays strictly server-authoritative,
    /// wakes a held Dormant robot on takeover, suppresses autonomous director/senses/work/handover triggers while keeping
    /// depletion handover rescue, presentation, audio, blood, damage and CCTV ticking, converts sleeper proximity/noise
    /// triggers into live HUD alerts, drives state-driven walk/pursuit/head-look locomotion, admits [LMB] context catches
    /// with snapshotted allowLethal safety, executes atomic [RMB] body switches with RetireSpotClear doorway guarding, and
    /// runs [E] plasma-torch door weld/cut or headlamp toggle. Every peer: snaps the ghost camera on TransferGeneration
    /// increments and renders dynamic HUD lines from the server-written NetworkVariable.
    /// </summary>
    public sealed partial class Type05AI
    {
        private const string LampOnCue = "RT_sfx_t5_Thinking";
        private const double RetireProbeIntervalSeconds = 0.15;
        private const double DoorProbeIntervalSeconds = 0.15;
        private const float HeadLookVerticalStaleMetres = 0.8f;

        // Server-written packed HUD state (Type05PossessionRules.PackHud) for the controlling ghost's HUD.
        private readonly NetworkVariable<uint> _networkPossessionHud = new NetworkVariable<uint>(
            0u, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        // Server-side possession runtime state.
        private PossessionNavState _possessionNav;
        private PossessionCooldown _possessionSwitchCooldown;
        private PossessionCooldown _possessionLampCooldown;
        private bool _possessionAllowLethal;
        private bool _possessionNeedsAgentPlace;
        private double _possessionHoleWaitStart;
        private double _possessionNextPlaceAt;
        private bool _doorOpFromPossession;
        private int _possessionPinnedBody = Type05State.NoBody;
        private double _possessionManualSelectUntil = double.NegativeInfinity;
        private int _possessionTargetBody = Type05State.NoBody;
        private bool _possessionDoorwayBlocked;
        private double _possessionRetireProbeAt;
        private Type05PossessionDoorAction _possessionDoorAction;
        private Type05DoorGroup _possessionDoorGroup;
        private Vector3 _possessionDoorStand;
        private float _possessionDoorSide;
        private double _possessionDoorProbeAt;
        private Type05SleeperAlertState _sleeperAlert;

        // Local client camera snap tracking for TransferGeneration body switches.
        private bool _possessionCameraInit;
        private int _possessionCameraGen;

        /// <summary>Server: an Afterlife ghost drives this Type-05; autonomous director, senses, work and voluntary handovers stand down.</summary>
        internal bool IsAfterlifePossessed { get; private set; }

        /// <summary>Every peer: whether an Afterlife ghost may start possessing this Type-05 right now.</summary>
        internal bool CanBeAfterlifePossessed => Type05PossessionRules.CanPossess(
            IsSpawned,
            !isEnemyDead,
            ventAnimationFinished,
            this.IsStunned(),
            IsServer && _declined,
            State.Phase);

        /// <summary>Server: begins an Afterlife possession lease, waking a held Dormant Type-05 immediately.</summary>
        internal void BeginAfterlifePossession(float serverNow)
        {
            if (!IsServer || !IsSpawned)
                return;

            double clipNow = ServerNow;
            double ruleNow = RuleNow;
            IsAfterlifePossessed = true;
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionAllowLethal = false;
            _possessionNextPlaceAt = 0.0;
            _possessionSwitchCooldown.Clear();
            _possessionLampCooldown.Clear();
            _possessionPinnedBody = Type05State.NoBody;
            _possessionManualSelectUntil = double.NegativeInfinity;
            _possessionTargetBody = Type05State.NoBody;
            _possessionDoorwayBlocked = false;
            _possessionRetireProbeAt = 0.0;
            _possessionDoorAction = Type05PossessionDoorAction.None;
            _possessionDoorGroup = null;
            _possessionDoorProbeAt = 0.0;
            _sleeperAlert.Clear();
            _proximityDwell.Clear();
            _workHandoverAt = double.PositiveInfinity;
            EndAmbush("possession", ruleNow);
            _ambushHolding = false;
            if (_waitGroup != null)
                EndDoorWait("possession");

            Type05Phase phase = State.Phase;
            if (phase == Type05Phase.Dormant)
            {
                if (Type05Wake.WakeHeldForPossession(this))
                {
                    BeginWaking();
                    _step = MotionStep.Asleep;
                    _possessionNeedsAgentPlace = true;
                    _possessionHoleWaitStart = ruleNow;
                }
            }
            else if (phase == Type05Phase.Waking)
            {
                _possessionNeedsAgentPlace = agent != null && !agent.updatePosition;
                _possessionHoleWaitStart = ruleNow;
            }
            else
            {
                PrepareMind();
                if (_sensesSettings.LampRange <= 0f && Plugin.ModConfig != null)
                    _sensesSettings = Plugin.ModConfig.Senses;
                if (DoorBusy)
                {
                    CancelDoorOperation("possession");
                    EndDoorState(true, clipNow);
                }
                AbortStep(clipNow);
                CancelSense("possession", clipNow);
                if (State.SensePhase != Type05SensePhase.None)
                    WriteSense(Type05ClipPlan.EndSense(State));
                ClearLook();
                EnterIdle(clipNow);
                _possessionNeedsAgentPlace = agent != null && !agent.updatePosition;
                _possessionHoleWaitStart = ruleNow;
            }
            PublishPossessionHud(serverNow, clipNow, ruleNow);
        }

        /// <summary>
        /// Server: ends the Afterlife possession lease. An in-progress catch, door operation, wake, hurt or shutdown
        /// finishes cleanly under server authority; a free robot immediately returns to its autonomous work loop.
        /// </summary>
        internal void EndAfterlifePossession()
        {
            if (!IsServer || !IsAfterlifePossessed)
                return;

            IsAfterlifePossessed = false;
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionAllowLethal = false;
            _possessionNextPlaceAt = 0.0;
            _possessionPinnedBody = Type05State.NoBody;
            _possessionManualSelectUntil = double.NegativeInfinity;
            _possessionTargetBody = Type05State.NoBody;
            _possessionDoorAction = Type05PossessionDoorAction.None;
            _possessionDoorGroup = null;
            _sleeperAlert.Clear();
            _proximityDwell.Clear();
            if (IsSpawned)
                _networkPossessionHud.Value = 0u;

            if (!IsSpawned || isEnemyDead)
                return;

            Type05Phase phase = State.Phase;
            if (phase == Type05Phase.Attacking || DoorBusy || _handoverWake || _rebooting
                || phase == Type05Phase.Dormant
                || phase == Type05Phase.Waking
                || phase == Type05Phase.Hurt
                || phase == Type05Phase.Shutdown
                || phase == Type05Phase.Dying
                || phase == Type05Phase.Dead)
            {
                return;
            }

            double clipNow = ServerNow;
            StopAgent();
            ClearLook();
            EnterIdle(clipNow);
            if (_loop == null)
            {
                StartLoop(clipNow);
            }
            else if (this.IsStunned())
            {
                _step = MotionStep.Retry;
                _stepStart = RuleNow;
            }
            else
            {
                StartWork(clipNow);
            }
        }

        /// <summary>Every peer: resets local TransferGeneration camera-snap tracking when the client lease toggles.</summary>
        internal void OnAfterlifeClientLeaseChanged(bool active)
        {
            _possessionCameraInit = false;
            _possessionCameraGen = State.TransferGeneration;
        }

        // Every peer: despawn/destroy cleanup for possession state.
        private void OnNetworkDespawnPossession()
        {
            IsAfterlifePossessed = false;
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionDoorGroup = null;
            _sleeperAlert.Clear();
            _possessionCameraInit = false;
        }

        /// <summary>Every peer: snaps the ghost's 3rd-person camera cleanly on the frame TransferGeneration increments.</summary>
        internal bool TryGetAfterlifeCameraOverride(
            out float pivotX,
            out float pivotY,
            out float pivotZ,
            out float pivotHeightOffset,
            out float desiredDistance,
            out bool snapImmediate)
        {
            Type05State state = State;
            if (Type05PossessionRules.ShouldSnapCamera(state.TransferGeneration, ref _possessionCameraInit, ref _possessionCameraGen))
            {
                Vector3 transferPos = new Vector3(state.TransferX, state.TransferY, state.TransferZ);
                Vector3 pos = transform.position;
                Vector3 snapPos = (pos - transferPos).sqrMagnitude > 4f ? transferPos : pos;
                pivotX = snapPos.x;
                pivotY = snapPos.y;
                pivotZ = snapPos.z;
                pivotHeightOffset = Type05PossessionRules.CameraPivotHeightMetres;
                // 0 preserves the player's current scroll-wheel orbit zoom in AfterlifeGhostController.
                desiredDistance = 0f;
                snapImmediate = true;
                return true;
            }

            pivotX = 0f;
            pivotY = 0f;
            pivotZ = 0f;
            pivotHeightOffset = 0f;
            desiredDistance = 0f;
            snapImmediate = false;
            return false;
        }

        /// <summary>Every peer: formats live dynamic HUD tips from the server-replicated HUD state.</summary>
        internal int BuildAfterlifeHudTips(
            string primaryKey,
            string secondaryKey,
            string specialKey,
            string freeLookKey,
            string leaveKey,
            string[] buffer,
            out int unaffordableMask)
        {
            return Type05PossessionRules.BuildHudTips(
                _networkPossessionHud.Value,
                primaryKey,
                secondaryKey,
                specialKey,
                freeLookKey,
                leaveKey,
                buffer,
                out unaffordableMask);
        }

        // Server, from UpdateMotion while IsAfterlifePossessed: runs first-wake completion, active ghost-initiated door
        // operations, HoleWait NavMesh carve placement, sleeper alerts and walk-anchor sync without autonomous AI.
        private void StepPossessedMotion(double clipNow)
        {
            double ruleNow = RuleNow;
            if (_step == MotionStep.Asleep && State.Phase == Type05Phase.Waking && !_rebooting && !_handoverWake)
            {
                float wakeLength = Plugin.ClipLengths[(int)Type05Clip.Wake];
                if (Type05ClipPlan.WakeDone(State, clipNow, wakeLength))
                {
                    double wokeAt = State.ClipStartTime + wakeLength;
                    PrepareMind();
                    StartSenses();
                    EnterIdle(wokeAt);
                    _possessionNeedsAgentPlace = agent != null && !agent.updatePosition;
                    _possessionHoleWaitStart = ruleNow;
                }

                return;
            }

            if (DoorBusy)
            {
                DropNoises();
                StepPossessedDoorMotion(clipNow);
                UpdateWalkAnchor();
                return;
            }

            if (_possessionNeedsAgentPlace && agent != null && !agent.updatePosition
                && ruleNow >= _possessionNextPlaceAt
                && !Type05PossessionRules.IsMovementLocked(State.Phase, _handoverWake, DoorBusy, this.IsStunned(), waitingForNavMesh: false))
            {
                double waited = ruleNow - _possessionHoleWaitStart;
                if (NavMeshUnderRobot() || waited >= FirstWalkWaitSeconds)
                {
                    if (PlaceAgent((float)waited))
                        _possessionNeedsAgentPlace = false;
                    else
                        _possessionNextPlaceAt = ruleNow + Type05BodyTuning.NoStopRetrySeconds;
                }
            }

            DrainPossessedNoises(ruleNow, clipNow);
            PollSleeperProximityAlert(ruleNow, clipNow);
            RefreshSleeperAlert(ruleNow, clipNow);
            UpdateWalkAnchor();
        }

        // Server: drives Type-05's existing door-work motion steps while a ghost-initiated Weld or Cut is running.
        private void StepPossessedDoorMotion(double clipNow)
        {
            switch (_step)
            {
                case MotionStep.Glance:
                    if (clipNow >= _glanceEnd)
                        ContinueTurn(_glanceEnd);
                    break;
                case MotionStep.Turn:
                    UpdateTurn(clipNow);
                    break;
                case MotionStep.SmoothTurn:
                    UpdateSmoothTurn(clipNow);
                    break;
                case MotionStep.HoleWait:
                    if (NavMeshUnderRobot() || RuleNow - _stepStart >= FirstWalkWaitSeconds)
                        BeginWalk(clipNow);
                    break;
                case MotionStep.Walk:
                    UpdateWalk();
                    break;
                case MotionStep.Settle:
                    UpdateSettle(clipNow);
                    break;
                case MotionStep.Hold:
                    if (clipNow >= _holdEnd)
                        FinishWalk(clipNow);
                    break;
                case MotionStep.Door:
                    StepDoor(clipNow);
                    break;
            }
        }

        // Server: called at the end of a handover wake (voluntary [RMB] switch or depletion rescue) while possessed.
        private void ResumePossessedAfterHandover(double ruleNow, double clipNow)
        {
            ClearCarried();
            _hunt?.ClearHandle();
            _senses?.Outcome(Type05State.NoTarget, false, false);
            if (State.SensePhase != Type05SensePhase.None)
                WriteSense(Type05ClipPlan.EndSense(State));
            if (_senses != null)
            {
                if (_sensesSettings.LampRange <= 0f && Plugin.ModConfig != null)
                    _sensesSettings = Plugin.ModConfig.Senses;
                if (!State.HeadLampOn)
                {
                    bool lampOn = EvaluateAutoLamp(currentlyOn: true);
                    WriteSense(Type05ClipPlan.WithLamp(State, lampOn, _sensesSettings.LampRange, _sensesSettings.LampBeamWidth));
                }
            }

            EnterIdle(clipNow);
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionNeedsAgentPlace = agent != null && !agent.updatePosition;
            _possessionHoleWaitStart = ruleNow;
            _possessionNextPlaceAt = 0.0;
            _step = MotionStep.Asleep;
            RefreshSleeperAlert(ruleNow, clipNow);
        }

        // Server: called when a reboot wake finishes in UpdateDamage while possessed.
        private void ResumePossessedAfterReboot(double wokeAt)
        {
            PrepareMind();
            StartSenses();
            EnterIdle(wokeAt);
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionNeedsAgentPlace = agent != null && !agent.updatePosition;
            _possessionHoleWaitStart = RuleNow;
            _step = MotionStep.Asleep;
        }

        // Server: called when a hurt flinch or door operation finishes while possessed.
        private void ReturnPossessedIdle(double start)
        {
            StopAgent();
            EnterIdle(start);
            PossessionAgentSteering.Reset(ref _possessionNav);
            _step = MotionStep.Asleep;
        }

        /// <summary>Server, once per Afterlife possession tick with the ghost's input.</summary>
        internal void TickAfterlifePossession(
            float moveX,
            float moveY,
            float lookYaw,
            float lookPitch,
            int inputFlags,
            int auxAction,
            bool allowLethal,
            float serverNow,
            float dt)
        {
            if (!IsServer || !IsSpawned || !IsAfterlifePossessed || isEnemyDead)
                return;

            _possessionAllowLethal = allowLethal;
            double clipNow = ServerNow;
            double ruleNow = RuleNow;
            RefreshSleeperAlert(ruleNow, clipNow);

            _possessionTargetBody = Type05PossessionRules.SelectTargetBody(
                _ledger,
                clipNow,
                ruleNow,
                ToPoint(SightEye.position),
                lookYaw,
                lookPitch,
                auxAction,
                ref _possessionPinnedBody,
                ref _possessionManualSelectUntil);

            if (ruleNow >= _possessionRetireProbeAt)
            {
                _possessionRetireProbeAt = ruleNow + RetireProbeIntervalSeconds;
                _possessionDoorwayBlocked = _ledger != null && _ledger.Ready && !RetireSpotClear();
            }

            if (ruleNow >= _possessionDoorProbeAt)
            {
                _possessionDoorProbeAt = ruleNow + DoorProbeIntervalSeconds;
                ProbePossessedDoor(lookYaw);
            }

            bool actionFree = Type05PossessionRules.IsActionFree(
                State.Phase,
                FirstWakeDone,
                _handoverWake,
                CatchBusy,
                DoorBusy,
                this.IsStunned());

            bool consumed = false;
            if (ExternalPossessionInput.Has(inputFlags, ExternalPossessionInput.PrimaryAttack) && actionFree)
            {
                consumed = TryPossessedCatch(allowLethal, clipNow);
            }

            if (!consumed && ExternalPossessionInput.Has(inputFlags, ExternalPossessionInput.SecondaryAbility))
            {
                consumed = TryPossessedBodySwitch(actionFree, serverNow, ruleNow, clipNow);
            }

            if (!consumed && ExternalPossessionInput.Has(inputFlags, ExternalPossessionInput.SpecialAbility) && actionFree)
            {
                ProbePossessedDoor(lookYaw);
                if (_possessionDoorAction != Type05PossessionDoorAction.None
                    && _possessionDoorGroup != null
                    && !_possessionNeedsAgentPlace)
                {
                    StartPossessedDoorWork(clipNow);
                }
                else if (_possessionLampCooldown.IsReady(serverNow))
                {
                    TogglePossessedLamp(serverNow);
                }
            }

            bool movementLocked = Type05PossessionRules.IsMovementLocked(
                State.Phase,
                _handoverWake,
                DoorBusy,
                this.IsStunned(),
                _possessionNeedsAgentPlace);

            if (!movementLocked)
            {
                StepPossessedLocomotion(moveX, moveY, lookYaw, lookPitch, inputFlags, serverNow, clipNow, ruleNow, dt);
            }
            else if (!DoorBusy && !CatchBusy && !_handoverWake && !this.IsStunned()
                && (State.Phase == Type05Phase.Idle || State.Phase == Type05Phase.Walking))
            {
                UpdatePossessedHeadLook(lookYaw, lookPitch, ruleNow);
            }

            Type05Phase phase = State.Phase;
            if (!_handoverWake
                && phase != Type05Phase.Attacking
                && phase != Type05Phase.Shutdown
                && phase != Type05Phase.Dying
                && phase != Type05Phase.Dead)
            {
                PossessionAgentSteering.SyncPose(this, ref _possessionNav, serverNow);
            }

            PublishPossessionHud(serverNow, clipNow, ruleNow);
        }

        // Server: state-driven PoseAnimator locomotion (WASD walk, [Shift] pursuit stride, idle smooth turn, head-look).
        private void StepPossessedLocomotion(
            float moveX,
            float moveY,
            float lookYaw,
            float lookPitch,
            int inputFlags,
            float serverNow,
            double clipNow,
            double ruleNow,
            float dt)
        {
            if (PossessionMath.TryWorldMoveDirection(moveX, moveY, lookYaw, out float dirX, out float dirZ))
            {
                bool sprint = ExternalPossessionInput.Has(inputFlags, ExternalPossessionInput.Sprint);
                Type05Config config = Plugin.ModConfig;
                float walkSpeed = config != null ? config.WalkSpeed.Value : 2.5f;
                float huntSpeed = config != null ? config.HuntSpeed.Value : Type05HuntTuning.DefaultHuntSpeed;
                float targetSpeed = Type05PossessionRules.ResolveMoveGait(sprint, walkSpeed, huntSpeed, out Type05Clip desiredClip);

                if (agent != null)
                {
                    agent.speed = targetSpeed;
                    agent.acceleration = Type05BodyTuning.Metres(Type05BodyTuning.AccelerationUnits);
                    agent.angularSpeed = Type05BodyTuning.PathTurnRate;
                    agent.updateRotation = true;
                }

                PossessionAgentSteering.Steer(this, ref _possessionNav, new Vector3(dirX, 0f, dirZ), serverNow);

                Type05State state = State;
                if (state.Phase != Type05Phase.Walking || state.Clip != (int)desiredClip)
                {
                    ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
                    float stride = Plugin.WalkStrides[(int)desiredClip];
                    float rate = stride > 0.05f ? Planar(agent != null ? agent.velocity : Vector3.zero) * Time.timeScale / stride : 0f;
                    WritePhase(Type05ClipPlan.BeginWalking(state, clipNow, desiredClip, fromClip, fromTime, 0f, rate));
                    _lastAnchorWrite = ruleNow;
                }
            }
            else
            {
                float decel = Type05BodyTuning.Metres(Type05BodyTuning.AccelerationUnits);
                PossessionAgentSteering.Stop(this, ref _possessionNav, decel, dt);
                if (agent != null)
                {
                    agent.speed = 0f;
                    agent.updateRotation = false;
                }

                float currentYaw = transform.eulerAngles.y;
                float nextYaw = Type05PossessionRules.StepIdleYaw(currentYaw, lookYaw, dt);
                if (nextYaw != currentYaw)
                    transform.rotation = Quaternion.Euler(0f, nextYaw, 0f);

                if (State.Phase == Type05Phase.Walking
                    && Planar(agent != null ? agent.velocity : Vector3.zero) <= Type05PossessionRules.StopIdleSpeedThreshold)
                {
                    EnterIdle(clipNow);
                    ForceTransformSend();
                }
            }

            UpdatePossessedHeadLook(lookYaw, lookPitch, ruleNow);
        }

        // Server: feeds ghost look yaw/pitch into Type05State.Look so bone_head and the volumetric headlamp sweep smoothly.
        private void UpdatePossessedHeadLook(float lookYaw, float lookPitch, double ruleNow)
        {
            if (ruleNow - _lastLookWrite < Type05BodyTuning.LookWriteMinSeconds)
                return;

            Type05State state = State;
            if (!Type05HeadLook.ClipAllowsLook((Type05Clip)state.Clip))
                return;

            float yawDiff = Mathf.DeltaAngle(transform.eulerAngles.y, lookYaw);
            if (!Type05HeadLook.TargetAllowed(yawDiff))
            {
                if (state.HasLookTarget)
                {
                    ClearLook();
                    _lastLookWrite = ruleNow;
                }

                return;
            }

            Type05PossessionRules.LookDirection(lookYaw, lookPitch, out float dx, out float dy, out float dz);
            Vector3 eyePos = SightEye.position;
            Vector3 target = eyePos + new Vector3(dx, dy, dz) * Type05BodyTuning.LookWriteReach;
            bool stale = !state.HasLookTarget
                || Type05HeadLook.WriteStale(ToPoint(eyePos), new Type05Point(state.LookX, state.LookY, state.LookZ), ToPoint(target))
                || Math.Abs(state.LookY - target.y) > HeadLookVerticalStaleMetres;
            if (!stale)
                return;

            WriteLook(Type05ClipPlan.WithLook(state, true, target.x, target.y, target.z));
            _lastLookWrite = ruleNow;
        }

        // Server: [RMB] atomic TryHandover into the aimed/selected dormant body, enforcing RetireSpotClear without spending cooldown.
        private bool TryPossessedBodySwitch(bool actionFree, float serverNow, double ruleNow, double clipNow)
        {
            if (_ledger == null || !_ledger.Ready)
                return false;

            bool roundOpen = Type05Wake.RoundActive && !Type05Wake.Rules.Closed;
            bool retireClear = RetireSpotClear();
            _possessionDoorwayBlocked = !retireClear;
            _possessionRetireProbeAt = ruleNow + RetireProbeIntervalSeconds;

            Type05PossessionSwitchStatus status = Type05PossessionRules.EvaluateSwitchStatus(
                actionFree,
                roundOpen,
                _possessionTargetBody,
                retireClear,
                _possessionSwitchCooldown.IsReady(serverNow));
            if (status != Type05PossessionSwitchStatus.Ready)
                return false;

            int target = _possessionTargetBody;
            if (!TryHandover(Type05HandoverKind.Proximity, target, ruleNow, clipNow))
                return false;

            _possessionSwitchCooldown.Start(serverNow, Type05PossessionRules.HandoverCooldownSeconds);
            PossessionAgentSteering.Reset(ref _possessionNav);
            _possessionNeedsAgentPlace = true;
            _possessionHoleWaitStart = ruleNow;
            _possessionPinnedBody = Type05State.NoBody;
            _possessionManualSelectUntil = double.NegativeInfinity;
            if (_sleeperAlert.BodyIndex == target)
                _sleeperAlert.Clear();
            return true;
        }

        // Server: [LMB] context catch / throw / execute (or slap at mid-melee reach) against the nearest front-arc living victim.
        private bool TryPossessedCatch(bool allowLethal, double clipNow)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null || round.allPlayerScripts == null || Plugin.CatchTimelines == null)
                return false;

            Vector3 robotPos = transform.position;
            Type05Point robotPoint = ToPoint(robotPos);
            Vector3 forward = transform.forward;
            Vector3 eyePos = SightEye.position;
            int wallMask = round.collidersAndRoomMaskAndDefault;

            int bestSlot = Type05State.NoTarget;
            PlayerControllerB bestVictim = null;
            Type05PossessionCatchTier bestTier = Type05PossessionCatchTier.None;
            float bestDistance = float.PositiveInfinity;

            PlayerControllerB[] players = round.allPlayerScripts;
            for (int slot = 0; slot < players.Length; slot++)
            {
                PlayerControllerB player = players[slot];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead
                    || VictimRpc.IsHostDummy(player)
                    || !NetworkManager.ConnectedClients.ContainsKey(player.actualClientId)
                    || player.inAnimationWithEnemy != null || player.inSpecialInteractAnimation
                    || CatchSpared(slot, player.actualClientId))
                {
                    continue;
                }

                Vector3 feet = player.transform.position;
                Vector3 to = feet - robotPos;
                if (!PossessionMath.InFrontArc(forward.x, forward.z, to.x, to.z, Type05PossessionRules.CatchFrontHalfAngleDegrees))
                    continue;

                float distance = Vector3.Distance(robotPos, feet);
                if (distance > Type05PossessionRules.SlapTriggerReachMetres || distance >= bestDistance)
                    continue;

                bool underCover = UnderCover(player, feet, out _);
                Type05PossessionCatchTier tier = Type05PossessionRules.ClassifyCatchTier(robotPoint, ToPoint(feet), underCover);
                if (tier == Type05PossessionCatchTier.None)
                    continue;

                if (tier == Type05PossessionCatchTier.LowGrab)
                {
                    if (_world == null || !Type05LowGrabRules.LineClear(_world, robotPoint, ToPoint(feet)))
                        continue;
                }
                else
                {
                    Vector3 eyes = player.gameplayCamera != null ? player.gameplayCamera.transform.position : feet + Vector3.up * 1.5f;
                    Vector3 centre = 0.5f * (feet + eyes);
                    if (Physics.Linecast(eyePos, centre, wallMask, QueryTriggerInteraction.Ignore))
                        continue;
                }

                bestSlot = slot;
                bestVictim = player;
                bestTier = tier;
                bestDistance = distance;
            }

            if (bestVictim == null)
                return false;

            return TryAdmitPossessedCatch(bestSlot, bestVictim, bestTier, bestDistance, allowLethal, clipNow);
        }

        // Server: finds the nearest actionable facility door ahead of the robot for [E] Weld or Cut.
        private void ProbePossessedDoor(float lookYaw)
        {
            _possessionDoorAction = Type05PossessionDoorAction.None;
            _possessionDoorGroup = null;
            Type05Config config = Plugin.ModConfig;
            if (!FirstWakeDone || _doorPath == null || config == null || !config.DoorInteraction.Value || !Type05DoorMap.EnsureBuilt())
                return;

            bool sealingOn = config.DoorSealing.Value;
            Vector3 robotPos = transform.position;
            Type05PossessionRules.LookDirection(lookYaw, 0f, out float lookX, out _, out float lookZ);

            Type05DoorGroup bestGroup = null;
            Type05PossessionDoorAction bestAction = Type05PossessionDoorAction.None;
            Vector3 bestStand = default;
            float bestSide = 1f;
            float bestDistance = float.PositiveInfinity;

            int count = Type05DoorMap.Count;
            for (int i = 0; i < count; i++)
            {
                Type05DoorGroup group = Type05DoorMap.Group(i);
                if (group == null || !group.HasGeometry || !group.Spawned || !group.LeafPresent)
                    continue;

                Type05PossessionDoorAction action = Type05PossessionRules.ClassifyDoorAction(
                    doorInteractionEnabled: true,
                    doorSealingEnabled: sealingOn,
                    locked: group.Locked,
                    welded: group.Welded,
                    held: group.Held,
                    sealing: group.Sealing);
                if (action == Type05PossessionDoorAction.None)
                    continue;

                Vector3 offset = group.Centre - robotPos;
                if (Mathf.Abs(offset.y) > Type05PossessionRules.DoorInteractMaxVerticalMetres)
                    continue;

                float distance = offset.magnitude;
                if (distance > Type05PossessionRules.DoorInteractMaxDistanceMetres || distance >= bestDistance)
                    continue;

                if (distance > Type05PossessionRules.DoorInteractCloseOverrideMetres
                    && !PossessionMath.InFrontArc(lookX, lookZ, offset.x, offset.z, Type05PossessionRules.DoorInteractHalfAngleDegrees))
                {
                    continue;
                }

                float side = group.Depth(robotPos) >= 0f ? 1f : -1f;
                if (CutStand(group, side, robotPos.y, out Vector3 stand) != null)
                    continue;

                bestGroup = group;
                bestAction = action;
                bestStand = stand;
                bestSide = side;
                bestDistance = distance;
            }

            _possessionDoorAction = bestAction;
            _possessionDoorGroup = bestGroup;
            _possessionDoorStand = bestStand;
            _possessionDoorSide = bestSide;
        }

        // Server: starts Type-05's authentic plasma-torch Weld or Cut on the probed facility door.
        private void StartPossessedDoorWork(double clipNow)
        {
            Type05DoorGroup group = _possessionDoorGroup;
            Type05PossessionDoorAction action = _possessionDoorAction;
            if (group == null || action == Type05PossessionDoorAction.None)
                return;

            Type05DoorMode mode = action == Type05PossessionDoorAction.Weld ? Type05DoorMode.Seal : Type05DoorMode.Cut;
            Type05DoorCause cause = mode == Type05DoorMode.Seal
                ? Type05DoorCause.Room
                : group.Welded ? Type05DoorCause.WeldedRoute : Type05DoorCause.LockedRoute;
            PossessionAgentSteering.Reset(ref _possessionNav);
            ClearLook();
            BeginDoorWork(mode, cause, group, _possessionDoorStand, _possessionDoorSide, clipNow);
            _doorOpFromPossession = true;
            DoorContinue(clipNow);
        }

        // Server: toggles Type-05's volumetric headlamp on/off with an authentic robotic audio cue.
        private void TogglePossessedLamp(float serverNow)
        {
            if (_sensesSettings.LampRange <= 0f && Plugin.ModConfig != null)
                _sensesSettings = Plugin.ModConfig.Senses;

            bool nextLamp = !State.HeadLampOn;
            WriteSense(Type05ClipPlan.WithLamp(State, nextLamp, _sensesSettings.LampRange, _sensesSettings.LampBeamWidth));
            PlayCueHost(nextLamp ? LampOnCue : LookingCue, volume: 0.7f, group: Type05CueGroup.Personality);
            _possessionLampCooldown.Start(serverNow, Type05PossessionRules.LampToggleCooldownSeconds);
        }

        // Server: drains queued noises while possessed and turns dormant-body hearings into live sleeper alerts.
        private void DrainPossessedNoises(double ruleNow, double clipNow)
        {
            if (_hearing == null || StartOfRound.Instance == null)
                return;

            while (_hearing.TryDequeue(out Type05Noise noise))
            {
                if (SleepersSense && CheckSleeperNoiseAlert(noise, clipNow, out int body))
                    RecordSleeperAlert(body, Type05SleeperAlertKind.Noise, ruleNow);
            }
        }

        internal void RecordSleeperAlert(int body, Type05SleeperAlertKind kind, double ruleNow)
        {
            if (body < 0 || _ledger == null || !_ledger.Ready || body == _ledger.Current)
                return;

            _sleeperAlert.Trigger(body, kind, ruleNow);
        }

        private void RefreshSleeperAlert(double ruleNow, double clipNow)
        {
            int activeBody = _ledger != null && _ledger.Ready ? _ledger.Current : State.BodyIndex;
            bool eligible = _ledger != null && _ledger.Ready && _sleeperAlert.BodyIndex >= 0
                && _ledger.Eligible(_sleeperAlert.BodyIndex, clipNow);
            _sleeperAlert.Refresh(ruleNow, activeBody, eligible);
        }

        private void PublishPossessionHud(float serverNow, double clipNow, double ruleNow)
        {
            Type05State state = State;
            bool actionFree = Type05PossessionRules.IsActionFree(
                state.Phase,
                FirstWakeDone,
                _handoverWake,
                CatchBusy,
                DoorBusy,
                this.IsStunned());
            bool roundOpen = Type05Wake.RoundActive && !Type05Wake.Rules.Closed;
            bool rebooting = state.Phase == Type05Phase.Shutdown || state.Phase == Type05Phase.Waking;
            int targetNumber = _ledger != null && _ledger.Ready && _possessionTargetBody >= 0 && _ledger.Eligible(_possessionTargetBody, clipNow)
                ? Type05PossessionRules.BodyDisplayNumber(_possessionTargetBody)
                : 0;
            int alertNumber = _sleeperAlert.Kind != Type05SleeperAlertKind.None
                ? Type05PossessionRules.BodyDisplayNumber(_sleeperAlert.BodyIndex)
                : 0;

            Type05PossessionHudState hud = new Type05PossessionHudState(
                canCatch: actionFree,
                lethalAllowed: _possessionAllowLethal,
                switchBusy: !actionFree || !roundOpen,
                switchCooling: !_possessionSwitchCooldown.IsReady(serverNow),
                doorwayBlocked: _possessionDoorwayBlocked,
                lampOn: state.HeadLampOn,
                lampCooling: !_possessionLampCooldown.IsReady(serverNow),
                chassisRebooting: rebooting,
                doorAction: _possessionDoorAction,
                targetBodyNumber: targetNumber,
                alertBodyNumber: alertNumber,
                alertKind: alertNumber > 0 ? _sleeperAlert.Kind : Type05SleeperAlertKind.None);

            uint packed = Type05PossessionRules.PackHud(hud);
            if (_networkPossessionHud.Value != packed)
                _networkPossessionHud.Value = packed;
        }
    }
}
