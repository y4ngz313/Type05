using System;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Every machine, from spawn: the core the chest test and the sparks use, and the chest plate's renderer.
        private Transform _core;
        private Renderer _plateRenderer;

        // Host only.
        private float _reactorMax;
        private int _cycle;
        private int _hitSeq;
        // The server time the shutdown reboots at, and where the robot stood when it shut down.
        private double _recoverAt;
        private Vector3 _shutdownPosition;
        // The Waking phase is a reboot's, not the first wake's.
        private bool _rebooting;
        private double _nextHurt;
        // A stumble walk's flat direction and speed; 0 for a flinch in place.
        private Vector3 _hurtDirection;
        private float _hurtSpeed;
        private int _movingCycle;
        // The final-death gate is open for this robot's one kill.
        private bool _finalKill;
        private int _killCalls;
        private float _corpseLifetime;
        private double _corpseRemoveAt;
        private bool _wasStunned;

        // Every machine: a client the kill reached before the Dead snapshot runs it at that snapshot.
        private bool _killDeferred;

        // Every machine finds the core and the plate. The host seeds the pools and the damage settings every machine
        // reads; it runs after the spawn decision, which writes the state from the initial one.
        private void OnNetworkSpawnDamage()
        {
            _core = PrefabPrep.FindChildRecursive(transform, Plugin.CoreName);
            Transform plate = PrefabPrep.FindChildRecursive(transform, Plugin.PlateName);
            _plateRenderer = plate != null ? plate.GetComponent<Renderer>() : null;
            if (!IsServer || _declined)
                return;

            Type05Config config = Plugin.ModConfig;
            float plateHealth = config.PlateHealth.Value;
            _reactorMax = config.ReactorHealth.Value;
            // The seed changes no clip, so the sound code has nothing to hear and its player is not made yet.
            _state.Value = new Type05NetState
            {
                Value = Type05ClipPlan.WithDamagePolicy(Type05ClipPlan.WithPools(State, plateHealth, _reactorMax),
                    config.ElectricalFault.Value, config.PlateDebris.Value),
            };
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage ready robot={NetworkObjectId} plate={plateHealth:F2} reactor={_reactorMax:F2} armour={config.Armour.Value:F2} destructible={Flag(config.Destructible.Value)} recovery={config.RecoverySeconds.Value:F2} canDie={Flag(enemyType.canDie)} canBeStunned={Flag(enemyType.canBeStunned)}"));
        }

        public override void HitEnemy(int force = 1, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            base.HitEnemy(force, playerWhoHit, playHitSFX, hitID);
            if (IsServer && IsSpawned)
                ReceiveHit(force, playerWhoHit, hitID);
        }

        // Host, once per hit: a held, offline or dead robot takes none. The hitter's aim, as the host sees their camera,
        // decides chest or elsewhere and where the hit lands; the pools take it, an empty reactor shuts the robot down or
        // kills it, and otherwise the hit may flinch it.
        private void ReceiveHit(int force, PlayerControllerB playerWhoHit, int hitID)
        {
            Type05State state = State;
            double clipNow = ServerNow;
            string ignored = state.Phase == Type05Phase.Dormant ? "dormant"
                : state.Phase == Type05Phase.Shutdown ? "offline"
                : state.Phase == Type05Phase.Dying || state.Phase == Type05Phase.Dead ? "dead"
                : null;
            if (ignored != null)
            {
                string deadline = state.Phase == Type05Phase.Shutdown ? FormattableString.Invariant($"{_recoverAt:F3}") : "-";
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] damage ignored robot={NetworkObjectId} reason={ignored} force={force} deadline={deadline}"));
                return;
            }

            if (force <= 0)
                return;

            Vector3 center = transform.position + Vector3.up * (agent.height * 0.5f);
            Vector3 core = _core.position;
            Vector3 hitPoint = center;
            bool chest = false;
            string zoneSource = "unlocated";
            string miss = "-";
            if (playerWhoHit != null && playerWhoHit.inVehicleAnimation)
            {
                zoneSource = "vehicle";
            }
            else if (playerWhoHit != null && playerWhoHit.gameplayCamera != null)
            {
                // The host's copy of a remote player's camera follows their look.
                zoneSource = "host-aim";
                Transform camera = playerWhoHit.gameplayCamera.transform;
                Type05Point origin = ToPoint(camera.position);
                Type05Point direction = ToPoint(camera.forward);
                float coreMiss = Type05DamageRules.RayMiss(origin, direction, ToPoint(core));
                chest = Type05DamageRules.IsChest(coreMiss);
                miss = FormattableString.Invariant($"{coreMiss:F3}");
                hitPoint = ToVector(Type05DamageRules.ClosestOnRay(origin, direction, ToPoint(center)));
            }

            Type05Config config = Plugin.ModConfig;
            float plateBefore = state.PlateHealth;
            float reactorBefore = state.ReactorHealth;
            Type05DamageRules.ApplyHit(plateBefore, reactorBefore, force, chest, config.Armour.Value, out float plateAfter, out float reactorAfter);
            _hitSeq++;
            int slot = playerWhoHit != null ? (int)playerWhoHit.playerClientId : -1;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage hit robot={NetworkObjectId} seq={_hitSeq} zoneSource={zoneSource} zone={(chest ? "chest" : "elsewhere")} force={force} player={slot} hitID={hitID} plate={plateBefore:F2}->{plateAfter:F2} reactor={reactorBefore:F2}->{reactorAfter:F2} core=({core.x:F2},{core.y:F2},{core.z:F2}) miss={miss}"));
            HitNotice(playerWhoHit, hitID, reactorAfter <= 0f);
            if (reactorAfter <= 0f)
            {
                NoteDepletedBy(playerWhoHit);
                Deplete(state, clipNow);
                return;
            }

            bool armourImpact = chest && plateBefore > 0f;
            bool exposedCore = chest && plateBefore <= 0f;
            Type05State pooled = Type05ClipPlan.WithPools(state, plateAfter, reactorAfter);
            string reason = Type05DamageRules.HurtBlocked(config.HurtAnimations.Value, state.Phase, this.IsStunned(), clipNow, _nextHurt);
            Vector3 local = transform.InverseTransformPoint(hitPoint);
            if (reason == null && Type05DamageRules.SelectHurt(armourImpact, exposedCore, Planar(agent.velocity), config.MovementVariants.Value,
                    ref _movingCycle, _random, Vector3.Distance(hitPoint, center), Vector3.Distance(hitPoint, _headBone.position), local.y,
                    agent.height, local.x, out Type05Clip clip))
            {
                StartHurt(pooled, clip, clipNow);
                return;
            }

            WriteState(pooled);
            if (reason != null || exposedCore)
                Plugin.Log.LogInfo($"[Type05] damage reaction blocked robot={NetworkObjectId} reason={reason ?? "core"}");
        }

        // Host: the flinch takes the robot at once; a stumble walk carries on along the way it was walking. An attack's
        // catch ends first, without a resume.
        private void StartHurt(Type05State state, Type05Clip clip, double clipNow)
        {
            if (state.Phase == Type05Phase.Attacking)
            {
                AbortCatch("hurt", false);
                state = Type05ClipPlan.EndCatch(state);
            }

            Vector3 velocity = agent.velocity;
            velocity.y = 0f;
            float speed = velocity.magnitude;
            _hurtDirection = speed > 0f ? velocity / speed : Vector3.zero;
            _hurtSpeed = Type05DamageRules.StumbleSpeed(clip, speed);
            DoorEvent(Type05DoorEvent.Hurt, "hurt");
            AbortStep(clipNow);
            CancelSense("hurt", clipNow);
            float length = Plugin.ClipLengths[(int)clip];
            _nextHurt = Type05DamageRules.NextHurt(clipNow, length);
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            WritePhase(Type05ClipPlan.EndDoorOp(Type05ClipPlan.BeginHurt(state, clipNow, clip, fromClip, fromTime)));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage reaction robot={NetworkObjectId} clip={Type05ClipPlan.StateName(clip)} speed={_hurtSpeed:F2} end={clipNow + length:F3} next={_nextHurt:F3}"));
        }

        // Host: ends the investigation, the verify, the hunt or the search without a result; identified players stay
        // identified. A hunt or a search logs its cancel with reason and lets its target go. The phase builders write the
        // ended sense, which turns the projection off everywhere, and nothing restarts the movement here. A verify cut
        // while it still scans, or a search inspect inside its scan's window, also stops the scan's sound, which would
        // play on to the scan's end; the search's action and plan end, recording nothing.
        private void CancelSense(string reason, double clipNow)
        {
            Type05SensePhase sense = State.SensePhase;
            if (_senses == null || sense == Type05SensePhase.None)
                return;

            if (sense == Type05SensePhase.Verifying && _senses.VerifyPhase(clipNow, false, false, out _) == Type05VerifyPhase.Scanning)
                StopCueGroupHost(Type05CueGroup.Scanner);
            if (sense == Type05SensePhase.Searching)
                EndSearchAction(reason, clipNow, false);
            LogHuntCancel(reason);
            _hunt.ClearHandle();
            _pickupFailure = null;
            _senses.Outcome(Type05State.NoTarget, false, false);
        }

        // Host: the reactor ran out. The robot stops where it stands with both pools empty (a plate still on comes off
        // now) and shuts down until its reboot or, Destructible, falls; either may hand the mind to another body after
        // the settle. Its power and the one-mind reservation stay. A catch ends without a resume.
        private void Deplete(Type05State state, double clipNow)
        {
            Type05Config config = Plugin.ModConfig;
            bool destructible = config.Destructible.Value;
            float recovery = config.RecoverySeconds.Value;
            float lifetime = config.CorpseLifetimeSeconds.Value;
            NoteDepletion(clipNow);
            AbortCatch(destructible ? "dying" : "shutdown", false);
            state = Type05ClipPlan.EndCatch(state);
            _rebooting = false;
            _hurtSpeed = 0f;
            DoorEvent(Type05DoorEvent.Shutdown, destructible ? "dying" : "shutdown");
            AbortStep(clipNow);
            CancelSense(destructible ? "dying" : "shutdown", clipNow);
            _hearing?.Clear();
            // Releases only what vanilla links.
            if (inSpecialAnimationWithPlayer != null)
                CancelSpecialAnimationWithPlayer();
            // Vanilla's DoorLock opens doors for any living enemy standing in its trigger.
            openDoorSpeedMultiplier = 0f;
            state = Type05ClipPlan.WithPools(state, 0f, 0f);
            ShownPose(state, clipNow, out Type05Clip fromClip, out float fromTime);
            if (!destructible)
            {
                _cycle++;
                _recoverAt = Type05DamageRules.RecoverAt(clipNow, recovery);
                _shutdownPosition = transform.position;
                WritePhase(Type05ClipPlan.EndDoorOp(Type05ClipPlan.BeginShutdown(state, clipNow, fromClip, fromTime)));
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] damage shutdown robot={NetworkObjectId} cycle={_cycle} start={clipNow:F3} clipEnd={clipNow + Plugin.ClipLengths[(int)Type05Clip.Shutdown]:F3} recoverAt={_recoverAt:F3} killCalls={_killCalls}"));
                return;
            }

            _corpseLifetime = lifetime;
            WritePhase(Type05ClipPlan.EndDoorOp(Type05ClipPlan.BeginDying(state, clipNow, Type05Clip.FallStart, fromClip, fromTime)));
            LogFinal(Type05Phase.Dying, Type05Clip.FallStart, clipNow);
        }

        // Host, every frame before the senses: the phases damage owns. A flinch ends into the work loop's fresh stop, the
        // shutdown reboots at its deadline, a reboot's wake hands over to the loop, the falls end in the one kill at the
        // last body (with another body surviving the last frame holds for the hand-over) and the dead body is removed after
        // its lifetime. False for every other phase.
        private bool UpdateDamage(double clipNow)
        {
            Type05State state = State;
            switch (state.Phase)
            {
                case Type05Phase.Hurt:
                {
                    // The stumble keeps to the NavMesh and has no root motion.
                    if (_hurtSpeed > 0f && agent.isOnNavMesh)
                        agent.Move(_hurtDirection * (_hurtSpeed * Time.deltaTime));
                    double end = state.ClipStartTime + Plugin.ClipLengths[state.Clip];
                    if (clipNow >= end)
                    {
                        if (_hurtSpeed > 0f)
                            ForceTransformSend();
                        _hurtSpeed = 0f;
                        if (IsAfterlifePossessed)
                            ReturnPossessedIdle(end);
                        else
                            ContinueAfterStop(SenseNext.FreshStop, end);
                    }

                    return true;
                }
                case Type05Phase.Shutdown:
                    if (clipNow >= _recoverAt)
                        Reboot(_recoverAt);
                    return true;
                case Type05Phase.Waking:
                {
                    // The first wake is the Asleep step's.
                    if (!_rebooting)
                        return false;

                    float wakeLength = Plugin.ClipLengths[(int)Type05Clip.Wake];
                    if (Type05ClipPlan.WakeDone(state, clipNow, wakeLength))
                    {
                        _rebooting = false;
                        if (IsAfterlifePossessed)
                            ResumePossessedAfterReboot(state.ClipStartTime + wakeLength);
                        else
                            StartLoop(state.ClipStartTime + wakeLength);
                        Type05State resumed = State;
                        Plugin.Log.LogInfo(
                            $"[Type05] damage resumed robot={NetworkObjectId} cycle={_cycle} phase={resumed.Phase} sense={resumed.SensePhase}");
                    }

                    return true;
                }
                case Type05Phase.Dying:
                {
                    double end = state.ClipStartTime + Plugin.ClipLengths[state.Clip];
                    if (clipNow < end)
                        return true;

                    if (state.Clip == (int)Type05Clip.FallStart)
                    {
                        WritePhase(Type05ClipPlan.BeginDying(state, end, Type05Clip.FallEnd, (Type05Clip)Type05State.NoClip, 0f));
                        LogFinal(Type05Phase.Dying, Type05Clip.FallEnd, end);
                        return true;
                    }

                    if (HoldsFallForHandover())
                        return true;

                    WritePhase(Type05ClipPlan.Dead(state));
                    DoorEvent(Type05DoorEvent.FinalDeath, "death");
                    FinalKill();
                    _corpseRemoveAt = Type05DamageRules.CorpseRemoveAt(clipNow, _corpseLifetime);
                    LogFinal(Type05Phase.Dead, Type05Clip.FallEnd, clipNow);
                    return true;
                }
                case Type05Phase.Dead:
                    if (clipNow >= _corpseRemoveAt)
                    {
                        _corpseRemoveAt = double.PositiveInfinity;
                        Plugin.Log.LogInfo(FormattableString.Invariant($"[Type05] damage corpse removed robot={NetworkObjectId} at={clipNow:F3}"));
                        NetworkObject.Despawn();
                    }

                    return true;
                default:
                    return false;
            }
        }

        private void LogFinal(Type05Phase phase, Type05Clip clip, double at)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage final robot={NetworkObjectId} phase={phase} clip={Type05ClipPlan.StateName(clip)} at={at:F3} killCalls={_killCalls}"));
        }

        // Host, at the shutdown's deadline: the gate line shows the offline robot held still, dark and shut to doors; then
        // the doors open to it again and the wake clip plays from the shown shutdown pose with no plate and a full
        // reactor. The same write makes where the robot stands the transfer pose, which a client spawning the robot during
        // the wake snaps to; the generation stays, so no live client moves. The lamp stays off until the senses light it
        // after the wake.
        private void Reboot(double at)
        {
            string lamp = _lamp != null ? Flag(_lamp.enabled) : "-";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage gate robot={NetworkObjectId} phase=Shutdown speed={Planar(agent.velocity):F2} drift={Vector3.Distance(transform.position, _shutdownPosition):F3} senses=skipped lamp={lamp} doors={openDoorSpeedMultiplier:F2}"));
            openDoorSpeedMultiplier = enemyType.doorSpeedMultiplier;
            _rebooting = true;
            Type05State state = Type05ClipPlan.WithPools(State, 0f, _reactorMax);
            ShownPose(state, at, out Type05Clip fromClip, out float fromTime);
            state = Type05ClipPlan.BeginRebooting(state, at, fromClip, fromTime);
            Vector3 place = transform.position;
            state.TransferX = place.x;
            state.TransferY = place.y;
            state.TransferZ = place.z;
            state.TransferYaw = transform.eulerAngles.y;
            WritePhase(state);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] damage reboot robot={NetworkObjectId} cycle={_cycle} at={at:F3} plate={state.PlateHealth:F2} reactor={state.ReactorHealth:F2}/{_reactorMax:F2} clip={Type05ClipPlan.StateName(Type05Clip.Wake)} pose=({place.x:F2},{place.y:F2},{place.z:F2}) yaw={state.TransferYaw:F1} gen={state.TransferGeneration}"));
        }

        // Host, after UpdateDamage: a stun holds the robot where it stands with no senses and no step, its path kept;
        // its end lets a walking agent go again, and every other step stays stopped as it stood before the stun. Door
        // work ends at the stun's start. The line gives the stun's end on the clip clock, or - for an indefinite one.
        private bool UpdateStun(double clipNow)
        {
            StunEdge edge = this.TrackStun(ref _wasStunned);
            if (edge != StunEdge.None)
            {
                string recoverAt = edge == StunEdge.Started && stunnedIndefinitely <= 0
                    ? FormattableString.Invariant($"{clipNow + stunNormalizedTimer * enemyType.stunTimeMultiplier:F3}")
                    : "-";
                Plugin.Log.LogInfo($"[Type05] damage stun robot={NetworkObjectId} edge={edge} phase={State.Phase} recoverAt={recoverAt}");
            }

            if (edge == StunEdge.Started && DoorBusy)
                StunDoorWork(clipNow);
            if (_wasStunned)
            {
                this.HoldAgent();
                return true;
            }

            if (edge == StunEdge.Ended && _step == MotionStep.Walk)
                this.ReleaseAgent();
            return false;
        }

        // Host, once: vanilla's KillEnemyOnOwnerClient returns while canDie is false, so canDie opens for this one call.
        private void FinalKill()
        {
            _finalKill = true;
            _killCalls++;
            enemyType.canDie = true;
            try
            {
                KillEnemyOnOwnerClient();
            }
            finally
            {
                enemyType.canDie = false;
            }
        }

        // Every machine: the one real kill, at Dead, through vanilla's KillEnemy (which other mods hook). The host runs it
        // through the final-death gate; a client only once the host's snapshot says Dead. The body stays.
        public override void KillEnemy(bool destroy = false)
        {
            if (isEnemyDead)
                return;

            string machine = IsServer ? "host" : "client";
            bool open = IsServer ? _finalKill : State.Phase == Type05Phase.Dead;
            if (!open)
            {
                // A client reached by the kill before the Dead snapshot keeps it for that snapshot.
                bool deferred = !IsServer && State.Phase == Type05Phase.Dying;
                _killDeferred |= deferred;
                Plugin.Log.LogInfo(
                    $"[Type05] damage kill {(deferred ? "deferred" : "refused")} robot={NetworkObjectId} machine={machine} phase={State.Phase}");
                return;
            }

            Animator animator = creatureAnimator;
            // The controller has none of vanilla's death parameters.
            creatureAnimator = null;
            // Vanilla's KillEnemy returns while canDie is false; see FinalKill.
            enemyType.canDie = true;
            try
            {
                base.KillEnemy(false);
            }
            finally
            {
                enemyType.canDie = false;
                creatureAnimator = animator;
            }

            Plugin.Log.LogInfo(
                $"[Type05] damage killed robot={NetworkObjectId} machine={machine} killCalls={(IsServer ? _killCalls.ToString() : "-")}");
        }
    }
}
