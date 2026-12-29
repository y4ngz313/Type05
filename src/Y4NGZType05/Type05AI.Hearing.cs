using System;
using System.Text;
using Dissonance;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Host only, from the first heard noise or voice pulse to the despawn.
        private Type05HearingState _hearing;
        // A noise moved the clue or the search's point while the walk to the old one settled or held: FinishWalk walks
        // on to the new one.
        private bool _clueMoved;
        // Every machine: the rule time of the next check of the local player's speaking.
        private double _nextVoiceCheck;

        /// <summary>
        /// The robot that hears on this machine: the mind while it is spawned on the server and in a phase that hears
        /// (Type05DamageRules.Hears), else null. Type05Wake sets the mind only on the server.
        /// </summary>
        internal static Type05AI Listening
        {
            get
            {
                Type05AI mind = Type05Wake.Mind;
                return mind != null && mind.IsServer && mind.IsSpawned && Type05DamageRules.Hears(mind.State.Phase) ? mind : null;
            }
        }

        /// <summary>
        /// The robot players' noises go to on this machine: the listening robot, or the server's mind while its director
        /// runs in a phase that does not hear (the noise then only heats the director); else null.
        /// </summary>
        internal static Type05AI NoiseMind
        {
            get
            {
                Type05AI mind = Type05Wake.Mind;
                return mind != null && mind.IsServer && mind.IsSpawned
                    && (mind._directorRunning || Type05DamageRules.Hears(mind.State.Phase)) ? mind : null;
            }
        }

        /// <summary>
        /// Host: a player made a noise at position (metres, the source's own place); key is a dropped item's network
        /// object id. A player that is not controlled or is dead makes none. The noise heats the player's director
        /// record; a robot that hears throttles it and queues it for its next update.
        /// </summary>
        internal void HearPlayer(Type05NoiseSource source, PlayerControllerB player, Vector3 position, bool crouched, bool sprinting, ulong key)
        {
            StartOfRound round = StartOfRound.Instance;
            if (player == null || !player.isPlayerControlled || player.isPlayerDead || round == null)
                return;

            int slot = (int)player.playerClientId;
            if ((uint)slot >= (uint)round.allPlayerScripts.Length)
                return;

            Type05Noise noise = Type05NoiseTable.Describe(source, slot, ToPoint(position), crouched, sprinting).FromClient(player.actualClientId);
            Admit(round, source == Type05NoiseSource.Footstep ? noise.InShoes(Type05ArmoryBridge.StepNoiseShare(slot)) : noise, key);
        }

        /// <summary>Host: an explosion large enough to count, from no player; throttled and queued for the next update.</summary>
        internal void HearExplosion(Vector3 position)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round != null)
                Admit(round, Type05NoiseTable.Describe(Type05NoiseSource.Explosion, Type05State.NoTarget, ToPoint(position), false, false), 0UL);
        }

        /// <summary>
        /// The mind is set up and its senses exist: from the end of the first wake, or from a depletion during it while the
        /// robot keeps a ledger, until despawn.
        /// </summary>
        internal bool FirstWakeDone => _senses != null;

        /// <summary>
        /// Host: a melee hit on a dormant body at point, from no player, as loud as a hit beside the robot; throttled and
        /// queued for the next update. Nothing before the first wake is done.
        /// </summary>
        internal void HearBodyImpact(Vector3 point)
        {
            StartOfRound round = StartOfRound.Instance;
            if (FirstWakeDone && round != null)
                Admit(round, Type05NoiseTable.Describe(Type05NoiseSource.BodyImpact, Type05State.NoTarget, ToPoint(point), false, false), 0UL);
        }

        // A player's noise first heats their director record; a robot in a phase that does not hear stops there. Then
        // the source's throttle, then the queue UpdateSenses drains; nothing reacts here.
        private void Admit(StartOfRound round, in Type05Noise noise, ulong key)
        {
            double now = RuleNow;
            DirectorNoise(noise, now);
            if (!Type05DamageRules.Hears(State.Phase))
                return;

            Type05HearingState hearing = Hearing(round);
            if (!hearing.Throttle.Admit(noise, key, now))
            {
                IgnoreNoise(noise, now, Vector3.Distance(transform.position, ToVector(noise.Position)),
                    Type05Hearing.Range(noise.Loudness, noise.Kind, HearingSettings()), false, false, "throttled");
                return;
            }

            if (!hearing.Enqueue(noise) && hearing.NoiseLines.Allow(hearing.NoiseLineKey(noise.Source, noise.Slot), now))
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] sense noise robot {NetworkObjectId} at {now:F3} {noise.Source} slot {noise.Slot}: the queue already holds {Type05HearingState.QueueCapacity} noises; dropped"));
        }

        // The hearing state, made at the first noise or voice pulse with one entry per player slot; its line names the
        // layers the wall test hits.
        private Type05HearingState Hearing(StartOfRound round)
        {
            if (_hearing != null)
                return _hearing;

            _hearing = new Type05HearingState(round.allPlayerScripts.Length);
            int mask = round.collidersAndRoomMask;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense hearing start robot {NetworkObjectId} at {RuleNow:F3}: {_hearing.Slots} slots, wall mask {mask} ({LayerNames(mask)}), wall line ends {Type05SensesTuning.HearingWallRaise:F2} m above the noise"));
            return _hearing;
        }

        private static string LayerNames(int mask)
        {
            StringBuilder names = new StringBuilder();
            for (int layer = 0; layer < 32; layer++)
            {
                if ((mask & (1 << layer)) == 0)
                    continue;

                if (names.Length > 0)
                    names.Append(", ");
                names.Append(FormattableString.Invariant($"{layer} {LayerMask.LayerToName(layer)}"));
            }

            return names.ToString();
        }

        // Awake, the settings the last sense tick read; before the senses start, the config's.
        private Type05SensesSettings HearingSettings() => _senses != null ? _sensesSettings : Plugin.ModConfig.Senses;

        // Host, every frame before the sense tick and the motion step: the noises queued since the last frame, in order.
        // With no sense running a sleeping body may hear a noise first; the hunted or verified player's noise, once the
        // robot has had it (heard or ignored), may wake one. A hand-over ends the drain, and the rest wait for the new body.
        private void DrainNoises(double clipNow)
        {
            if (_hearing == null || StartOfRound.Instance == null)
                return;

            while (!_handoverWake && _hearing.TryDequeue(out Type05Noise noise))
            {
                if (SleeperHears(noise, clipNow))
                    continue;

                HearNoise(noise, clipNow);
                HuntedNoiseHandover(noise, clipNow);
            }
        }

        // One noise, in the addon's order: the range, the priority against the noise kept through the wake or the
        // investigation's (while hunting, only the hunted player's noise after the last sight counts), the wall, then the
        // wake's pending noise; past those tests it is a real stimulus for the hunt's trail, the search's clue or the clue
        // the robot investigates; those last two are sound evidence for the search memory.
        private void HearNoise(in Type05Noise noise, double clipNow)
        {
            double ruleNow = RuleNow;
            if (!Type05SightObservation.Finite(noise.Position) || !float.IsFinite(noise.Loudness))
            {
                IgnoreNoise(noise, ruleNow, float.NaN, float.NaN, false, false, "not finite");
                return;
            }

            Type05SensesSettings settings = HearingSettings();
            Vector3 position = ToVector(noise.Position);
            float range = Type05Hearing.Range(noise.Loudness, noise.Kind, settings);
            float distance = Vector3.Distance(transform.position, position);
            if (!Type05Hearing.CanHear(noise.Loudness, noise.Kind, noise.Extra, distance, false, settings))
            {
                IgnoreNoise(noise, ruleNow, distance, range, false, false,
                    noise.Extra && !settings.ExtraNoises ? "extra noises off"
                    : noise.Kind == Type05RangeKind.Voice && settings.VoiceHearingRange <= 0f ? "voice off" : "out of range");
                return;
            }

            string hunting = State.SensePhase == Type05SensePhase.Hunting ? HuntIgnores(noise, ruleNow) : null;
            if (hunting != null)
            {
                IgnoreNoise(noise, ruleNow, distance, range, false, false, hunting);
                return;
            }

            if (_senses == null ? _hearing.Pending.Active && noise.Loudness < _hearing.Pending.Noise.Loudness : _senses.NoiseOutranked(noise.Loudness))
            {
                IgnoreNoise(noise, ruleNow, distance, range, false, false,
                    _senses == null ? "quieter than the pending noise" : _senses.Verifying ? "verifying" : "quieter than the investigation's noise");
                return;
            }

            bool wall = Physics.Linecast(SightEye.position, position + Vector3.up * Type05SensesTuning.HearingWallRaise,
                StartOfRound.Instance.collidersAndRoomMask, QueryTriggerInteraction.Ignore);
            if (!Type05Hearing.CanHear(noise.Loudness, noise.Kind, noise.Extra, distance, wall, settings))
            {
                IgnoreNoise(noise, ruleNow, distance, range, true, wall, "behind a wall");
                return;
            }

            if (_senses == null)
            {
                if (State.Phase != Type05Phase.Waking)
                {
                    IgnoreNoise(noise, ruleNow, distance, range, true, wall, "asleep");
                    return;
                }

                // The priority check above refused a quieter noise, so the wake keeps this one.
                Type05PendingNoise.Offer(ref _hearing.Pending, noise, range, distance, wall);
                LogNoise(noise, ruleNow, distance, range, true, wall, "Pending");
                return;
            }

            DirectorStimulus(ruleNow);
            EndAmbush("noise", ruleNow);
            Type05Point clue = BuildClue(noise.Position, range, settings, ruleNow);
            if (State.SensePhase == Type05SensePhase.Hunting)
            {
                HearTrail(noise, clue, ruleNow, distance, range, wall);
                return;
            }

            if (State.SensePhase == Type05SensePhase.Searching)
            {
                LogNoise(noise, ruleNow, distance, range, true, wall, "Search clue");
                HeardEvidence(noise, clue, settings.ExtraNoises, ruleNow);
                SearchClue("noise", noise.Slot, noise.HasClient, noise.ClientId, clue, clipNow);
                return;
            }

            // The priority check above refused what the mind would ignore, so the offer starts or replaces.
            Type05ClueOffer offer = _senses.OfferNoise(noise.Slot, clue, noise.Loudness, ruleNow);
            LogNoise(noise, ruleNow, distance, range, true, wall, offer.ToString());
            HeardEvidence(noise, clue, settings.ExtraNoises, ruleNow);
            EnterNoise(offer, noise.Slot, clue, clipNow, ruleNow);
        }

        // A heard clue is sound evidence at its point, by the noise's loudness, with SearchTactics and
        // InvestigationMemory on.
        private void HeardEvidence(in Type05Noise noise, Type05Point clue, bool extraNoises, double ruleNow)
        {
            Type05Config config = Plugin.ModConfig;
            if (config.SearchTactics.Value && config.InvestigationMemory.Value)
                _memory.Observe(_world, clue, Type05Certainty.Sound, noise.Loudness, extraNoises, ruleNow);
        }

        // An ignored noise's line, at most one per source and slot per second.
        private void IgnoreNoise(in Type05Noise noise, double ruleNow, float distance, float range, bool wallTested, bool wall, string reason)
        {
            if (_hearing.NoiseLines.Allow(_hearing.NoiseLineKey(noise.Source, noise.Slot), ruleNow))
                LogNoise(noise, ruleNow, distance, range, wallTested, wall, "Ignored (" + reason + ")");
        }

        private void LogNoise(in Type05Noise noise, double ruleNow, float distance, float range, bool wallTested, bool wall, string outcome)
        {
            Type05Point p = noise.Position;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense noise robot {NetworkObjectId} at {ruleNow:F3} {noise.Source} slot {noise.Slot} at ({p.X:F2}, {p.Y:F2}, {p.Z:F2}): loudness {noise.Loudness:F2}, distance {distance:F2} m, range {range:F2} m, wall {LineText(!wall, wallTested)}: {outcome}"));
        }

        // The place the robot takes a heard noise to be: RawHeardPosition with the robot's Random and the noise's
        // unreduced range, the nearest NavMesh point to a place it offset, then ChooseClue. The clue line shows each.
        private Type05Point BuildClue(Type05Point position, float range, in Type05SensesSettings settings, double ruleNow)
        {
            Type05Point raw = Type05Hearing.RawHeardPosition(ToPoint(transform.position), position, range, settings, _random, out bool offset);
            bool navFound = false;
            Type05Point nav = default;
            if (offset && NavMesh.SamplePosition(ToVector(raw), out NavMeshHit hit, Type05BodyTuning.Metres(Type05SensesTuning.ClueSnapUnits),
                    agent.areaMask))
            {
                navFound = true;
                nav = ToPoint(hit.position);
            }

            Type05Point clue = Type05Hearing.ChooseClue(position, offset, navFound, nav);
            string navmesh = !offset ? "not asked" : navFound ? FormattableString.Invariant($"found ({nav.X:F2}, {nav.Y:F2}, {nav.Z:F2})") : "none";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense noise clue robot {NetworkObjectId} at {ruleNow:F3}: true ({position.X:F2}, {position.Y:F2}, {position.Z:F2}), raw ({raw.X:F2}, {raw.Y:F2}, {raw.Z:F2}) offset {Flag(offset)}, navmesh {navmesh}, clue ({clue.X:F2}, {clue.Y:F2}, {clue.Z:F2})"));
            return clue;
        }

        // A clue the mind took from a noise (offer Started or Replaced): the clue's presentation, then a new
        // investigation stops the robot to stand and a replacement redirects a walk to the old clue.
        private void EnterNoise(Type05ClueOffer offer, int slot, Type05Point clue, double clipNow, double ruleNow)
        {
            PresentClue(offer, slot, clue, ruleNow);
            if (offer == Type05ClueOffer.Started)
                StopForSense(SenseNext.Stand, "noise", clipNow);
            else
                RedirectClueWalk(clipNow);
        }

        // A noise replaced the clue; no new stop. Standing, turning back to the stand or stopping for another sense,
        // the investigation's next step walks to the newest clue; a walk to the old clue turns to the new one.
        private void RedirectClueWalk(double clipNow)
        {
            if (_senseMove != SenseMove.Walk || _walkDropped != SenseNext.None)
                return;

            if (_step == MotionStep.Settle || _step == MotionStep.Hold)
            {
                _clueMoved = true;
                LogRedirect("the walk ends first, then walks on to it");
                return;
            }

            bool routed = RouteTo(ToVector(_senses.Clue)) == NavMeshPathStatus.PathComplete;
            if (_step == MotionStep.Walk)
            {
                bool applied = routed && agent.isOnNavMesh && agent.SetPath(_path);
                LogRedirect(applied ? "route complete, walking on" : routed ? "path refused" : "route none");
                if (!applied)
                {
                    StepInvestigation(clipNow, true);
                    return;
                }

                double ruleNow = RuleNow;
                _cornerCursor = 1;
                _cornerFactor = 1f;
                _cornerSampleAt = ruleNow;
                _deadline = ruleNow + Type05Gait.ApproachDeadline(Vector3.Distance(transform.position, _stop), _walkSpeed);
                return;
            }

            if (!routed)
            {
                LogRedirect("route none");
                StepInvestigation(clipNow, true);
                return;
            }

            _wantedYaw = LegHeading();
            LogRedirect(FormattableString.Invariant($"route complete, heading {_wantedYaw:F1}"));
        }

        private void LogRedirect(string what)
        {
            Vector3 clue = ToVector(_senses.Clue);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense investigate redirect robot {NetworkObjectId} at {RuleNow:F3}: clue ({clue.x:F2}, {clue.y:F2}, {clue.z:F2}) {Vector3.Distance(transform.position, clue):F2} m away, step {_step}: {what}"));
        }

        // After the wake clip, before the first stop: a noise heard during the clip starts the first investigation,
        // with a fresh stop from now. Its clue is drawn now, from the range it was heard at and the current settings.
        private bool StartPendingNoise(double start)
        {
            if (_hearing == null || !_hearing.Pending.Active)
                return false;

            Type05Noise noise = _hearing.Pending.Noise;
            float range = _hearing.Pending.Range;
            float distance = _hearing.Pending.Distance;
            bool wall = _hearing.Pending.Wall;
            _hearing.Pending = default;
            double ruleNow = RuleNow;
            Type05Point clue = BuildClue(noise.Position, range, _sensesSettings, ruleNow);
            // A mind that has just started neither investigates nor verifies, so the offer starts the investigation.
            Type05ClueOffer offer = _senses.OfferNoise(noise.Slot, clue, noise.Loudness, ruleNow);
            LogNoise(noise, ruleNow, distance, range, true, wall, offer.ToString());
            EnterNoise(offer, noise.Slot, clue, start, ruleNow);
            return true;
        }

        // Every machine, every VoiceReportSeconds while the robot is spawned and not dormant: whether the local
        // player speaks, read from the voice chat as vanilla reads it. The host hears its own player; a client
        // reports a pulse.
        private void UpdateVoice()
        {
            if (!IsSpawned || State.Phase == Type05Phase.Dormant)
                return;

            double now = RuleNow;
            if (now < _nextVoiceCheck)
                return;

            _nextVoiceCheck = now + Type05SensesTuning.VoiceReportSeconds;
            GameNetworkManager game = GameNetworkManager.Instance;
            PlayerControllerB local = game != null ? game.localPlayerController : null;
            StartOfRound round = StartOfRound.Instance;
            DissonanceComms comms = round != null ? round.voiceChatModule : null;
            if (local == null || !local.isPlayerControlled || local.isPlayerDead || comms == null || comms.IsMuted || !comms.enabled)
                return;

            VoicePlayerState speaker = comms.FindPlayer(comms.LocalPlayerName);
            if (speaker == null || !speaker.IsSpeaking)
                return;

            if (IsServer)
                AcceptVoice(NetworkManager.LocalClientId);
            else
                ReportVoiceServerRpc();
        }

        // Where a player's voice is heard: his feet, given with his gameplay camera so the rule picks the feet.
        private static Type05Point VoicePoint(PlayerControllerB player)
        {
            Vector3 feet = player.transform.position;
            Vector3 head = player.gameplayCamera != null ? player.gameplayCamera.transform.position : feet + Vector3.up * 1.5f;
            return Type05Hearing.VoicePosition(ToPoint(feet), ToPoint(head));
        }

        [ServerRpc(RequireOwnership = false)]
        private void ReportVoiceServerRpc(ServerRpcParams rpcParams = default)
        {
            AcceptVoice(rpcParams.Receive.SenderClientId);
        }

        // Host: one voice pulse from client sender. A robot that does not listen only gives the voice of a controlled,
        // living player the sender owns to its director as heat; it reaches no hearing. Then the gate checks that this
        // robot listens and that the sender owns a controlled, living player; a refusal is logged through its line
        // gate, an accepted pulse is that player's voice at their feet.
        private void AcceptVoice(ulong sender)
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return;

            PlayerControllerB[] players = round.allPlayerScripts;
            int slot = round.ClientPlayerList.TryGetValue(sender, out int listed) ? listed : Type05State.NoTarget;
            PlayerControllerB player = (uint)slot < (uint)players.Length ? players[slot] : null;
            bool found = player != null;
            bool listening = Listening == this;
            if (!listening && _directorRunning && found && player.isPlayerControlled && !player.isPlayerDead
                && VictimRpc.SenderOwnsSlot(sender, player))
                DirectorNoise(Type05NoiseTable.Describe(Type05NoiseSource.Voice, slot, VoicePoint(player), false, false)
                    .FromClient(player.actualClientId), RuleNow);

            // A robot that does not listen and has never heard keeps no hearing state for a voice pulse.
            if (_hearing == null && !listening)
                return;

            Type05HearingState hearing = Hearing(round);
            double now = RuleNow;
            Type05VoiceVerdict verdict = hearing.Voice.Decide(listening, found, slot, found && player.isPlayerControlled,
                found && player.isPlayerDead, VictimRpc.SenderOwnsSlot(sender, player), sender, now);
            if (verdict == Type05VoiceVerdict.Accepted)
            {
                HearPlayer(Type05NoiseSource.Voice, player, ToVector(VoicePoint(player)), false, false, 0UL);
                return;
            }

            if (hearing.VoiceLines.Allow(hearing.VoiceLineKey(verdict, slot), now))
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] sense voice refused robot {NetworkObjectId} at {now:F3} client {sender} slot {slot}: {verdict}"));
        }
    }
}
