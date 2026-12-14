using System;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Y4NGZMonsters.Shared.Possession;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Admission's probes over the victim's feet, in metres: a ceiling between LowProbeBottom and LowProbeTop makes the
        // throw low. A standing throw's room is a standing body StandingProbeAhead in front of the robot, raised
        // StandingProbeRise, clear of the level, and no cover between CoverProbeBottom and CoverProbeTop; with
        // ContextualAttacks a standing throw without it turns low, and the pickup refuses one without it.
        private const float LowProbeBottom = 0.1016f;
        private const float LowProbeTop = 2.2f;
        private const float StandingProbeAhead = 0.8128f;
        private const float StandingProbeRise = 0.1016f;
        private const float CoverProbeBottom = 0.9144f;
        private const float CoverProbeTop = 2.4384f;

        // Below this squared flat distance the victim stands on the robot's spot and the robot keeps its yaw.
        private const float MinCatchDirection = 1e-6f;

        // The slots a survivor or spare record holds when the round has no player list.
        private const int VanillaPlayerSlots = 4;

        // Host: every robot's survivors this session, per slot; made at the first one, cleared by the round reset.
        private static Type05CatchHistory _catchHistory;
        // Host: every robot's spared players this session, per slot; made at the first one, cleared by the round reset.
        private static Type05CatchSpares _catchSpares;

        // Every machine, from the spawn: the hand a held victim hangs from, this robot's victim hold and its body box.
        private Transform _grabSocket;
        private Type05VictimHold _victimHold;
        private BoxCollider _collisionBox;

        // Host only: the live catch, from its admission until it finishes, its recovery ends or it aborts. The serial is
        // the robot's last, which only rises; slot, client and stage are the state's.
        private bool _catchLive;
        private int _catchSerial;
        private int _catchSlot = Type05State.NoTarget;
        private ulong _catchClientId;
        private Type05CatchStage _catchStage;
        private Type05CatchAction _catchAction;
        // The catch is a low grab's: its pickup measures the low reach.
        private bool _catchLow;
        private Type05CatchCursor _catchCursor;
        // The catch's config, read once at its start.
        private int _catchThrowDamage;
        private int _catchSlapDamage;
        private float _catchThrowSlowSeconds;
        private float _catchSlapSlowSeconds;
        private float _catchThrowDistance;
        private float _catchThrowSpeed;
        private float _catchThrowLift;
        private float _catchTurnSpeed;
        private bool _catchDamageSent;
        private bool _catchKillSent;
        // Snapshotted at catch admission so a mid-catch release never turns a non-lethal possessed catch lethal.
        private bool _catchLethalAllowed = true;
        // The launch on the clip clock, and the landing the victim reported, on the host's clip clock.
        private double _catchLaunchTime;
        private bool _catchLanded;
        private double _catchLandedAt;
        // The victim's feet when the record last checked them: a lost victim is searched for there.
        private Vector3 _catchFeet;
        // The robot's root where the catch was admitted: the pickup measures its reach from there, and every attacking
        // frame pins the root there. The attack's pins, counted with their largest drift.
        private Vector3 _catchRoot;
        private int _catchPins;
        private float _catchPinMax;
        // The hold, measured at the pickup: the victim's head height over their root and the floor they stood on.
        private float _catchHeadHeight;
        private float _catchFloor;
        // The held turn: the heading search, the robot's unwrapped yaw and each searched heading's lane.
        private Type05ThrowPlan _throwPlan;
        private float _catchYaw;
        private readonly Type05ThrowLane[] _headingLanes = new Type05ThrowLane[Type05CatchTuning.HeadingCount];
        // The robot's pose this frame, about which every held root of the frame turns.
        private Vector3 _heldRobot;
        private float _heldRobotYaw;
        private Vector3 _heldSocketOffset;
        // The last refusal logged in this approach.
        private string _catchRefusal;
        // A failed pickup's reason, null when none refuses: its victim is refused until they move away from their feet
        // at the failure or the robot moves away from its root there, and a new victim or the hunt's end forgets it.
        private string _pickupFailure;
        private int _pickupFailureSlot;
        private ulong _pickupFailureClientId;
        private Vector3 _pickupFailureFeet;
        private Vector3 _pickupFailureRoot;

        // Host: a catch holds the robot, attacking or owning its thrown victim's recovery; admission refuses while it does.
        private bool CatchHolds => _catchLive || State.Phase == Type05Phase.Attacking;

        /// <summary>Host: a catch holds the robot, or the low grab owns its hunt.</summary>
        internal bool CatchBusy => CatchHolds || LowGrabActive;

        /// <summary>Host: the round reset forgets every survivor and every spare; a session start also drops their size.</summary>
        internal static void ResetCatchHistory(bool sessionStart)
        {
            if (sessionStart)
            {
                _catchHistory = null;
                _catchSpares = null;
            }
            else
            {
                _catchHistory?.Clear();
                _catchSpares?.Clear();
            }
        }

        /// <summary>Host: the player in slot, by client, lived through an execution less than SpareSeconds ago.</summary>
        internal static bool CatchSpared(int slot, ulong clientId) => _catchSpares != null && _catchSpares.Spared(slot, clientId, RuleNow);

        // Host: the player in slot is a target for the senses: targetable to vanilla and not spared.
        private bool CatchTargetable(int slot, PlayerControllerB player) =>
            Type05CatchRules.Targetable(PlayerIsTargetable(player), CatchSpared(slot, player.actualClientId));

        /// <summary>The victim's machine reports the catch's serial Refused, Cancelled, Landed or KillRefused.</summary>
        internal void SendCatchStatus(int serial, Type05CatchStatus status)
        {
            if (IsSpawned)
                CatchStatusServerRpc(serial, (byte)status);
        }

        /// <summary>
        /// Vanilla frees a player from an enemy this way (a teleport, the enemy's kill or destroy), and so may another mod.
        /// On the host the catch aborts first, as a teleport when one is moving its victim; then this machine's own held
        /// victim lets go and reports it.
        /// </summary>
        public override void CancelSpecialAnimationWithPlayer()
        {
            if (IsServer && IsSpawned)
                AbortCatch(Type05VictimHold.Teleporting(VictimRpc.FromSlot(_catchSlot)) ? "teleport" : "cancel", true);
            if (_victimHold != null)
                _victimHold.CancelLocal();
            base.CancelSpecialAnimationWithPlayer();
        }

        // Every machine: the socket and the hold, bound before the hold's first frame.
        private void OnNetworkSpawnCatch()
        {
            _grabSocket = PrefabPrep.FindChildRecursive(transform, Plugin.GrabSocketName);
            Transform collision = transform.Find("Collision");
            _collisionBox = collision != null ? collision.GetComponent<BoxCollider>() : null;
            _victimHold = GetComponent<Type05VictimHold>();
            if (_victimHold != null)
                _victimHold.Bind(this, _grabSocket);
        }

        // The despawn or a destroy: a live catch ends with no state write and no message, and this machine's hold lets go.
        private void ReleaseCatchHere(string reason)
        {
            if (_catchLive)
            {
                LogCatchAbort(reason);
                CloseCatch(reason, false);
            }

            if (_victimHold != null)
                _victimHold.Release(reason);
        }

        // Host, at a hunt tick with the hunted player visible in reach: AdmitCatch with the hunt's ready reach.
        private void TryAdmitCatch(bool visible, float distance, double clipNow) =>
            AdmitCatch(visible, Type05HuntMind.InReach(true, distance), false, distance, clipNow);

        // Host: a catch of the hunted player, sensed (seen, or for a low grab behind its clear low reach line) and in reach,
        // starts, or a refusal is logged when its reason changes; a failed pickup still refusing the victim gives its own
        // reason. A start drops the robot's step and the hunt, faces the victim and sends the pose, picks the attack (an
        // execution for a candidate not under cover; a low grab's is always the low throw, with no draw) and starts its
        // clip with the catch Reserved in one write.
        private void AdmitCatch(bool sensed, bool inReach, bool lowGrab, float distance, double clipNow)
        {
            int slot = _hunt.Slot;
            ulong clientId = _hunt.ClientId;
            PlayerControllerB victim = VictimRpc.FromSlot(slot);
            bool identity = victim != null && victim.actualClientId == clientId && NetworkManager.ConnectedClients.ContainsKey(clientId)
                && !VictimRpc.IsHostDummy(victim);
            string retry = PickupRetry(slot, clientId, victim);
            string refusal = Type05CatchRules.AdmitRefusal(CatchHolds, Plugin.CatchTimelines != null, identity, identity && victim.isPlayerDead,
                identity && victim.isPlayerControlled, identity && (victim.inAnimationWithEnemy != null || victim.inSpecialInteractAnimation),
                identity && CatchSpared(slot, clientId), sensed, inReach) ?? retry;
            if (refusal != null)
            {
                if (refusal != _catchRefusal)
                {
                    _catchRefusal = refusal;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] catch refused robot {NetworkObjectId} slot {slot} actual {clientId} reason {refusal} distance {distance:F2}"));
                }

                return;
            }

            _catchRefusal = null;
            AbortStep(clipNow);
            CancelSense("catch", clipNow);
            Vector3 robot = transform.position;
            Vector3 feet = victim.transform.position;
            Vector3 flat = feet - robot;
            flat.y = 0f;
            if (flat.sqrMagnitude > MinCatchDirection)
            {
                flat.Normalize();
                transform.rotation = Quaternion.Euler(0f, Type05CatchRules.DirectionYaw(flat.x, flat.z), 0f);
            }
            else
                flat = transform.forward;
            ForceTransformSend();

            _catchSerial++;
            Type05Config config = Plugin.ModConfig;
            _catchThrowDamage = config.ThrowDamage.Value;
            _catchSlapDamage = config.SlapDamage.Value;
            _catchThrowSlowSeconds = config.ThrowSlowSeconds.Value;
            _catchSlapSlowSeconds = config.SlapSlowSeconds.Value;
            _catchThrowDistance = config.ThrowDistance.Value;
            _catchThrowSpeed = config.ThrowSpeed.Value;
            _catchThrowLift = config.ThrowLift.Value;
            _catchTurnSpeed = config.ThrowTurnSpeed.Value;
            bool fatal = config.FatalAttacks.Value;
            bool firstGrab = config.KillOnFirstGrab.Value;
            bool afterThrow = config.ExecutionAfterThrow.Value;
            int threshold = config.ExecutionHealthPercent.Value;

            Transform victimCamera = victim.gameplayCamera != null ? victim.gameplayCamera.transform : victim.transform;
            Vector3 toRobot = SightEye.position - victimCamera.position;
            float yawDifference = Type05CatchRules.YawDifference(Type05CatchRules.DirectionYaw(toRobot.x, toRobot.z), victimCamera.eulerAngles.y);
            bool underCover = UnderCover(victim, feet, out bool overhead);
            bool low = victim.isCrouching || overhead;
            bool blocked = StandingRoomBlocked(victim, robot, flat);
            bool survived = _catchHistory != null && _catchHistory.Survived(slot, clientId);
            bool execute = !lowGrab && Type05CatchRules.ExecutionCandidate(fatal, firstGrab, afterThrow, survived, victim.health, threshold);
            _catchAction = lowGrab ? Type05CatchAction.LowThrow
                : Type05CatchRules.Select(yawDifference, low, underCover, execute, config.ContextualAttacks.Value, blocked, _random);
            _catchLow = lowGrab;
            _catchCursor.Begin(Plugin.CatchTimelines[(int)_catchAction]);

            _catchLive = true;
            _catchSlot = slot;
            _catchClientId = clientId;
            _catchStage = Type05CatchStage.Reserved;
            _catchDamageSent = false;
            _catchKillSent = false;
            _catchLethalAllowed = true;
            _catchLaunchTime = 0.0;
            _catchLanded = false;
            _catchLandedAt = 0.0;
            _catchFeet = feet;
            _catchRoot = robot;
            Type05State state = State;
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.WithCatch(Type05ClipPlan.BeginAttacking(state, clipNow, Type05CatchRules.Clip(_catchAction), fromClip, fromTime),
                _catchSerial, slot, clientId, Type05CatchStage.Reserved));

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch start robot {NetworkObjectId} serial {_catchSerial} slot {slot} actual {clientId} action {_catchAction} distance {distance:F2} yawDiff {yawDifference:F1} low {Flag(low)} blocked {Flag(blocked)} execute {(execute ? 1 : 0)} survived {(survived ? 1 : 0)} health {victim.health} threshold {threshold} firstGrab {(firstGrab ? 1 : 0)} fatal {(fatal ? 1 : 0)} cover {(underCover ? 1 : 0)}"));
            Vector3 box = _collisionBox != null ? Vector3.Scale(_collisionBox.size, _collisionBox.transform.lossyScale) : Vector3.zero;
            CharacterController controller = victim.thisController;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch geometry robot {NetworkObjectId} serial {_catchSerial} agentRadius {agent.radius:F3} box {box.x:F3}x{box.z:F3} playerRadius {controller.radius:F2} playerHeight {controller.height:F2} skin {controller.skinWidth:F2} pushForce {enemyType.pushPlayerForce:F2} pushDistance {enemyType.pushPlayerDistance:F2} agentVelocity {agent.velocity.magnitude:F2} hasPath {(agent.hasPath ? 1 : 0)} stopped {(agent.isOnNavMesh && agent.isStopped ? 1 : 0)} nextOffset {Vector3.Distance(agent.nextPosition, robot):F3}"));
        }

        // Host, from [LMB] while possessed: admits a context catch, low grab or slap against a verified front-arc
        // living victim, snapshotting allowLethal so a mid-catch [Q] release never turns a non-lethal hit lethal.
        private bool TryAdmitPossessedCatch(int slot, PlayerControllerB victim, Type05PossessionCatchTier tier, float distance,
            bool allowLethal, double clipNow)
        {
            if (victim == null || tier == Type05PossessionCatchTier.None)
                return false;

            ulong clientId = victim.actualClientId;
            bool identity = victim.actualClientId == clientId && NetworkManager.ConnectedClients.ContainsKey(clientId)
                && !VictimRpc.IsHostDummy(victim);
            string retry = PickupRetry(slot, clientId, victim);
            string refusal = Type05CatchRules.AdmitRefusal(CatchHolds, Plugin.CatchTimelines != null, identity, identity && victim.isPlayerDead,
                identity && victim.isPlayerControlled, identity && (victim.inAnimationWithEnemy != null || victim.inSpecialInteractAnimation),
                identity && CatchSpared(slot, clientId), sensed: true, inReach: true) ?? retry;
            if (refusal != null)
            {
                if (refusal != _catchRefusal)
                {
                    _catchRefusal = refusal;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] possessed catch refused robot {NetworkObjectId} slot {slot} actual {clientId} reason {refusal} distance {distance:F2}"));
                }

                return false;
            }

            _catchRefusal = null;
            PossessionAgentSteering.Reset(ref _possessionNav);
            StopAgent();
            ClearLook();
            Vector3 robot = transform.position;
            Vector3 feet = victim.transform.position;
            Vector3 flat = feet - robot;
            flat.y = 0f;
            if (flat.sqrMagnitude > MinCatchDirection)
            {
                flat.Normalize();
                transform.rotation = Quaternion.Euler(0f, Type05CatchRules.DirectionYaw(flat.x, flat.z), 0f);
            }
            else
                flat = transform.forward;
            ForceTransformSend();

            _catchSerial++;
            Type05Config config = Plugin.ModConfig;
            _catchThrowDamage = config.ThrowDamage.Value;
            _catchSlapDamage = config.SlapDamage.Value;
            _catchThrowSlowSeconds = config.ThrowSlowSeconds.Value;
            _catchSlapSlowSeconds = config.SlapSlowSeconds.Value;
            _catchThrowDistance = config.ThrowDistance.Value;
            _catchThrowSpeed = config.ThrowSpeed.Value;
            _catchThrowLift = config.ThrowLift.Value;
            _catchTurnSpeed = config.ThrowTurnSpeed.Value;
            bool fatal = config.FatalAttacks.Value;
            bool firstGrab = config.KillOnFirstGrab.Value;
            bool afterThrow = config.ExecutionAfterThrow.Value;
            int threshold = config.ExecutionHealthPercent.Value;

            Transform victimCamera = victim.gameplayCamera != null ? victim.gameplayCamera.transform : victim.transform;
            Vector3 toRobot = SightEye.position - victimCamera.position;
            float yawDifference = Type05CatchRules.YawDifference(Type05CatchRules.DirectionYaw(toRobot.x, toRobot.z), victimCamera.eulerAngles.y);
            bool underCover = UnderCover(victim, feet, out bool overhead);
            bool low = victim.isCrouching || overhead;
            bool blocked = StandingRoomBlocked(victim, robot, flat);
            bool survived = _catchHistory != null && _catchHistory.Survived(slot, clientId);
            bool executeCandidate = Type05CatchRules.ExecutionCandidate(fatal, firstGrab, afterThrow, survived, victim.health, threshold);
            _catchAction = Type05PossessionRules.SelectPossessedCatchAction(
                tier, yawDifference, low, underCover, allowLethal, executeCandidate, config.ContextualAttacks.Value, blocked, _random);
            _catchLow = tier == Type05PossessionCatchTier.LowGrab;
            _catchLethalAllowed = allowLethal;
            _catchCursor.Begin(Plugin.CatchTimelines[(int)_catchAction]);

            _catchLive = true;
            _catchSlot = slot;
            _catchClientId = clientId;
            _catchStage = Type05CatchStage.Reserved;
            _catchDamageSent = false;
            _catchKillSent = false;
            _catchLaunchTime = 0.0;
            _catchLanded = false;
            _catchLandedAt = 0.0;
            _catchFeet = feet;
            _catchRoot = robot;
            Type05State state = State;
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.WithCatch(Type05ClipPlan.BeginAttacking(state, clipNow, Type05CatchRules.Clip(_catchAction), fromClip, fromTime),
                _catchSerial, slot, clientId, Type05CatchStage.Reserved));

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] possessed catch start robot {NetworkObjectId} serial {_catchSerial} slot {slot} actual {clientId} tier {tier} action {_catchAction} distance {distance:F2} lethal {Flag(allowLethal)}"));
            return true;
        }

        // A failed pickup's reason while it still refuses this victim, else null; another victim, or the victim or the
        // robot moving away from where it failed, forgets the failure.
        private string PickupRetry(int slot, ulong clientId, PlayerControllerB victim)
        {
            if (_pickupFailure != null && (slot != _pickupFailureSlot || clientId != _pickupFailureClientId
                || (victim != null && !Type05CatchRules.PickupRetryHeld(Vector3.Distance(victim.transform.position, _pickupFailureFeet),
                    Vector3.Distance(transform.position, _pickupFailureRoot)))))
                _pickupFailure = null;
            return _pickupFailure;
        }

        // The victim at feet is under cover: a ceiling between LowProbeBottom and LowProbeTop over their feet (overhead), or
        // they crouch where their standing body does not fit.
        private static bool UnderCover(PlayerControllerB victim, Vector3 feet, out bool overhead)
        {
            overhead = Physics.Raycast(feet + Vector3.up * LowProbeBottom, Vector3.up, LowProbeTop - LowProbeBottom, Type05PlayerCapsule.MaskOf(victim),
                QueryTriggerInteraction.Ignore);
            return overhead || (victim.isCrouching && Type05PlayerCapsule.Standing(victim).Blocked(feet));
        }

        // The room a standing throw takes its victim into, as the addon's FitAttackToSpace measures it: the victim's
        // standing body StandingProbeAhead along direction from the robot, raised StandingProbeRise, or cover over their
        // feet blocks it.
        private static bool StandingRoomBlocked(PlayerControllerB victim, Vector3 robot, Vector3 direction)
        {
            Type05PlayerCapsule standing = Type05PlayerCapsule.Standing(victim);
            return standing.Blocked(robot + direction * StandingProbeAhead + Vector3.up * StandingProbeRise)
                || Physics.Raycast(victim.transform.position + Vector3.up * CoverProbeBottom, Vector3.up, CoverProbeTop - CoverProbeBottom,
                    standing.Mask, QueryTriggerInteraction.Ignore);
        }

        // Host, every frame before damage and the stun: a low grab whose hunt ended or changed its player ends; an attacking
        // robot's root is pinned where its catch was admitted; a stunned robot ends its live catch; out of the attack the
        // recovery checks its victim and ends at its deadline, whatever phase the robot is in.
        private void GuardCatch(double clipNow)
        {
            if (_lowHandled && !LowGrabActive)
                StopLowGrab(transform.position, _lowFeet, Type05LowSense.None, RuleNow);
            PinCatchRoot();
            if (!_catchLive)
                return;

            if (this.IsStunned())
            {
                AbortCatch("stun", true);
                return;
            }

            if (State.Phase == Type05Phase.Attacking)
                return;

            string lost = CatchVictimLost(out _);
            if (lost != null)
                AbortCatch(lost, true);
            else if (Type05CatchRules.RecoveryOver(clipNow, _catchLaunchTime, _catchLanded, _catchLandedAt))
                FinishCatch("recovered");
        }

        // Host, every frame: an attacking robot whose root the agent moved further than PinToleranceMetres, seen from
        // above, from where its catch was admitted goes back there and its agent holds; its rotation is left alone. The
        // attack's first pin logs the agent as it was before the pin; out of the attack, an attack that pinned logs its
        // pin count and largest drift once.
        private void PinCatchRoot()
        {
            if (State.Phase != Type05Phase.Attacking)
            {
                if (_catchPins > 0)
                {
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] catch pin robot {NetworkObjectId} serial {_catchSerial} count {_catchPins} max {_catchPinMax:F3}"));
                    _catchPins = 0;
                    _catchPinMax = 0f;
                }

                return;
            }

            Vector3 root = transform.position;
            float dx = root.x - _catchRoot.x;
            float dz = root.z - _catchRoot.z;
            float drift = Mathf.Sqrt(dx * dx + dz * dz);
            if (drift <= Type05CatchTuning.PinToleranceMetres)
                return;

            bool onMesh = agent.isOnNavMesh;
            if (_catchPins == 0)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] catch pin robot {NetworkObjectId} serial {_catchSerial} drift {drift:F3} velocity {agent.velocity.magnitude:F2} desired {agent.desiredVelocity.magnitude:F2} stopped {(onMesh && agent.isStopped ? 1 : 0)} hasPath {(agent.hasPath ? 1 : 0)} nextOffset {Vector3.Distance(agent.nextPosition, root):F3} updatePosition {(agent.updatePosition ? 1 : 0)}"));
            _catchPins++;
            _catchPinMax = Math.Max(_catchPinMax, drift);
            if (agent.enabled && onMesh)
                agent.Warp(_catchRoot);
            this.HoldAgent();
        }

        // Host, every frame after damage and the stun: an attacking catch checks its victim, then fires the clip's due
        // effects and turns the held victim; then the attack clip's end leaves Attacking. True while the robot was
        // attacking at the frame's start, which ends the frame's motion.
        private bool UpdateCatch(double clipNow)
        {
            bool attacking = State.Phase == Type05Phase.Attacking;
            if (_catchLive && attacking)
            {
                string lost = CatchVictimLost(out PlayerControllerB victim);
                if (lost != null)
                    LoseCatchVictim(lost);
                else
                    StepCatch(victim, clipNow);
            }

            Type05State state = State;
            if (state.Phase == Type05Phase.Attacking)
            {
                double end = state.ClipStartTime + Plugin.ClipLengths[state.Clip];
                if (clipNow >= end)
                {
                    int slot = _catchLive ? _catchSlot : Type05State.NoTarget;
                    ulong clientId = _catchClientId;
                    bool nonFatalCatch = !_catchKillSent && _catchAction != Type05CatchAction.Execute;
                    if (_catchLive && _catchStage != Type05CatchStage.Thrown)
                        FinishCatch("finished");
                    LeaveAttacking(end, clipNow, slot, clientId, nonFatalCatch);
                }
            }

            return attacking;
        }

        // Why the recorded victim is lost, or null with them: their slot no longer holds their client, connected, alive
        // and controlled, and not a host dummy. A held victim fails vanilla's targetable check, so that is not asked.
        private string CatchVictimLost(out PlayerControllerB victim)
        {
            victim = VictimRpc.FromSlot(_catchSlot);
            if (victim == null || !NetworkManager.ConnectedClients.ContainsKey(_catchClientId))
                return "victim-left";
            if (victim.actualClientId != _catchClientId || VictimRpc.IsHostDummy(victim))
                return "victim-changed";
            if (victim.isPlayerDead)
                return "victim-dead";
            if (!victim.isPlayerControlled)
                return "victim-left";
            _catchFeet = victim.transform.position;
            return null;
        }

        // Host, attacking: a victim the host sees dead after the kill went out is the execution's end, which credits the
        // robot's blood, and the robot attacks on to the clip's end; any other loss aborts.
        private void LoseCatchVictim(string lost)
        {
            if (lost == "victim-dead" && _catchKillSent)
            {
                CreditBloodKill();
                FinishCatch("killed");
            }
            else
                AbortCatch(lost, true);
        }

        // Host, attacking: each due effect fires in table order, and after each the catch must still be live, the robot
        // unstunned and the victim there; then a throw's held victim turns.
        private void StepCatch(PlayerControllerB victim, double clipNow)
        {
            float elapsed = (float)(clipNow - State.ClipStartTime);
            while (_catchCursor.TryNext(elapsed, out Type05CatchEffect effect))
            {
                switch (effect)
                {
                    case Type05CatchEffect.Pickup:
                        CatchPickup(victim);
                        break;
                    case Type05CatchEffect.Launch:
                        if (_catchStage == Type05CatchStage.Held)
                            CatchLaunch(victim, clipNow);
                        break;
                    case Type05CatchEffect.Damage:
                        if (!_catchDamageSent)
                            CatchDamage(victim);
                        break;
                    case Type05CatchEffect.Release:
                        // The clip lets go of a victim it still holds; a thrown one recovers to its deadline.
                        if (_catchStage == Type05CatchStage.Held)
                            AbortCatch("release", true);
                        break;
                    case Type05CatchEffect.Kill:
                        if (_catchStage == Type05CatchStage.Held)
                            CatchKill(victim);
                        break;
                }

                if (!_catchLive)
                    return;
                if (this.IsStunned())
                {
                    AbortCatch("stun", true);
                    return;
                }

                string lost = CatchVictimLost(out victim);
                if (lost != null)
                {
                    LoseCatchVictim(lost);
                    return;
                }
            }

            if (_catchStage == Type05CatchStage.Held && Type05CatchRules.Throws(_catchAction))
                UpdateHeldTurn(victim, elapsed);
        }

        // The hand takes the victim when they are still there, unclaimed and within reach of the robot's root where the
        // catch was admitted (the low reach for a low grab's), and a standing throw still has the room admission measured
        // ahead of the robot; else the catch aborts and the victim is refused until they or the robot move away. Held, the
        // state names the stage before the victim's machine is told to take the hold, and a throw starts its heading search.
        private void CatchPickup(PlayerControllerB victim)
        {
            Vector3 feet = victim.transform.position;
            float distance = Vector3.Distance(_catchRoot, feet);
            _catchHeadHeight = Type05VictimHold.HeadHeight(victim);
            _catchFloor = feet.y;
            CacheHeldPose();
            bool claimed = victim.inAnimationWithEnemy != this && (victim.inAnimationWithEnemy != null || victim.inSpecialInteractAnimation);
            bool spaceClear = _catchAction != Type05CatchAction.Throw || !StandingRoomBlocked(victim, transform.position, transform.forward);
            string refusal = Type05CatchRules.PickupRefusal(victim.actualClientId == _catchClientId, victim.isPlayerDead, victim.isPlayerControlled,
                claimed, ToPoint(_catchRoot), ToPoint(feet), _catchLow, spaceClear);
            if (refusal != null)
            {
                _pickupFailure = refusal;
                _pickupFailureSlot = _catchSlot;
                _pickupFailureClientId = _catchClientId;
                _pickupFailureFeet = feet;
                _pickupFailureRoot = transform.position;
                AbortCatch("pickup-" + refusal, true);
                return;
            }

            _catchStage = Type05CatchStage.Held;
            WriteState(Type05ClipPlan.WithCatch(State, _catchSerial, _catchSlot, _catchClientId, Type05CatchStage.Held));
            _catchYaw = _heldRobotYaw;
            if (Type05CatchRules.Throws(_catchAction))
                _throwPlan.Begin(_catchYaw);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch hold robot {NetworkObjectId} serial {_catchSerial} anchor {Plugin.GrabSocketName} distance {distance:F2}"));
            CatchControlClientRpc(_catchSerial, _catchSlot, _catchClientId, VictimRpc.TargetOnly(victim));
        }

        // The throw leaves along the robot's yaw on the lane planned there now, at the lane's speed: a wall that cuts the
        // flight short ends it where the victim meets the wall. The state names Thrown before the victim's machine is told
        // to fly.
        private void CatchLaunch(PlayerControllerB victim, double clipNow)
        {
            CacheHeldPose();
            float yaw = _heldRobotYaw;
            Type05ThrowLane lane = Type05ThrowLane.Plan(HeldRootAt(yaw), _heldRobot, yaw, Type05PlayerCapsule.Of(victim), _catchThrowDistance,
                _catchThrowSpeed, _catchThrowLift);
            _catchStage = Type05CatchStage.Thrown;
            WriteState(Type05ClipPlan.WithCatch(State, _catchSerial, _catchSlot, _catchClientId, Type05CatchStage.Thrown));
            ForceTransformSend();
            _catchLaunchTime = clipNow;
            LogCatchLane(yaw, lane, true);
            LogCatchEffect(Type05CatchEffect.Launch, 0, lane.Speed, lane.Lift);
            CatchEffectClientRpc(_catchSerial, _catchSlot, _catchClientId, (byte)Type05CatchEffect.Launch, lane.Origin, yaw, lane.Speed, lane.Lift,
                _catchLaunchTime, _catchThrowDamage, _catchThrowSlowSeconds, _catchLethalAllowed, VictimRpc.TargetOnly(victim));
        }

        // The catch's damage, a throw's or a slap's as configured at its start; none at 0. A slap has no pickup, so its
        // victim must still stand within SlapReachMetres, else the catch aborts with nothing sent.
        private void CatchDamage(PlayerControllerB victim)
        {
            bool holds = Type05CatchRules.Holds(_catchAction);
            if (!holds && Vector3.Distance(transform.position, victim.transform.position) > Type05CatchTuning.SlapReachMetres)
            {
                AbortCatch("victim-moved", true);
                return;
            }

            int amount = holds ? _catchThrowDamage : _catchSlapDamage;
            float slowSeconds = holds ? 0f : _catchSlapSlowSeconds;
            if (amount <= 0 && slowSeconds <= 0f)
                return;

            if (amount > 0)
                _catchDamageSent = true;
            LogCatchEffect(Type05CatchEffect.Damage, amount, 0f, 0f);
            CatchEffectClientRpc(_catchSerial, _catchSlot, _catchClientId, (byte)Type05CatchEffect.Damage, Vector3.zero, 0f, 0f, 0f,
                _catchLaunchTime, amount, slowSeconds, _catchLethalAllowed, VictimRpc.TargetOnly(victim));
        }

        // The execution's kill goes to the held victim's machine once: it kills its own player there, or reports the kill
        // refused.
        private void CatchKill(PlayerControllerB victim)
        {
            if (!_catchLethalAllowed)
            {
                AbortCatch("non-lethal", true);
                return;
            }

            _catchKillSent = true;
            LogCatchEffect(Type05CatchEffect.Kill, 0, 0f, 0f);
            CatchEffectClientRpc(_catchSerial, _catchSlot, _catchClientId, (byte)Type05CatchEffect.Kill, Vector3.zero, 0f, 0f, 0f, 0.0, 0, 0f,
                true, VictimRpc.TargetOnly(victim));
        }

        // Host, every frame of the hold. Until a heading is chosen the search plans up to HeadingsPerUpdate headings, each
        // reached by a clear arc the short way or the long within the turn the robot makes before the clip's launch
        // (straight ahead needs none); with no lane it starts again after RetrySeconds. Then the robot turns toward the
        // chosen heading at the catch's turn speed, a step only through a clear arc.
        private void UpdateHeldTurn(PlayerControllerB victim, float elapsed)
        {
            CacheHeldPose();
            Type05PlayerCapsule capsule = Type05PlayerCapsule.Of(victim);
            if (_throwPlan.HasAim)
            {
                float next = Type05ThrowRules.TurnToward(_catchYaw, _throwPlan.AimYaw, _catchTurnSpeed, Time.deltaTime);
                float step = next - _catchYaw;
                if (step != 0f && ArcClear(_catchYaw, step, capsule))
                {
                    _catchYaw = next;
                    transform.rotation = Quaternion.Euler(0f, next, 0f);
                }

                return;
            }

            double ruleNow = RuleNow;
            _throwPlan.TryRestart(ruleNow, _catchYaw);
            float reach = _catchTurnSpeed * Math.Max(0f, Plugin.CatchTimelines[(int)_catchAction].TimeOf(Type05CatchEffect.Launch) - elapsed);
            int count = _throwPlan.TakeHeadings(out int first);
            for (int heading = first; heading < first + count; heading++)
            {
                float yaw = _throwPlan.BaseYaw + Type05ThrowRules.HeadingOffset(heading);
                float delta = Mathf.DeltaAngle(_catchYaw, yaw);
                float turn;
                if (Math.Abs(delta) <= reach && ArcClear(_catchYaw, delta, capsule))
                    turn = delta;
                else if (Type05ThrowRules.TryAlternate(delta, out float alternate) && Math.Abs(alternate) <= reach
                    && ArcClear(_catchYaw, alternate, capsule))
                    turn = alternate;
                else
                    continue;

                Type05ThrowLane lane = Type05ThrowLane.Plan(HeldRootAt(yaw), _heldRobot, yaw, capsule, _catchThrowDistance, _catchThrowSpeed,
                    _catchThrowLift);
                _headingLanes[heading] = lane;
                _throwPlan.Consider(heading, lane.Planned, lane.Full, lane.Distance, turn);
            }

            _throwPlan.Settle(ruleNow);
            if (_throwPlan.HasAim)
                LogCatchLane(Mathf.Repeat(_throwPlan.AimYaw, 360f), _headingLanes[_throwPlan.AimHeading], false);
        }

        // The held victim sweeps clear from the robot's yaw fromYaw through delta degrees, in steps of at most
        // ArcStepDegrees, starting clear; no turn sweeps nothing.
        private bool ArcClear(float fromYaw, float delta, in Type05PlayerCapsule capsule)
        {
            int steps = Type05ThrowRules.ArcSteps(delta);
            if (steps == 0)
                return true;

            Vector3 previous = HeldRootAt(fromYaw);
            if (capsule.Blocked(previous))
                return false;

            for (int i = 1; i <= steps; i++)
            {
                Vector3 next = HeldRootAt(fromYaw + delta * i / steps);
                if (capsule.Sweep(previous, next, out _))
                    return false;
                previous = next;
            }

            return true;
        }

        private void CacheHeldPose()
        {
            _heldRobot = transform.position;
            _heldRobotYaw = transform.eulerAngles.y;
            _heldSocketOffset = _grabSocket.position - _heldRobot;
        }

        // The held victim's root with the robot turned to yaw: the socket's offset turned by the change of yaw, the head
        // hanging from it, never below the floor the victim stood on.
        private Vector3 HeldRootAt(float yaw) =>
            Type05VictimHold.HeldRoot(_heldRobot + Quaternion.Euler(0f, yaw - _heldRobotYaw, 0f) * _heldSocketOffset, _catchHeadHeight, _catchFloor);

        // Host: the one abort. The live catch logs, stops the choke, drops the hold clip's sounds still waiting for the
        // pickup, ends and writes its end; an attacking robot left to resume hunts the victim when it still reads them,
        // else searches where they were.
        private void AbortCatch(string reason, bool resume)
        {
            if (!_catchLive)
                return;

            bool attacking = State.Phase == Type05Phase.Attacking;
            int slot = _catchSlot;
            ulong clientId = _catchClientId;
            LogCatchAbort(reason);
            StopCueGroupHost(Type05CueGroup.Choke);
            if (CatchSoundsWait)
                _audioCursor.Clear();
            CloseCatch(reason, true);
            if (attacking && resume)
            {
                double now = ServerNow;
                LeaveAttacking(now, now, slot, clientId, nonFatalCatch: false);
            }
        }

        private void FinishCatch(string reason)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant($"[Type05] catch end robot {NetworkObjectId} serial {_catchSerial} reason {reason}"));
            CloseCatch(reason, true);
        }

        // The record ends: a victim the catch hurt, or tried to kill, who lives on is remembered as a survivor, and one who
        // lived through the kill is also spared for SpareSeconds; nothing more fires, and with write the state ends the
        // catch. reason is why it ended.
        private void CloseCatch(string reason, bool write)
        {
            if (_catchDamageSent || _catchKillSent)
            {
                PlayerControllerB victim = VictimRpc.FromSlot(_catchSlot);
                if (victim != null && victim.actualClientId == _catchClientId && victim.isPlayerControlled && !victim.isPlayerDead)
                {
                    if (_catchHistory == null)
                        _catchHistory = new Type05CatchHistory(CatchSlots());
                    _catchHistory.MarkSurvived(_catchSlot, _catchClientId);
                    if (_catchKillSent)
                    {
                        if (_catchSpares == null)
                            _catchSpares = new Type05CatchSpares(CatchSlots());
                        double until = RuleNow + Type05CatchTuning.SpareSeconds;
                        _catchSpares.Spare(_catchSlot, _catchClientId, until);
                        Plugin.Log.LogInfo(FormattableString.Invariant(
                            $"[Type05] catch spared robot {NetworkObjectId} serial {_catchSerial} slot {_catchSlot} actual {_catchClientId} until {until:F3} reason {reason}"));
                    }
                }
            }

            _catchCursor.Cancel();
            _catchLive = false;
            _catchSlot = Type05State.NoTarget;
            _catchClientId = 0UL;
            _catchStage = Type05CatchStage.None;
            _catchDamageSent = false;
            _catchKillSent = false;
            _catchLethalAllowed = true;
            _catchLanded = false;
            _catchRefusal = null;
            if (write && IsSpawned)
                WriteState(Type05ClipPlan.EndCatch(State));
        }

        // The slots a survivor or spare record holds: the round's player list, else vanilla's four.
        private static int CatchSlots()
        {
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            return players != null ? players.Length : VanillaPlayerSlots;
        }

        // The attack ends at start: the attack's last pose blends into idle, then the robot hunts the victim it still
        // reads (a spared one it does not), else searches at their last feet. After a non-fatal throw/slap, arm the
        // temporary post-grab speed surge so Type-05 presses its pursuit.
        private void LeaveAttacking(double start, double clipNow, int slot, ulong clientId, bool nonFatalCatch)
        {
            EnterIdle(start);
            if (IsAfterlifePossessed)
                return;
            if (slot != Type05State.NoTarget && ReadTarget(slot, clientId, out TargetReadout target) == TargetRead.Read)
            {
                if (nonFatalCatch && Plugin.ModConfig != null)
                    _hunt.TriggerCatchBurst(RuleNow, Plugin.ModConfig.PostGrabBurstSeconds.Value, Plugin.ModConfig.ChaseBurstFactor.Value);
                BeginHunt(slot, clientId, target.Feet, "catch", clipNow);
            }
            else
                BeginSearch(Type05State.NoTarget, Type05CatchRules.SearchClient(slot, clientId), _catchFeet, "catch", true, clipNow);
        }

        // The victim's own machine only: it takes the hold.
        [ClientRpc]
        private void CatchControlClientRpc(int serial, int slot, ulong clientId, ClientRpcParams rpcParams = default)
        {
            if (_victimHold != null)
                _victimHold.OnControl(serial, slot, clientId);
        }

        // The victim's own machine only: it flies the launch, takes the damage or is killed; any other effect is
        // dropped.
        [ClientRpc]
        private void CatchEffectClientRpc(int serial, int slot, ulong clientId, byte effect, Vector3 origin, float yaw, float speed, float lift,
            double launchTime, int damage, float slowSeconds, bool allowLethal = true, ClientRpcParams rpcParams = default)
        {
            Type05CatchEffect value = (Type05CatchEffect)effect;
            if (_victimHold == null || (value != Type05CatchEffect.Launch && value != Type05CatchEffect.Damage && value != Type05CatchEffect.Kill))
                return;

            _victimHold.OnEffect(serial, slot, clientId, value, origin, yaw, speed, lift, launchTime, damage, slowSeconds, allowLethal);
        }

        // Host: a victim's report counts only for the live catch's serial, from its victim's client while their slot still
        // holds them, and as the stage allows. Refused and Cancelled abort; KillRefused aborts as spared, which frees the
        // victim at once; Landed starts the landed recovery.
        [ServerRpc(RequireOwnership = false)]
        private void CatchStatusServerRpc(int serial, byte status, ServerRpcParams rpcParams = default)
        {
            if (!IsServer)
                return;

            Type05CatchStatus value = (Type05CatchStatus)status;
            double now = ServerNow;
            PlayerControllerB victim = VictimRpc.FromSlot(_catchSlot);
            string reason = !_catchLive ? "idle"
                : serial <= 0 || serial != _catchSerial ? "serial"
                : rpcParams.Receive.SenderClientId != _catchClientId ? "sender"
                : victim == null || victim.actualClientId != _catchClientId ? "slot"
                : value != Type05CatchStatus.Refused && value != Type05CatchStatus.Cancelled && value != Type05CatchStatus.Landed
                    && value != Type05CatchStatus.KillRefused ? "status"
                : !Type05CatchRules.StatusAccepted(_catchStage, value, _catchLanded, now, _catchLaunchTime, _catchKillSent) ? "stage"
                : null;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch status robot {NetworkObjectId} serial {serial} status {value} accepted {Flag(reason == null)} reason {reason ?? "ok"}"));
            if (reason != null)
                return;

            if (value == Type05CatchStatus.Landed)
            {
                _catchLanded = true;
                _catchLandedAt = now;
                if (_catchThrowDamage > 0)
                    _catchDamageSent = true;
                return;
            }

            AbortCatch(value == Type05CatchStatus.Refused ? "refused" : value == Type05CatchStatus.KillRefused ? "spared" : "cancelled", true);
        }

        private void LogCatchAbort(string reason)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch abort robot {NetworkObjectId} serial {_catchSerial} reason {reason} stage {_catchStage}"));
        }

        private void LogCatchLane(float heading, in Type05ThrowLane lane, bool final)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch lane robot {NetworkObjectId} serial {_catchSerial} heading {heading:F1} predicted {lane.Distance:F2} landing {Flag(lane.Landing)} full {Flag(lane.Full)} final {Flag(final)}"));
        }

        private void LogCatchEffect(Type05CatchEffect effect, int amount, float speed, float lift)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch effect robot {NetworkObjectId} serial {_catchSerial} effect {effect} amount {amount} speed {speed:F2} lift {lift:F2}"));
        }

        // Host: the low grab. It runs while it handled the hunt's last tick (_lowHandled) for the player it is committed
        // to (slot and client), last sensed under cover in range at _lowCommittedAt (a sensed tick finding them out of
        // cover or range ends the commitment) with their feet at _lowFeet: the goal is searched round those feet, and a
        // robot waiting at its goal faces them. _lowWaits: the last tick waited at the goal. Its start, with
        // LowGrabWatchSeconds as it was then, and its last logged state. The player it gave up on, until when. _lowPath:
        // the hunt's path was last routed to the low grab's goal.
        private bool _lowHandled;
        private int _lowSlot = Type05State.NoTarget;
        private ulong _lowClientId;
        private double _lowCommittedAt;
        private Vector3 _lowFeet;
        private bool _lowWaits;
        private double _lowStartedAt;
        private float _lowWatchSeconds;
        private string _lowState;
        private Type05LowGrabGoals _lowGoals;
        private Type05LowGrabWatch _lowWatch;
        private int _lowGaveUpSlot = Type05State.NoTarget;
        private ulong _lowGaveUpClientId;
        private double _lowGaveUpUntil;
        private bool _lowPath;

        // Host: the low grab owns the hunt: it handled the hunt's last tick, and the hunt still holds its player.
        private bool LowGrabActive => _lowHandled && _hunt != null && _hunt.Active && _hunt.Slot == _lowSlot && _hunt.ClientId == _lowClientId;

        // Host: the low grab owns the hunt and stands at its goal: its last tick waited there, or the robot reached it since.
        private bool LowGrabAtGoal =>
            LowGrabActive && (_lowWaits || Vector3.Distance(transform.position, LowGrabGoal) <= Type05CatchTuning.LowArriveMetres);

        // Host: the low grab's goal, where its hunt legs go.
        private Vector3 LowGrabGoal => ToVector(_lowWatch.Goal);

        // Host, at every hunt tick after its sighting (read: the hunt read its target): the low grab, as Type05LowGrabRules
        // decides. True when it handled the tick, which the hunt's loss and ready reach then skip: it admitted its catch
        // (or stands refused at its player), gave up into a search, failed an approach point, or walks to or waits at its
        // goal. The sense comes first (its reach test reads the live feet): only a sensed tick reads the player's live
        // feet and cover; an unsensed tick still committed to them keeps the feet of the last sensed tick, and its cover,
        // which held, since a sensed tick that did not hold ends the commitment.
        private bool UpdateLowGrab(bool read, bool visible, in TargetReadout target, double ruleNow, double clipNow)
        {
            Vector3 robot = transform.position;
            int slot = _hunt.Slot;
            ulong clientId = _hunt.ClientId;
            Type05Config config = Plugin.ModConfig;
            if (!read || !Type05LowGrabRules.Allowed(config.LowGrab.Value, _world != null,
                    Type05LowGrabRules.Excluded(slot, clientId, ruleNow, _lowGaveUpSlot, _lowGaveUpClientId, _lowGaveUpUntil)))
            {
                StopLowGrab(robot, _lowFeet, Type05LowSense.None, ruleNow);
                return false;
            }

            Type05Point robotPoint = ToPoint(robot);
            Vector3 live = target.Feet;
            float liveDistance = Vector3.Distance(robot, live);
            bool lineClear = liveDistance < Type05CatchTuning.LowGrabSenseMetres && Type05LowGrabRules.LineClear(_world, robotPoint, ToPoint(live));
            bool sameTarget = slot == _lowSlot && clientId == _lowClientId;
            bool starting = !_lowHandled || !sameTarget;
            Type05LowSense sense = Type05LowGrabRules.Sense(visible, ruleNow - _hunt.SeenAt, config.ChaseMomentumSeconds.Value, liveDistance, lineClear);
            Type05LowBasis basis = Type05LowGrabRules.Basis(sense, sameTarget, ruleNow, _lowCommittedAt);
            if (basis == Type05LowBasis.None)
            {
                StopLowGrab(robot, _lowFeet, sense, ruleNow);
                return false;
            }

            bool sensed = basis == Type05LowBasis.Live;
            Vector3 feet = sensed ? live : _lowFeet;
            float distance = sensed ? liveDistance : Vector3.Distance(robot, feet);
            bool holds = Type05LowGrabRules.Holds(!sensed || UnderCover(target.Player, live, out _), distance);
            if (sensed)
            {
                _lowSlot = slot;
                _lowClientId = clientId;
                _lowFeet = live;
                _lowCommittedAt = holds ? ruleNow : double.NegativeInfinity;
            }
            else
                sense = Type05LowSense.Committed;

            if (!holds)
            {
                StopLowGrab(robot, feet, sense, ruleNow);
                return false;
            }

            Type05Point feetPoint = ToPoint(feet);
            if (sensed && Type05LowGrabRules.Reaches(robotPoint, feetPoint, lineClear))
            {
                if (starting)
                    BeginLowGrab(robot, feet, sense, ruleNow);
                _lowWatch.Grabbed();
                _lowWaits = true;
                LogLowGrab("grab", robot, feet, sense, ruleNow);
                AdmitCatch(lineClear, Type05LowGrabRules.LowReach(robotPoint, feetPoint), true, distance, clipNow);
                if (!_hunt.Active)
                    _lowHandled = false;
                return true;
            }

            Type05LowMode mode = _lowGoals.Find(_world, slot, clientId, robotPoint, feetPoint, ruleNow);
            if (mode == Type05LowMode.None)
            {
                StopLowGrab(robot, feet, sense, ruleNow);
                return false;
            }

            if (starting)
                BeginLowGrab(robot, feet, sense, ruleNow);
            _lowWatch.Aim(mode, _lowGoals.Goal);
            switch (_lowWatch.Step(Vector3.Distance(robot, LowGrabGoal), ruleNow, _lowWatchSeconds))
            {
                case Type05LowStep.Walk:
                    _lowWaits = false;
                    LogLowGrab(mode == Type05LowMode.Approach ? "approach" : "post", robot, feet, sense, ruleNow);
                    break;
                case Type05LowStep.Wait:
                    _lowWaits = true;
                    LogLowGrab("wait", robot, feet, sense, ruleNow);
                    break;
                case Type05LowStep.Failed:
                    _lowGoals.Fail(ruleNow);
                    LogLowGrab("failed", robot, feet, sense, ruleNow);
                    Type05Point failed = _lowGoals.FailedPoint;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] catch low robot {NetworkObjectId} slot {_lowSlot} actual {_lowClientId} failed point ({failed.X:F2},{failed.Y:F2},{failed.Z:F2}) until {_lowGoals.FailedUntil:F3}"));
                    break;
                case Type05LowStep.GaveUp:
                    GiveUpLowGrab(robot, feet, sense, ruleNow, clipNow);
                    break;
            }

            return true;
        }

        // A low grab starts for the hunted player: it owns the hunt from this tick, with LowGrabWatchSeconds as it is now.
        private void BeginLowGrab(Vector3 robot, Vector3 feet, Type05LowSense sense, double ruleNow)
        {
            _lowHandled = true;
            _lowWaits = false;
            _lowStartedAt = ruleNow;
            _lowWatchSeconds = Plugin.ModConfig.LowGrabWatchSeconds.Value;
            _lowState = null;
            LogLowGrab("start", robot, feet, sense, ruleNow);
        }

        // The watch from a post ran out: the player is left to the hunt for LowGiveUpSeconds. With SearchTactics and
        // InvestigationMemory on, the search memory takes a failed approach at the remembered failed approach point, else
        // at the post. The hunt then ends into a search at its last known point.
        private void GiveUpLowGrab(Vector3 robot, Vector3 feet, Type05LowSense sense, double ruleNow, double clipNow)
        {
            _lowGaveUpSlot = _lowSlot;
            _lowGaveUpClientId = _lowClientId;
            _lowGaveUpUntil = ruleNow + Type05CatchTuning.LowGiveUpSeconds;
            Type05Config config = Plugin.ModConfig;
            bool memory = config.SearchTactics.Value && config.InvestigationMemory.Value;
            if (memory)
                _memory.Failed(_world, _lowGoals.Remembers(ruleNow) ? _lowGoals.FailedPoint : _lowGoals.Goal, ruleNow);
            _lowHandled = false;
            _lowWaits = false;
            _lowState = "gave-up";
            Plugin.Log.LogInfo(LowGrabLine("gave-up", robot, feet, sense, ruleNow) + (memory ? " memory 1" : " memory 0"));
            EndHunt(Type05HuntEnd.LowGrabGaveUp, ruleNow, clipNow);
        }

        // The low grab does not handle the tick, or its hunt ended or changed its player: the watch stops, and a running
        // low grab ends with its line.
        private void StopLowGrab(Vector3 robot, Vector3 feet, Type05LowSense sense, double ruleNow)
        {
            _lowWatch.StopWatch();
            if (!_lowHandled)
                return;

            _lowHandled = false;
            _lowWaits = false;
            LogLowGrab("stop", robot, feet, sense, ruleNow);
        }

        // One line per change of the low grab's state, and one for every failed approach point.
        private void LogLowGrab(string state, Vector3 robot, Vector3 feet, Type05LowSense sense, double ruleNow)
        {
            if (state == _lowState && state != "failed")
                return;

            _lowState = state;
            Plugin.Log.LogInfo(LowGrabLine(state, robot, feet, sense, ruleNow));
        }

        // The low grab's line: its goal, the robot's distances to the player's feet, how it sensed them, the seconds since
        // it started and its LowGrabWatchSeconds.
        private string LowGrabLine(string state, Vector3 robot, Vector3 feet, Type05LowSense sense, double ruleNow)
        {
            Type05Point goal = _lowWatch.Goal;
            Vector3 offset = feet - robot;
            float horizontal = new Vector2(offset.x, offset.z).magnitude;
            return FormattableString.Invariant(
                $"[Type05] catch low robot {NetworkObjectId} slot {_lowSlot} actual {_lowClientId} state {state} goal ({goal.X:F2},{goal.Y:F2},{goal.Z:F2}) distance {offset.magnitude:F2} horizontal {horizontal:F2} dy {offset.y:F2} sensed {sense.ToString().ToLowerInvariant()} elapsed {ruleNow - _lowStartedAt:F2} watch {_lowWatchSeconds:F1}");
        }
    }
}
