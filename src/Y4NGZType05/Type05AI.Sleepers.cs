using System;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Hits one sleeping body's sight or wall line reads at once.
        private const int BodyHitCapacity = 16;

        // One slot's last read by the proximity check: the client in the slot then, their feet and the rule time.
        private struct ProximityTrack
        {
            public bool Known;
            public ulong Client;
            public Type05Point Feet;
            public double At;
        }

        // Host, made with the ledger: the rays from a sleeping body, and the hearing and route tests the rules call back
        // with the noise they test (its settings, and the last listener's distance and wall for the choose line).
        private RaycastHit[] _bodyHits;
        private Func<int, bool> _bodyHears;
        private Func<int, bool> _bodyReaches;
        private Type05Noise _heardNoise;
        private Type05SensesSettings _heardSettings;
        private float _heardDistance;
        private bool _heardWall;

        // The proximity wake (rule clock): the next check, the body and player pair it holds and each slot's last read.
        private double _proximityCheckAt;
        private Type05Dwell _proximityDwell;
        private ProximityTrack[] _proximityTracks;

        // The ambush (rule clock): live from its commit to its end, with its deadline, the earliest next ambush and the
        // point it watches; the hold owns the stand from the wake's end until the ambush ended and its own turn is done.
        private bool _ambushLive;
        private bool _ambushHolding;
        private double _ambushUntil;
        private double _nextAmbushAt = double.NegativeInfinity;
        private Vector3 _ambushWatch;

        // Made with the ledger, once per robot.
        private void StartSleeperSenses()
        {
            StartOfRound round = StartOfRound.Instance;
            _bodyHits = new RaycastHit[BodyHitCapacity];
            _proximityTracks = new ProximityTrack[round != null ? round.allPlayerScripts.Length : 0];
            _bodyHears = BodyHears;
            _bodyReaches = BodyReaches;
        }

        // The sleeping bodies sense once the first wake is done and the mind keeps a ledger.
        private bool SleepersSense => FirstWakeDone && _ledger != null && _ledger.Ready;

        private static bool WorkPhase(Type05Phase phase) =>
            phase == Type05Phase.Idle || phase == Type05Phase.Walking || phase == Type05Phase.Turning || phase == Type05Phase.Working;

        // The robot's eye from its feet, in its own heading: the offset a sleeping body's eye has from its pose.
        private Vector3 EyeOffset() => Quaternion.Euler(0f, -transform.eulerAngles.y, 0f) * (SightEye.position - transform.position);

        // A sleeping body's eye: its record pose plus the robot's eye offset turned to the record yaw.
        private static Vector3 BodyEye(in Type05BodyState shown, Vector3 eyeOffset) =>
            new Vector3(shown.X, shown.Y, shown.Z) + Quaternion.Euler(0f, shown.Yaw, 0f) * eyeOffset;

        // The line from a sleeping body's eye to a point crosses nothing solid in mask but the body's own prop.
        private bool BodyLineClear(int body, Vector3 from, Vector3 to, int mask)
        {
            Vector3 ray = to - from;
            float length = ray.magnitude;
            if (!(length > 0f))
                return true;

            Transform prop = Type05Body.TryGet(body, out Type05Body found) ? found.transform : null;
            int count = Physics.RaycastNonAlloc(from, ray / length, _bodyHits, length, mask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (prop == null || !_bodyHits[i].collider.transform.IsChildOf(prop))
                    return false;
            }

            return true;
        }

        // Whether the listener at ledger index i hears _heardNoise: the robot from its feet and ears, a sleeping body from
        // its record pose and eye; the wall line ends HearingWallRaise above the noise, as the robot's own does.
        private bool BodyHears(int i)
        {
            Vector3 source = ToVector(_heardNoise.Position);
            bool current = i == _ledger.Current;
            if (current)
            {
                _heardDistance = Vector3.Distance(transform.position, source);
            }
            else
            {
                ref readonly Type05BodyState shown = ref _ledger.Record(i).Shown;
                _heardDistance = Vector3.Distance(new Vector3(shown.X, shown.Y, shown.Z), source);
            }

            _heardWall = false;
            Type05Noise noise = _heardNoise;
            if (!Type05Hearing.CanHear(noise.Loudness, noise.Kind, noise.Extra, _heardDistance, false, _heardSettings))
                return false;

            Vector3 raised = source + Vector3.up * Type05SensesTuning.HearingWallRaise;
            int mask = StartOfRound.Instance.collidersAndRoomMask;
            _heardWall = current
                ? Physics.Linecast(SightEye.position, raised, mask, QueryTriggerInteraction.Ignore)
                : !BodyLineClear(i, BodyEye(_ledger.Record(i).Shown, EyeOffset()), raised, mask);
            return Type05Hearing.CanHear(noise.Loudness, noise.Kind, noise.Extra, _heardDistance, _heardWall, _heardSettings);
        }

        // A sleeping body at ledger index i has a complete route to _heardNoise.
        private bool BodyReaches(int i)
        {
            ref readonly Type05BodyState shown = ref _ledger.Record(i).Shown;
            return _world.PathLength(new Type05Point(shown.X, shown.Y, shown.Z), _heardNoise.Position, out _);
        }

        /// <summary>
        /// Host, each queued noise before the robot hears it, with no sense running and the robot Idle, Walking, Turning
        /// or Working: the nearest listener inside the noise's range that hears it through the walls, the robot or a
        /// sleeping body. A sleeping body takes the mind and the noise, which its wake investigates; when the hand-over
        /// is refused nobody hears the noise. False leaves the noise to the robot. A hit on a dormant body is the robot's
        /// alone.
        /// </summary>
        private bool SleeperHears(in Type05Noise noise, double clipNow)
        {
            if (!SleepersSense || noise.Source == Type05NoiseSource.BodyImpact || State.SensePhase != Type05SensePhase.None
                || !WorkPhase(State.Phase) || !Type05SightObservation.Finite(noise.Position) || !float.IsFinite(noise.Loudness))
                return false;

            Type05SensesSettings settings = HearingSettings();
            float range = Type05Hearing.Range(noise.Loudness, noise.Kind, settings);
            _heardNoise = noise;
            _heardSettings = settings;
            int body = Type05HandoverRules.PickHearer(_ledger, noise.Position, ToPoint(transform.position), range, clipNow,
                _handoverIndices, _handoverSquared, _bodyHears);
            if (body < 0 || body == _ledger.Current)
                return false;

            double ruleNow = RuleNow;
            float current = Vector3.Distance(transform.position, ToVector(noise.Position));
            LogChoose(Type05HandoverKind.Sound, body, ruleNow, FormattableString.Invariant(
                $"source {noise.Source}, current distance {current:F2}, candidate distance {_heardDistance:F2}, wall {Flag(_heardWall)}"));
            if (TryHandover(Type05HandoverKind.Sound, body, ruleNow, clipNow))
            {
                _hasHandoverNoise = true;
                _handoverNoise = noise;
            }
            else
            {
                IgnoreNoise(noise, ruleNow, current, range, false, false, "a sleeping body heard it; the hand-over was refused");
            }

            return true;
        }

        /// <summary>
        /// Host, after the robot has had a noise (heard or ignored) while hunting or verifying, outside an attack or a wake
        /// and once the last transfer is TransferGap old: the hunted or verified player's own noise wakes the nearest
        /// sleeping body within HuntedNoiseScale of the proximity radius that hears it, stands strictly inside the
        /// advantage share of the robot's squared distance to it and has a complete route to it. The body takes the mind
        /// and the noise.
        /// </summary>
        private void HuntedNoiseHandover(in Type05Noise noise, double clipNow)
        {
            if (!SleepersSense || !noise.HasClient || noise.Source == Type05NoiseSource.BodyImpact)
                return;

            Type05SensePhase sense = State.SensePhase;
            bool target = sense == Type05SensePhase.Hunting
                ? _hunt.Active && noise.Slot == _hunt.Slot && noise.ClientId == _hunt.ClientId
                : sense == Type05SensePhase.Verifying && noise.Slot == _senses.VerifySlot && noise.ClientId == _senses.VerifyClientId;
            Type05Phase phase = State.Phase;
            double ruleNow = RuleNow;
            if (!target || phase == Type05Phase.Attacking || phase == Type05Phase.Waking || !Type05HandoverRules.GapOver(_lastTransferAt, ruleNow)
                || !Type05SightObservation.Finite(noise.Position) || !float.IsFinite(noise.Loudness))
                return;

            _heardNoise = noise;
            _heardSettings = HearingSettings();
            float leaderSquared = (transform.position - ToVector(noise.Position)).sqrMagnitude;
            int body = Type05HandoverRules.HuntedNoiseCandidate(_ledger, noise.Position, Plugin.ModConfig.ProximityWake.Value, leaderSquared,
                clipNow, _bodyHears, _bodyReaches);
            if (body < 0)
                return;

            // The rule may have tested other bodies after the winner: the winner's distance and wall again, for the line.
            BodyHears(body);
            LogChoose(Type05HandoverKind.HuntedSound, body, ruleNow, FormattableString.Invariant(
                $"source {noise.Source}, current distance {Mathf.Sqrt(leaderSquared):F2}, candidate distance {_heardDistance:F2}, wall {Flag(_heardWall)}"));
            if (TryHandover(Type05HandoverKind.HuntedSound, body, ruleNow, clipNow))
            {
                _hasHandoverNoise = true;
                _handoverNoise = noise;
            }
        }

        /// <summary>
        /// Host, every ProximityTick after the first wake, outside an attack or a wake and once the last transfer is
        /// TransferGap old: the sleeping body nearest a player it has a line to and notices, strictly inside ProximityWake
        /// and the advantage share of the robot's own squared distance to them (feet to feet), held as the same pair for
        /// Dwell, wakes for that player when it has a complete route to their feet; the player is the target its wake
        /// carries. While hunting or verifying only that target counts, else every player the senses may target.
        /// </summary>
        private bool ProximityHandover(double ruleNow, double clipNow)
        {
            if (!SleepersSense || ruleNow < _proximityCheckAt)
                return false;

            _proximityCheckAt = ruleNow + Type05HandoverTuning.ProximityTick;
            Type05Phase phase = State.Phase;
            StartOfRound round = StartOfRound.Instance;
            if (round == null || phase == Type05Phase.Attacking || phase == Type05Phase.Waking
                || !Type05HandoverRules.GapOver(_lastTransferAt, ruleNow))
                return false;

            Type05SensePhase sense = State.SensePhase;
            bool onlyTarget = sense == Type05SensePhase.Hunting || sense == Type05SensePhase.Verifying;
            int targetSlot = sense == Type05SensePhase.Hunting ? (_hunt.Active ? _hunt.Slot : Type05State.NoTarget) : _senses.VerifySlot;
            ulong targetClient = sense == Type05SensePhase.Hunting ? _hunt.ClientId : _senses.VerifyClientId;
            PlayerControllerB[] players = round.allPlayerScripts;
            int mask = round.collidersAndRoomMaskAndDefault;
            float radius = Plugin.ModConfig.ProximityWake.Value;
            Vector3 robotFeet = transform.position;
            Vector3 eyeOffset = EyeOffset();
            int best = -1;
            int bestSlot = Type05State.NoTarget;
            ulong bestClient = 0UL;
            float bestSquared = float.PositiveInfinity;
            float bestLeader = 0f;
            Vector3 bestFeet = default;
            int slots = Math.Min(players.Length, _proximityTracks.Length);
            for (int slot = 0; slot < slots; slot++)
            {
                PlayerControllerB player = players[slot];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead)
                {
                    _proximityTracks[slot].Known = false;
                    continue;
                }

                ulong client = player.actualClientId;
                Vector3 feet = player.transform.position;
                float speed = ProximitySpeed(slot, client, feet, ruleNow);
                if ((onlyTarget && (slot != targetSlot || client != targetClient)) || !CatchTargetable(slot, player))
                    continue;

                if (player.gameplayCamera == null)
                    continue;
                Transform camera = player.gameplayCamera.transform;
                Vector3 eyes = camera.position;
                float leaderSquared = (feet - robotFeet).sqrMagnitude;
                bool probed = false;
                bool hidden = false;
                for (int body = 0; body < _ledger.Count; body++)
                {
                    if (!_ledger.Eligible(body, clipNow))
                        continue;

                    ref readonly Type05BodyState shown = ref _ledger.Record(body).Shown;
                    float squared = (feet - new Vector3(shown.X, shown.Y, shown.Z)).sqrMagnitude;
                    if (!Type05HandoverRules.ProximityCandidate(squared, leaderSquared, radius, bestSquared))
                        continue;

                    if (!probed)
                    {
                        // A line from the camera to itself is clear, so false means a vanilla sight patch hides the player.
                        hidden = !CheckLineOfSightForPosition(eyes, SightCallWidth, int.MaxValue, -1f, camera);
                        probed = true;
                    }

                    Vector3 eye = BodyEye(shown, eyeOffset);
                    bool line = !hidden && BodyLineClear(body, eye, eyes, mask);
                    bool notices = line && Type05HandoverRules.Notices(Mathf.Sqrt(squared), player.isCrouching, speed,
                        BodySees(eye, shown.Yaw, feet, eyes, line));
                    if (notices && HiddenByGear(player))
                    {
                        hidden = true;
                        line = notices = false;
                    }
                    if (!Type05HandoverRules.ProximityPair(squared, leaderSquared, radius, bestSquared, line, notices))
                        continue;

                    best = body;
                    bestSlot = slot;
                    bestClient = client;
                    bestSquared = squared;
                    bestLeader = leaderSquared;
                    bestFeet = feet;
                }
            }

            if (best < 0)
            {
                _proximityDwell.Clear();
                return false;
            }

            if (!_proximityDwell.Update(best, bestSlot, bestClient, ruleNow))
                return false;

            ref readonly Type05BodyState pose = ref _ledger.Record(best).Shown;
            if (!_world.PathLength(new Type05Point(pose.X, pose.Y, pose.Z), ToPoint(bestFeet), out _))
            {
                Reject(Type05HandoverKind.Proximity, HandoverReject.NoCompletePath, ruleNow);
                return false;
            }

            double dwell = ruleNow - _proximityDwell.Since;
            _proximityDwell.Clear();
            LogChoose(Type05HandoverKind.Proximity, best, ruleNow, FormattableString.Invariant(
                $"slot {bestSlot} client {bestClient}, distance {Mathf.Sqrt(bestSquared):F2}, advantage {bestSquared / bestLeader:F2}, dwell {dwell:F2}"));
            if (!TryHandover(Type05HandoverKind.Proximity, best, ruleNow, clipNow))
                return false;

            _hasCarriedTarget = true;
            _carriedTargetSlot = bestSlot;
            _carriedTargetClient = bestClient;
            _carriedTargetPoint = bestFeet;
            return true;
        }

        // The player's speed on the flat since the proximity check last read the same client in the slot, 0 without
        // such a read; this read is kept for the next.
        private float ProximitySpeed(int slot, ulong client, Vector3 feet, double ruleNow)
        {
            ref ProximityTrack track = ref _proximityTracks[slot];
            Type05Point point = ToPoint(feet);
            float speed = 0f;
            if (track.Known && track.Client == client)
                Type05SightObservation.TryPlanarSpeed(track.Feet, track.At, point, ruleNow, out speed);
            track.Known = true;
            track.Client = client;
            track.Feet = point;
            track.At = ruleNow;
            return speed;
        }

        // The sight rule's answer (Visible: the sight range, the central view and the eye line) for a player seen from a
        // sleeping body's eye facing yaw, its eye line already cast.
        private bool BodySees(Vector3 eye, float yaw, Vector3 feet, Vector3 eyes, bool eyeLine)
        {
            float radians = yaw * Mathf.Deg2Rad;
            float x = Mathf.Sin(radians);
            float z = Mathf.Cos(radians);
            if (!Type05SightObservation.TryView(ToPoint(eye), x, 0f, z, x, 0f, z, ToPoint(0.5f * (feet + eyes)), false, out Type05SightSample sample))
                return false;

            Type05SightObservation.SetLines(ref sample, false, eyeLine, false);
            return Type05Sight.Visible(sample, _sensesSettings);
        }

        // A carried target the new body sees: its read enters the senses and the reaction a seen player gets follows, the
        // scan or the hunt as the verify rule decides; a read the senses refuse searches at the carried point.
        private void ResumeSighting(int slot, ulong client, in TargetReadout target, Vector3 carriedPoint, double ruleNow, double clipNow)
        {
            float distance = Vector3.Distance(transform.position, target.Feet);
            if (!_senses.Observe(slot, target.Sample, ToPoint(target.Feet), distance))
            {
                BeginSearch(Type05State.NoTarget, client, carriedPoint, "handover", false, clipNow);
                return;
            }

            Type05SightReaction reaction = Type05Verify.Decide(distance, _senses.IsIdentified(slot), _senses.RecentHunt, true, out bool identify);
            React(reaction == Type05SightReaction.Scan ? Type05SenseCue.Scan : Type05SenseCue.Hunt, slot, identify, clipNow, ruleNow);
        }

        /// <summary>
        /// Host, at a real search's check every CheckSeconds, with Ambush, SearchTactics and PredictiveSearch on, outside a
        /// hurt or a wake, once the cooldown and AmbushMinSinceTransfer since the last transfer have passed: the memory's
        /// last observation of the fleeing player predicts where they run, and of the nearest bodies that fit ahead of them
        /// (at most AmbushCandidates) the first whose complete route there saves AmbushSaving on the robot's takes the mind
        /// to wait there. The search ends without a cold trail; the hunt mind keeps what it knew.
        /// </summary>
        private bool AmbushHandover(double ruleNow, double clipNow)
        {
            Type05Config config = Plugin.ModConfig;
            Type05Phase phase = State.Phase;
            if (!config.Ambush.Value || !config.SearchTactics.Value || !config.PredictiveSearch.Value || phase == Type05Phase.Hurt
                || phase == Type05Phase.Waking || !Type05HandoverRules.AmbushDue(ruleNow, _nextAmbushAt, _lastTransferAt))
                return false;

            float vx = _memory.ObservationVelocityX;
            float vz = _memory.ObservationVelocityZ;
            Type05Point observed = _memory.ObservationPoint;
            if (!Type05HandoverRules.Prediction(_memory.HasObservation, observed, _memory.HasObservationVelocity, vx, vz, _memory.ObservationTime,
                    ruleNow, out Type05Point predicted)
                || Refused(Type05HandoverKind.Ambush, ruleNow, clipNow))
                return false;

            int count = Type05HandoverRules.Gather(_ledger, predicted, Type05HandoverTuning.AmbushRadius, clipNow, _handoverIndices, _handoverSquared);
            bool currentComplete = _world.PathLength(ToPoint(transform.position), predicted, out float currentLength);
            bool anyComplete = false;
            int weighed = 0;
            for (int k = 0; k < count && weighed < Type05HandoverTuning.AmbushCandidates; k++)
            {
                int body = _handoverIndices[k];
                ref readonly Type05BodyState shown = ref _ledger.Record(body).Shown;
                Type05Point point = new Type05Point(shown.X, shown.Y, shown.Z);
                if (!Type05HandoverRules.AmbushFits(point, predicted, observed, vx, vz))
                    continue;

                weighed++;
                bool complete = _world.PathLength(point, predicted, out float length);
                anyComplete |= complete;
                if (!Type05HandoverRules.AmbushSaves(currentComplete, currentLength, complete, length))
                    continue;

                double until = ruleNow + Type05HandoverTuning.AmbushWait;
                double next = ruleNow + Type05HandoverTuning.AmbushCooldown;
                string saving = currentComplete ? FormattableString.Invariant($"{currentLength - length:F2}") : "none";
                LogChoose(Type05HandoverKind.Ambush, body, ruleNow, FormattableString.Invariant(
                    $"observed at {_memory.ObservationTime:F3}, prediction ({predicted.X:F2}, {predicted.Y:F2}, {predicted.Z:F2}), saving {saving}, wait until {until:F3}, next ambush {next:F3}"));
                if (!TryHandover(Type05HandoverKind.Ambush, body, ruleNow, clipNow))
                    return false;

                _ambushLive = true;
                _ambushUntil = until;
                _nextAmbushAt = next;
                _ambushWatch = ToVector(predicted);
                _handoverSearching = false;
                _senses.Outcome(Type05State.NoTarget, false, false);
                LogSearchEnd("ambush", "ambush", ruleNow);
                return true;
            }

            Reject(Type05HandoverKind.Ambush,
                weighed == 0 ? HandoverReject.NoCandidate : anyComplete ? HandoverReject.EqualOrLonger : HandoverReject.NoCompletePath, ruleNow);
            return false;
        }

        // The wake after an ambush's commit ends: the wait begins where the body stands.
        private void BeginAmbushHold(double ruleNow, double clipNow)
        {
            LogAmbush("begin", "transfer", ruleNow);
            _ambushHolding = true;
            StandForSense(clipNow);
        }

        /// <summary>
        /// Host, every frame of the ambush's hold: the deadline (expired), Ambush or SearchTactics turned off (disabled), a
        /// sense the senses began (sight), door work (door) or the work loop taking the step (work) ends the wait; until
        /// then the robot stands, turning toward the watched point when AmbushTurn asks, else looking just above it. A
        /// noise, a transfer, damage and the body's removal end the ambush where they happen. Once the ambush ended, the
        /// hold stays while the ambush's own turn runs (a clip or smooth turn of a sense's turn with no sense running),
        /// then leaves the stand for work when nothing else took it. True when the frame's step was taken here.
        /// </summary>
        private bool UpdateAmbush(double ruleNow, double clipNow)
        {
            if (!_ambushHolding)
                return false;

            if (_ambushLive)
            {
                Type05Config config = Plugin.ModConfig;
                string end = ruleNow >= _ambushUntil ? "expired"
                    : !config.Ambush.Value || !config.SearchTactics.Value ? "disabled"
                    : State.SensePhase != Type05SensePhase.None ? "sight"
                    : DoorBusy ? "door"
                    : _step != MotionStep.SenseStand && _senseMove != SenseMove.Turn ? "work"
                    : null;
                if (end == null)
                    return _step == MotionStep.SenseStand && WatchAmbush(clipNow);

                EndAmbush(end, ruleNow);
            }

            bool sensing = State.SensePhase != Type05SensePhase.None;
            if (!sensing && _senseMove == SenseMove.Turn && (_step == MotionStep.Turn || _step == MotionStep.SmoothTurn))
                return false;

            _ambushHolding = false;
            if (_step != MotionStep.SenseStand || sensing)
                return false;

            StartWork(clipNow);
            return true;
        }

        // The standing wait: a turn toward the watched point through the turn clips, or the look AmbushLookHeight above it.
        private bool WatchAmbush(double clipNow)
        {
            Vector3 offset = _ambushWatch - transform.position;
            float yaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            if (Type05HandoverRules.AmbushTurn(Mathf.Sqrt(offset.x * offset.x + offset.z * offset.z), Mathf.DeltaAngle(transform.eulerAngles.y, yaw)))
            {
                _wantedYaw = yaw;
                _senseMove = SenseMove.Turn;
                ContinueTurn(clipNow);
                return true;
            }

            Vector3 look = _ambushWatch + Vector3.up * Type05HandoverTuning.AmbushLookHeight;
            Type05State state = State;
            if (!state.HasLookTarget || state.LookX != look.x || state.LookY != look.y || state.LookZ != look.z)
                WriteLook(Type05ClipPlan.WithLook(state, true, look.x, look.y, look.z));
            return false;
        }

        // A live ambush ends for reason; its hold lets the stand go once the ambush's own turn is done.
        private void EndAmbush(string reason, double ruleNow)
        {
            if (!_ambushLive)
                return;

            _ambushLive = false;
            LogAmbush("end", reason, ruleNow);
        }

        private void LogAmbush(string what, string reason, double ruleNow)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover ambush robot {NetworkObjectId} at {ruleNow:F3} gen {_ledger.Generation}: {what}, reason {reason}, watch ({_ambushWatch.x:F2}, {_ambushWatch.y:F2}, {_ambushWatch.z:F2}), until {_ambushUntil:F3}"));
        }

        // Host, while possessed: checks whether an eligible dormant body hears noise without triggering a handover.
        private bool CheckSleeperNoiseAlert(in Type05Noise noise, double clipNow, out int body)
        {
            body = Type05State.NoBody;
            if (!SleepersSense || noise.Source == Type05NoiseSource.BodyImpact
                || !Type05SightObservation.Finite(noise.Position) || !float.IsFinite(noise.Loudness))
                return false;

            Type05SensesSettings settings = HearingSettings();
            float range = Type05Hearing.Range(noise.Loudness, noise.Kind, settings);
            _heardNoise = noise;
            _heardSettings = settings;
            int hearer = Type05HandoverRules.PickHearer(_ledger, noise.Position, ToPoint(transform.position), range, clipNow,
                _handoverIndices, _handoverSquared, _bodyHears);
            if (hearer < 0 || hearer == _ledger.Current)
                return false;

            body = hearer;
            return true;
        }

        // Host, while possessed: polls dormant bodies for nearby living players every ProximityTick and raises a live
        // sleeper alert on dwell instead of yanking control away via an autonomous handover.
        private void PollSleeperProximityAlert(double ruleNow, double clipNow)
        {
            if (!SleepersSense || ruleNow < _proximityCheckAt)
                return;

            _proximityCheckAt = ruleNow + Type05HandoverTuning.ProximityTick;
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return;

            PlayerControllerB[] players = round.allPlayerScripts;
            int mask = round.collidersAndRoomMaskAndDefault;
            float radius = Plugin.ModConfig.ProximityWake.Value;
            Vector3 eyeOffset = EyeOffset();
            int best = -1;
            int bestSlot = Type05State.NoTarget;
            ulong bestClient = 0UL;
            float bestSquared = float.PositiveInfinity;
            int slots = Math.Min(players.Length, _proximityTracks.Length);
            for (int slot = 0; slot < slots; slot++)
            {
                PlayerControllerB player = players[slot];
                if (player == null || !player.isPlayerControlled || player.isPlayerDead)
                {
                    _proximityTracks[slot].Known = false;
                    continue;
                }

                ulong client = player.actualClientId;
                Vector3 feet = player.transform.position;
                float speed = ProximitySpeed(slot, client, feet, ruleNow);
                if (!CatchTargetable(slot, player) || player.gameplayCamera == null)
                    continue;

                Transform camera = player.gameplayCamera.transform;
                Vector3 eyes = camera.position;
                bool probed = false;
                bool hidden = false;
                for (int body = 0; body < _ledger.Count; body++)
                {
                    if (!_ledger.Eligible(body, clipNow))
                        continue;

                    ref readonly Type05BodyState shown = ref _ledger.Record(body).Shown;
                    float squared = (feet - new Vector3(shown.X, shown.Y, shown.Z)).sqrMagnitude;
                    if (!Type05HandoverRules.ProximityCandidate(squared, float.PositiveInfinity, radius, bestSquared))
                        continue;

                    if (!probed)
                    {
                        hidden = !CheckLineOfSightForPosition(eyes, SightCallWidth, int.MaxValue, -1f, camera);
                        probed = true;
                    }

                    Vector3 eye = BodyEye(shown, eyeOffset);
                    bool line = !hidden && BodyLineClear(body, eye, eyes, mask);
                    bool notices = line && Type05HandoverRules.Notices(Mathf.Sqrt(squared), player.isCrouching, speed,
                        BodySees(eye, shown.Yaw, feet, eyes, line));
                    if (notices && HiddenByGear(player))
                    {
                        hidden = true;
                        line = notices = false;
                    }
                    if (!Type05HandoverRules.ProximityPair(squared, float.PositiveInfinity, radius, bestSquared, line, notices))
                        continue;

                    best = body;
                    bestSlot = slot;
                    bestClient = client;
                    bestSquared = squared;
                }
            }

            if (best < 0)
            {
                _proximityDwell.Clear();
                return;
            }

            if (_proximityDwell.Update(best, bestSlot, bestClient, ruleNow))
                RecordSleeperAlert(best, Type05SleeperAlertKind.Nearby, ruleNow);
        }
    }
}
