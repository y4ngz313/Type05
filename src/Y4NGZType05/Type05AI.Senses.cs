using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // What the sense tick read of a player this tick.
        private enum SightRead : byte
        {
            NotTargetable,
            NonFinite,
            NoPreviousPosition,
            BeyondRange,
            Read,
        }

        // One player's line memory on the host: this tick's read and what the last sight and light lines showed.
        private struct SenseTrace
        {
            public SightRead Read;
            public bool Hidden;
            public bool CentreTested;
            public bool LoggedRated;
            public int LoggedBand;
            public bool LightLogged;
            public double LightLoggedAt;
            public float LoggedLit;
            public bool LoggedPlayerLight;
            public bool LoggedPowerOff;
            public bool AmbientCached;
            public double AmbientCachedAt;
            public Vector3 AmbientCachedPoint;
            public float AmbientCachedLux;
            public int AmbientCachedLights;
            public int AmbientCachedOccluded;
        }

        // Reuse a player's AmbientLux probe for this long if they have moved less than AmbientCacheMoveSq.
        private const double AmbientCacheSeconds = 0.25;
        private const float AmbientCacheMoveSq = 0.25f;

        // Every vanilla sight call passes this width and an unlimited range: the sight rule, not vanilla, decides
        // angle and range. Vanilla accepts a point when Vector3.Angle(eye forward, to the point) < width, a strict "<"
        // on an angle of at most 180, so 360 passes every direction: a point straight behind the eye and the
        // zero-length cloak probe included.
        private const float SightCallWidth = 360f;

        // Vanilla's position sight, for an enemy inside, sees no point above this height.
        private const float InsideSightCeiling = -80f;

        // A player's light line at most once per LightLogSeconds, when lit moved LightLogStep or more since the last
        // one, or the player's light or the power switched.
        private const double LightLogSeconds = 1.0;
        private const float LightLogStep = 0.1f;

        // Host only, from the mind's setup (PrepareMind).
        private Type05SenseMind _senses;
        private SenseTrace[] _senseTrace;
        private BreakerBox _breaker;
        private Type05SensesSettings _sensesSettings;
        // The look a running sense owns: above the clue, the verified player's eyes at the verify's start, the hunted
        // player's eyes or the trail ahead, or the search's point; _senseHasLook false while it owns no look.
        private Vector3 _senseLook;
        private bool _senseHasLook;
        private bool _glimpseRefusalLogged;
        private bool _verifyGraceLogged;
        private bool _sightCeilingLogged;
        // Host: next rule time to re-probe ambient light for automatic eye lamp on/off switching.
        private double _lampProbeAt;

        private Transform SightEye => eye != null ? eye : transform;

        // Once, with the mind (PrepareMind): the sense and hunt minds, the per-slot buffers, the breaker and the settings
        // a hand-over's resume and the hearing read before the first sense tick. Nothing is written to the state.
        private void CreateSenses()
        {
            int slots = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts.Length : 0;
            _senses = new Type05SenseMind(slots);
            _senseTrace = new SenseTrace[slots];
            _selectionFactors = new float[slots];
            _senses.DistanceFactors = _selectionFactors;
            _hunt = new Type05HuntMind();
            _breaker = FindObjectOfType<BreakerBox>();
            _sensesSettings = Plugin.ModConfig.Senses;
            _senses.Settings = _sensesSettings;
        }

        // After the wake clip and the mind's setup, at the first wake and at every reboot: the personality's running
        // recognition and the search's plan and action end (what it learned stays; none runs at the first wake), the
        // sight resets (gauges, samples, position history, guards and the sight clock), the hunt clears, and the head
        // lamp turns on at the configured size in one write.
        private void StartSenses()
        {
            _personality.ClearAction();
            _plan.Clear();
            ResetSearchAction();
            _searchHasGoal = false;
            _senses.ResetSight();
            _hunt.Clear();
            Array.Clear(_senseTrace, 0, _senseTrace.Length);
            _sensesSettings = Plugin.ModConfig.Senses;
            _senses.Settings = _sensesSettings;
            bool lampOn = EvaluateAutoLamp(currentlyOn: true);
            _lampProbeAt = RuleNow + Type05LampRule.ProbeIntervalSeconds;
            WriteSense(Type05ClipPlan.WithLamp(State, lampOn, _sensesSettings.LampRange, _sensesSettings.LampBeamWidth));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense start robot {NetworkObjectId} at {RuleNow:F3}: {_senses.Slots} slots, tick {_senses.CadenceSeconds:F2} s, breaker {(_breaker != null ? "found" : "none")}, lamp {_sensesSettings.LampRange:F2} m {_sensesSettings.LampBeamWidth:F1} deg"));
        }

        // Despawn, round reset and unload: a hunt or search in progress is logged as cancelled, then the minds and the
        // hearing are cleared and dropped.
        private void OnNetworkDespawnSenses()
        {
            if (_hunt != null)
            {
                LogHuntCancel("despawn");
                _hunt.Clear();
            }

            if (_senses != null)
                _senses.Clear();
            _senses = null;
            _senseTrace = null;
            _breaker = null;
            _hunt = null;
            _hearing?.Clear();
            _hearing = null;
        }

        // Host, every frame before the motion step: the noises heard since the last frame, the verify's clock, then a
        // sense tick when one is due. A catch or a hand-over the hunt starts ends the tick, and a hand-over a noise starts
        // ends the update. While door work runs the noises are dropped and a tick only watches: no verify, hunt, search or
        // reaction moves the robot.
        private void UpdateSenses(double clipNow)
        {
            bool doorBusy = DoorBusy;
            if (doorBusy)
                DropNoises();
            else
                DrainNoises(clipNow);
            if (_senses == null || _handoverWake)
                return;

            if (_senses.Verifying && !doorBusy)
                UpdateVerify(clipNow);
            double ruleNow = RuleNow;
            ApplyTemper(ruleNow);
            if (StartOfRound.Instance == null || !_senses.BeginTick(ruleNow))
                return;

            _sensesSettings = Plugin.ModConfig.Senses;
            _senses.Settings = _sensesSettings;
            Type05State state = State;
            bool desiredLamp = state.HeadLampOn;
            if (ruleNow >= _lampProbeAt)
            {
                _lampProbeAt = ruleNow + Type05LampRule.ProbeIntervalSeconds;
                desiredLamp = EvaluateAutoLamp(state.HeadLampOn);
            }

            if (desiredLamp != state.HeadLampOn || !state.HeadLampRange.Equals(_sensesSettings.LampRange) || !state.HeadLampBeamWidth.Equals(_sensesSettings.LampBeamWidth))
                WriteSense(Type05ClipPlan.WithLamp(state, desiredLamp, _sensesSettings.LampRange, _sensesSettings.LampBeamWidth));
            Type05SlotChange chasedChange = ReadPlayers(ruleNow);
            if (doorBusy)
            {
                WatchDuringDoorWork(ruleNow);
            }
            else if (State.SensePhase == Type05SensePhase.Hunting)
            {
                UpdateHunt(chasedChange, ruleNow, clipNow);
                if (State.Phase == Type05Phase.Attacking || _handoverWake)
                    return;
            }
            else if (State.SensePhase == Type05SensePhase.Searching)
                UpdateSearch(ruleNow, clipNow);
            // An order's search pursues no one.
            Type05SensePhase sense = State.SensePhase;
            _senses.RecentHunt = _hunt.RecentHunt(sense == Type05SensePhase.Verifying || sense == Type05SensePhase.Hunting
                || (sense == Type05SensePhase.Searching && _searchSource == Type05SearchSource.Real), ruleNow);
            FillSelectionFactors(ruleNow);
            Type05SenseCue cue = _senses.EndTick(out int slot, out bool identify);
            LogSight(ruleNow);
            if (!doorBusy)
                React(cue, slot, identify, clipNow, ruleNow);
        }

        // Every slot: who holds it (a change forgets the slot, and another holder or none also the personality's record
        // of it), then a targetable player's read. Returns the change of the chased player's slot.
        private Type05SlotChange ReadPlayers(double ruleNow)
        {
            PlayerControllerB[] players = StartOfRound.Instance.allPlayerScripts;
            Transform sightEye = SightEye;
            Vector3 robotFeet = transform.position;
            bool powerOff = PowerOff();
            int slots = Math.Min(players.Length, _senses.Slots);
            Type05SlotChange chasedChange = Type05SlotChange.None;
            for (int slot = 0; slot < slots; slot++)
            {
                PlayerControllerB player = players[slot];
                bool present = player != null;
                Type05SlotChange change = _senses.TrackPlayer(slot, present && player.isPlayerControlled, present && player.isPlayerDead,
                    present ? player.actualClientId : 0UL);
                if (change != Type05SlotChange.None)
                {
                    _senseTrace[slot] = default;
                    _hearing?.Forget(slot);
                    if (change == Type05SlotChange.Left || change == Type05SlotChange.Replaced || change == Type05SlotChange.Arrived)
                        _personality.Forget(slot);
                    if (slot == _senses.ChasedSlot)
                        chasedChange = change;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] sense forget robot {NetworkObjectId} at {ruleNow:F3} slot {slot}: {change}"));
                }

                _senseTrace[slot].Read = present && CatchTargetable(slot, player)
                    ? ReadPlayer(slot, player, sightEye, robotFeet, powerOff, ruleNow)
                    : SightRead.NotTargetable;
            }

            return chasedChange;
        }

        // One targetable player: the view of their body centre (midway between feet and camera, so it follows a crouch)
        // from the robot's eye, their speed since the last tick, vanilla's lines, the light, then the mind's sample.
        private SightRead ReadPlayer(int slot, PlayerControllerB player, Transform sightEye, Vector3 robotFeet, bool powerOff, double ruleNow)
        {
            if (player.gameplayCamera == null)
                return SightRead.NotTargetable;
            Transform camera = player.gameplayCamera.transform;
            Vector3 eyes = camera.position;
            Vector3 feet = player.transform.position;
            Vector3 centre = 0.5f * (feet + eyes);
            bool hasSpeed = _senses.TrySpeed(slot, ToPoint(feet), out float speed);
            Vector3 eyePosition = sightEye.position;
            Vector3 gaze = sightEye.forward;
            Vector3 forward = transform.forward;
            if (!Type05SightObservation.TryView(ToPoint(eyePosition), gaze.x, gaze.y, gaze.z, forward.x, forward.y, forward.z, ToPoint(centre),
                    slot == _senses.ChasedSlot, out Type05SightSample sample))
                return SightRead.NonFinite;
            if (!hasSpeed)
                return SightRead.NoPreviousPosition;

            if (!isOutside && eyes.y > InsideSightCeiling && !_sightCeilingLogged)
            {
                _sightCeilingLogged = true;
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] sense robot {NetworkObjectId} at {ruleNow:F3} slot {slot}: the player's camera is at y {eyes.y:F2}, above {InsideSightCeiling:F0}, where vanilla's sight sees nothing for an enemy inside"));
            }

            Type05SensesSettings settings = _sensesSettings;
            if (sample.Distance > settings.SightRange)
                return SightRead.BeyondRange;

            // A line from the camera to itself is clear, so false means a vanilla sight patch hides the player.
            bool hidden = !CheckLineOfSightForPosition(eyes, SightCallWidth, int.MaxValue, -1f, camera);
            bool eyeLine = !hidden && CheckLineOfSightForPosition(eyes, SightCallWidth, int.MaxValue, -1f, sightEye);
            bool playerLight = PlayerLightOn(player);
            bool lampMayLight = State.HeadLampOn && settings.SightLight && !playerLight && sample.Distance < settings.LampRange
                && sample.GazeAngle <= settings.LampBeamWidth / 2f;
            bool centreTested = !hidden && (!eyeLine || lampMayLight);
            bool centreLine = centreTested && CheckLineOfSightForPosition(centre, SightCallWidth, int.MaxValue, -1f, sightEye);
            Type05SightObservation.SetLines(ref sample, hidden, eyeLine, centreLine);

            bool ambientRead = settings.SightLight && !playerLight && !powerOff;
            int lights = 0;
            int occluded = 0;
            float lux = ambientRead ? CachedAmbientLux(slot, centre, ruleNow, out lights, out occluded) : 0f;
            float ambient = Type05AmbientLight.Normalize(lux);
            float lit = Type05LightRule.Lit(settings, playerLight, ambient, powerOff, sample.Distance, sample.GazeAngle, sample.CentreLineClear, State.HeadLampOn);
            LogLight(slot, ruleNow, ambientRead, lux, lights, occluded, ambient, powerOff, playerLight, sample, centreTested, lit);
            if (!Type05SightObservation.TryFinish(ref sample, lit, player.isCrouching, speed))
                return SightRead.NonFinite;
            hidden = hidden || Type05SightObservation.HideByGear(ref sample, settings, player, HiddenByGear);
            if (!_senses.Observe(slot, sample, ToPoint(feet), Vector3.Distance(robotFeet, feet)))
                return SightRead.NonFinite;

            _senseTrace[slot].Hidden = hidden;
            _senseTrace[slot].CentreTested = centreTested;
            return SightRead.Read;
        }

        // Worn gear that hides its wearer from machines takes them from the robot's sight, not from its hearing or its
        // touch. Asked only for a player it would see: each ask drains the gear's battery.
        private static readonly Func<PlayerControllerB, bool> HiddenByGear =
            player => ArmoryProtection.TryHideFromMachine(player, Plugin.Log);

        private bool PowerOff()
        {
            RoundManager round = RoundManager.Instance;
            return (round != null && round.powerOffPermanently) || (_breaker != null && !_breaker.isPowerOn);
        }

        // Host: decides whether the eye lamp should be on from facility power and ambient lux at the robot's head and
        // a short distance ahead along its gaze, using hysteresis so it does not flicker at room doorways.
        private bool EvaluateAutoLamp(bool currentlyOn)
        {
            if (PowerOff())
                return true;

            Transform sightEye = SightEye;
            Vector3 eyePos = sightEye.position;
            float luxHere = AmbientLux(eyePos, out _, out _);
            float probeLux = luxHere;
            Vector3 forward = sightEye.forward;
            float aheadDistance = Type05LampRule.LookAheadMetres;
            StartOfRound round = StartOfRound.Instance;
            if (round != null && Physics.Raycast(eyePos, forward, out RaycastHit hit, aheadDistance, round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                aheadDistance = Mathf.Max(0f, hit.distance - 0.25f);
            if (aheadDistance > 0.5f)
            {
                float luxAhead = AmbientLux(eyePos + forward * aheadDistance, out _, out _);
                probeLux = Mathf.Min(luxHere, luxAhead);
            }

            return Type05LampRule.ShouldLampBeOn(currentlyOn, false, probeLux);
        }

        // A lit flashlight held, or pocketed and still carried, or a lit helmet lamp (vanilla lights another player's
        // helmet lamp for their held lit flashlight). The bulb and its renderer say nothing: vanilla turns them off on
        // machines that do not own the player.
        private static bool PlayerLightOn(PlayerControllerB player)
        {
            if (player.currentlyHeldObjectServer is FlashlightItem held && held != null && held.isBeingUsed)
                return true;
            if (player.pocketedFlashlight is FlashlightItem pocketed && pocketed != null && pocketed.isBeingUsed && pocketed.isPocketed
                && pocketed.playerHeldBy == player)
                return true;

            Light[] helmets = player.allHelmetLights;
            if (helmets == null)
                return false;

            for (int i = 0; i < helmets.Length; i++)
            {
                if (helmets[i] != null && helmets[i].enabled)
                    return true;
            }

            return false;
        }

        // The facility's light at a point in lux: every active powered point or spot light with an intensity, unless a
        // wall stands between (the line from the point stops FixtureClearance short of the light). A light too weak to
        // matter is not traced or counted, and the sum stops once it is full.
        private static float AmbientLux(Vector3 point, out int lights, out int occluded)
        {
            lights = 0;
            occluded = 0;
            RoundManager round = RoundManager.Instance;
            if (round == null || round.allPoweredLights == null)
                return 0f;

            List<Light> powered = round.allPoweredLights;
            int mask = StartOfRound.Instance.collidersAndRoomMaskAndDefault;
            float sum = 0f;
            for (int i = 0; i < powered.Count && sum < Type05AmbientLight.FullLux; i++)
            {
                Light light = powered[i];
                if (light == null || !light.isActiveAndEnabled || !(light.intensity > 0f))
                    continue;

                LightType type = light.type;
                if (type != LightType.Point && type != LightType.Spot)
                    continue;

                Transform fixture = light.transform;
                Vector3 offset = point - fixture.position;
                float distance = offset.magnitude;
                float lux = type == LightType.Spot
                    ? Type05AmbientLight.Spot(light.intensity, distance, light.range, Vector3.Angle(fixture.forward, offset), light.spotAngle)
                    : Type05AmbientLight.Point(light.intensity, distance, light.range);
                if (lux < Type05AmbientLight.TraceLux)
                    continue;

                float reach = distance - Type05AmbientLight.FixtureClearance;
                if (reach > 0f && Physics.Linecast(point, point - offset * (reach / distance), mask, QueryTriggerInteraction.Ignore))
                {
                    occluded++;
                    continue;
                }

                lights++;
                sum += lux;
            }

            return sum;
        }

        private float CachedAmbientLux(int slot, Vector3 point, double ruleNow, out int lights, out int occluded)
        {
            ref SenseTrace trace = ref _senseTrace[slot];
            if (trace.AmbientCached && ruleNow - trace.AmbientCachedAt < AmbientCacheSeconds
                && (point - trace.AmbientCachedPoint).sqrMagnitude < AmbientCacheMoveSq)
            {
                lights = trace.AmbientCachedLights;
                occluded = trace.AmbientCachedOccluded;
                return trace.AmbientCachedLux;
            }

            float lux = AmbientLux(point, out lights, out occluded);
            trace.AmbientCached = true;
            trace.AmbientCachedAt = ruleNow;
            trace.AmbientCachedPoint = point;
            trace.AmbientCachedLux = lux;
            trace.AmbientCachedLights = lights;
            trace.AmbientCachedOccluded = occluded;
            return lux;
        }

        private void LogLight(int slot, double ruleNow, bool ambientRead, float lux, int lights, int occluded, float ambient, bool powerOff,
            bool playerLight, in Type05SightSample sample, bool centreTested, float lit)
        {
            if (!VerboseLog)
                return;
            ref SenseTrace trace = ref _senseTrace[slot];
            bool changed = !trace.LightLogged || Math.Abs(lit - trace.LoggedLit) >= LightLogStep
                || playerLight != trace.LoggedPlayerLight || powerOff != trace.LoggedPowerOff;
            if (!changed || (trace.LightLogged && ruleNow - trace.LightLoggedAt < LightLogSeconds))
                return;

            trace.LightLogged = true;
            trace.LightLoggedAt = ruleNow;
            trace.LoggedLit = lit;
            trace.LoggedPlayerLight = playerLight;
            trace.LoggedPowerOff = powerOff;
            string read = ambientRead
                ? FormattableString.Invariant($"lux {lux:F3} from {lights} lights ({occluded} occluded)")
                : "lux not read";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense light robot {NetworkObjectId} at {ruleNow:F3} slot {slot}: {read}, ambient {ambient:F3}, power {(powerOff ? "off" : "on")}, player light {(playerLight ? "on" : "off")}, lamp {sample.Distance:F2} m {sample.GazeAngle:F1} deg line {LineText(sample.CentreLineClear, centreTested)}, lit {lit:F3}"));
        }

        // A player's sight line when their gauge becomes rated or unrated, or crosses the glimpse or the sight level.
        private void LogSight(double ruleNow)
        {
            for (int slot = 0; slot < _senseTrace.Length; slot++)
            {
                Type05SightGauge gauge = _senses.Gauge(slot);
                int band = gauge.Value >= Type05SensesTuning.SightLevel ? 2 : gauge.Value >= Type05SensesTuning.GlimpseLevel ? 1 : 0;
                ref SenseTrace trace = ref _senseTrace[slot];
                if (gauge.Rated == trace.LoggedRated && band == trace.LoggedBand)
                    continue;

                trace.LoggedRated = gauge.Rated;
                trace.LoggedBand = band;
                string read;
                if (trace.Read == SightRead.Read)
                {
                    Type05SightSample sample = _senses.Sample(slot);
                    read = FormattableString.Invariant(
                        $"distance {sample.Distance:F2} m, gaze {sample.GazeAngle:F1} deg, body {sample.BodyAngle:F1} deg, hidden {Flag(trace.Hidden)}, eye line {LineText(sample.EyeLineClear, !trace.Hidden)}, centre line {LineText(sample.CentreLineClear, trace.CentreTested)}, lit {sample.Lit:F3}, crouch {Flag(sample.Crouching)}, speed {sample.HorizontalSpeed:F2} m/s, rate {_senses.Rate(slot):F3}, central {Flag(_senses.Central(slot))}");
                }
                else
                {
                    read = ReadText(trace.Read);
                }

                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] sense sight robot {NetworkObjectId} at {ruleNow:F3} slot {slot} {State.SensePhase}: {read}; gauge {gauge.Value:F3}, rated {Flag(gauge.Rated)}, guard {Flag(_senses.Guarded(slot))}"));
            }
        }

        private static string ReadText(SightRead read)
        {
            switch (read)
            {
                case SightRead.NotTargetable:
                    return "not targetable";
                case SightRead.NonFinite:
                    return "refused: a reading is not finite";
                case SightRead.NoPreviousPosition:
                    return "unread: no position a tick ago";
                default:
                    return "beyond the sight range: no lines cast";
            }
        }

        private static string LineText(bool clear, bool tested) => !tested ? "untested" : clear ? "clear" : "blocked";

        internal static string Flag(bool value) => value ? "true" : "false";

        // A hunt reacts only to a Hunt cue for another player, who becomes the target when the hunted player was not
        // visible this tick or is farther. With Scan off a Scan cue hunts at once and identifies the player. A hunt begun
        // from a player this tick's sample shows visible is an actual sighting. A cue acted on is a real stimulus.
        private void React(Type05SenseCue cue, int slot, bool identify, double clipNow, double ruleNow)
        {
            if (cue == Type05SenseCue.GlimpseRefused)
            {
                if (!_glimpseRefusalLogged)
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] sense glimpse refused robot {NetworkObjectId} at {ruleNow:F3} slot {slot} {State.SensePhase}: {(_senses.RobotMayGlimpse ? "the pause between glimpses still runs" : "it chases a player")}"));
                _glimpseRefusalLogged = true;
                return;
            }

            _glimpseRefusalLogged = false;
            if (State.SensePhase == Type05SensePhase.Hunting)
            {
                if (cue == Type05SenseCue.Hunt && slot != _hunt.Slot && HuntRetargets(slot))
                {
                    DirectorStimulus(ruleNow);
                    LogSeen(slot, cue, identify, ruleNow);
                    Retarget(slot, identify, ruleNow);
                    HuntSighting(slot, ruleNow);
                }

                return;
            }

            if (cue != Type05SenseCue.None)
                DirectorStimulus(ruleNow);
            switch (cue)
            {
                case Type05SenseCue.Glimpse:
                    Glimpse(slot, clipNow, ruleNow);
                    break;
                case Type05SenseCue.Scan:
                    LogSeen(slot, cue, identify, ruleNow);
                    if (Plugin.ModConfig.Scan.Value)
                    {
                        StartVerify(slot, clipNow, ruleNow);
                    }
                    else
                    {
                        SenseOutcome(Type05SightReaction.Hunt, slot, ToVector(_senses.Feet(slot)), true, true, "sight", clipNow);
                        HuntSighting(slot, ruleNow);
                    }

                    break;
                case Type05SenseCue.Hunt:
                case Type05SenseCue.Search:
                    LogSeen(slot, cue, identify, ruleNow);
                    SenseOutcome(cue == Type05SenseCue.Hunt ? Type05SightReaction.Hunt : Type05SightReaction.Search, slot,
                        ToVector(_senses.Feet(slot)), true, identify, "sight", clipNow);
                    if (cue == Type05SenseCue.Hunt)
                        HuntSighting(slot, ruleNow);
                    break;
            }
        }

        private void LogSeen(int slot, Type05SenseCue cue, bool identify, double ruleNow)
        {
            Type05Point feet = _senses.Feet(slot);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense seen robot {NetworkObjectId} at {ruleNow:F3} slot {slot} {State.SensePhase}: feet ({feet.X:F2}, {feet.Y:F2}, {feet.Z:F2}) {_senses.FeetDistance(slot):F2} m away, identified {Flag(_senses.IsIdentified(slot))}, recent hunt {Flag(_senses.RecentHunt)}, visible {Flag(Type05Sight.Visible(_senses.Sample(slot), _sensesSettings))}: {cue}, identify {Flag(identify)}"));
        }

        // A glimpse: the clue is the player's feet on the clue grid, snapped to the NavMesh within GlimpseSnapUnits; with
        // no NavMesh there the grid clue stays, and the walk to it finds no route and searches. A search takes it as a
        // clue; otherwise it enters the investigation.
        private void Glimpse(int slot, double clipNow, double ruleNow)
        {
            Type05Point feet = _senses.Feet(slot);
            Type05Point grid = Type05Sight.GlimpseClue(feet);
            Type05Point clue = grid;
            bool snapped = NavMesh.SamplePosition(ToVector(grid), out NavMeshHit hit, Type05BodyTuning.Metres(Type05SenseMind.GlimpseSnapUnits),
                agent.areaMask);
            if (snapped)
                clue = ToPoint(hit.position);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense glimpse robot {NetworkObjectId} at {ruleNow:F3} slot {slot} {State.SensePhase}: feet ({feet.X:F2}, {feet.Y:F2}, {feet.Z:F2}), grid ({grid.X:F2}, {grid.Y:F2}, {grid.Z:F2}), clue ({clue.X:F2}, {clue.Y:F2}, {clue.Z:F2}), snapped {Flag(snapped)}, gauge {_senses.Gauge(slot).Value:F3}"));
            if (State.SensePhase == Type05SensePhase.Searching)
                SearchClue("glimpse", slot, true, _senses.ClientId(slot), clue, clipNow);
            else
                EnterClue(slot, clue, clipNow, ruleNow);
        }

        // A glimpse's clue enters the investigation: the mind takes it, and the robot stops to stand, which also stops
        // a walk to an older clue.
        private void EnterClue(int slot, Type05Point clue, double clipNow, double ruleNow)
        {
            Type05ClueOffer offer = _senses.OfferGlimpse(slot, clue, ruleNow);
            PresentClue(offer, slot, clue, ruleNow);
            StopForSense(SenseNext.Stand, offer == Type05ClueOffer.Started ? "glimpse" : "glimpse replaced", clipNow);
        }

        // A clue the mind took, from a glimpse or a noise: the sense state carries the look above the clue.
        private void PresentClue(Type05ClueOffer offer, int slot, Type05Point clue, double ruleNow)
        {
            _senseLook = ToVector(clue) + Vector3.up * Type05BodyTuning.Metres(Type05SenseMind.ClueLookUnits);
            _senseHasLook = true;
            WriteSense(Type05ClipPlan.WithSense(State, Type05SensePhase.Investigating, Type05State.NoTarget, 0.0));
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense investigate {offer} robot {NetworkObjectId} at {ruleNow:F3} slot {slot}: clue ({clue.X:F2}, {clue.Y:F2}, {clue.Z:F2}), stop until {_senses.StopUntil:F3}, look ({_senseLook.x:F2}, {_senseLook.y:F2}, {_senseLook.z:F2}), robot step {_step}"));
        }

        // The investigation's step while the robot stands for it or walks to its clue. A search ends it at the clue;
        // standing, the robot turns its body toward a glimpse while the stop lasts, then walks to the clue.
        private void StepInvestigation(double clipNow, bool routeEnded)
        {
            Vector3 forward = transform.forward;
            Type05InvestigateAction action = _senses.InvestigateStep(ToPoint(transform.position), forward.x, forward.z, RuleNow, routeEnded,
                out bool turnBody);
            if (action == Type05InvestigateAction.Search)
            {
                SenseOutcome(Type05SightReaction.Search, _senses.ClueSlot, ToVector(_senses.Clue), false, false,
                    routeEnded ? "route ended" : "at the clue", clipNow);
                return;
            }

            if (_step != MotionStep.SenseStand)
                return;

            if (action == Type05InvestigateAction.Walk)
                StartClueWalk(clipNow);
            else if (turnBody)
                TurnTowardClue(clipNow);
        }

        // A walk to the clue on a complete route from where the robot stands, through the leg's turn; without such a
        // route the investigation's route has ended.
        private void StartClueWalk(double clipNow)
        {
            bool routed = RouteTo(ToVector(_senses.Clue)) == NavMeshPathStatus.PathComplete;
            Vector3 clue = ToVector(_senses.Clue);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense investigate walk robot {NetworkObjectId} at {RuleNow:F3}: clue ({clue.x:F2}, {clue.y:F2}, {clue.z:F2}) {Vector3.Distance(transform.position, clue):F2} m away, route {(routed ? "complete" : "none")}"));
            if (!routed)
            {
                StepInvestigation(clipNow, true);
                return;
            }

            _walkSpeed = Plugin.ModConfig.WalkSpeed.Value;
            _headLook = Plugin.ModConfig.HeadLook.Value;
            _glanced = false;
            _legClip = Type05Clip.Walk;
            _senseMove = SenseMove.Walk;
            BeginLegStats(0);
            _wantedYaw = LegHeading();
            ContinueTurn(clipNow);
        }

        // A route from where the robot stands to goal into the reused path. A complete one also gives the corners and
        // makes goal the stop; a partial or invalid one leaves both.
        private NavMeshPathStatus RouteTo(Vector3 goal)
        {
            int mask = agent.areaMask;
            if (!NavMesh.SamplePosition(transform.position, out NavMeshHit from, Type05BodyTuning.Metres(NodeSnapUnits), mask)
                || !NavMesh.CalculatePath(from.position, goal, mask, _path))
                return NavMeshPathStatus.PathInvalid;

            if (_path.status == NavMeshPathStatus.PathComplete)
            {
                _stop = goal;
                _cornerCount = ReadCorners(_path);
            }

            return _path.status;
        }

        // The body turns toward the glimpse while the investigation holds, then stands again.
        private void TurnTowardClue(double clipNow)
        {
            Vector3 offset = ToVector(_senses.TurnTarget) - transform.position;
            _wantedYaw = Mathf.Atan2(offset.x, offset.z) * Mathf.Rad2Deg;
            _senseMove = SenseMove.Turn;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense investigate turn robot {NetworkObjectId} at {RuleNow:F3}: from yaw {transform.eulerAngles.y:F1} toward {_wantedYaw:F1}"));
            ContinueTurn(clipNow);
        }

        // A scan: the investigation or the search ends, the verify starts on server time with the head at the player's
        // eyes as they are now and one of the two scan movies with its sound from the same moment, and the robot stops
        // to stand.
        private void StartVerify(int slot, double clipNow, double ruleNow)
        {
            if (State.SensePhase == Type05SensePhase.Searching)
            {
                EndSearchAction("scan", clipNow, true);
                LogSearchEnd("scan", "verify", ruleNow);
            }

            _senses.BeginVerify(slot, clipNow);
            PlayerControllerB verifiedPlayer = StartOfRound.Instance.allPlayerScripts[slot];
            _senseLook = verifiedPlayer != null && verifiedPlayer.gameplayCamera != null
                ? verifiedPlayer.gameplayCamera.transform.position
                : verifiedPlayer != null ? verifiedPlayer.transform.position + Vector3.up * 1.5f : transform.position + transform.forward * 2f;
            _senseHasLook = true;
            _verifyGraceLogged = false;
            byte movie = Type05ScanPlan.PickMovie(_random);
            WriteSense(Type05ClipPlan.WithScan(Type05ClipPlan.WithSense(State, Type05SensePhase.Verifying, slot, clipNow),
                movie, Plugin.ModConfig.HuntScanBrightness.Value));
            PlayCueHost(Type05ScanPlan.CueName(movie), group: Type05CueGroup.Scanner);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense verify start robot {NetworkObjectId} at {ruleNow:F3} slot {slot} client {_senses.VerifyClientId} (server time {clipNow:F3}): look ({_senseLook.x:F2}, {_senseLook.y:F2}, {_senseLook.z:F2}), robot step {_step}"));
            StopForSense(SenseNext.Stand, "scan", clipNow);
        }

        // Host, every frame of a verify, on server time: the robot stands through the scan and the grace; then the verify
        // ends by whether its target is valid and visible at that moment, a hunt that identifies them, an actual
        // sighting, or a search. The grace line goes out when the scan ends, so it precedes the end line even when one
        // frame passes the grace.
        private void UpdateVerify(double clipNow)
        {
            Type05VerifyPhase phase = _senses.VerifyPhase(clipNow, false, false, out _);
            if (phase == Type05VerifyPhase.Scanning)
                return;

            if (!_verifyGraceLogged)
            {
                _verifyGraceLogged = true;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] sense verify grace robot {NetworkObjectId} at {RuleNow:F3} slot {_senses.VerifySlot} (server time {clipNow:F3}): elapsed {clipNow - _senses.VerifyStartTime:F3} s"));
            }

            if (phase == Type05VerifyPhase.Grace)
                return;

            int slot = _senses.VerifySlot;
            ulong clientId = _senses.VerifyClientId;
            TargetReadout target = default;
            bool valid = _senses.HoldsVerifyTarget && ReadTarget(slot, clientId, out target) == TargetRead.Read;
            bool visible = valid && Type05Sight.Visible(target.Sample, _sensesSettings);
            phase = _senses.VerifyPhase(clipNow, visible, valid, out bool identify);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense verify end robot {NetworkObjectId} at {RuleNow:F3} slot {slot} (server time {clipNow:F3}): elapsed {clipNow - _senses.VerifyStartTime:F3} s, target valid {Flag(valid)}, visible {Flag(visible)}: {phase}, identify {Flag(identify)}"));
            SenseOutcome(phase == Type05VerifyPhase.Hunt ? Type05SightReaction.Hunt : Type05SightReaction.Search, slot,
                visible ? target.Feet : ToVector(_senses.VerifyFeet), true, identify, "verify", clipNow);
            if (visible)
                ActualSighting(slot, clientId, ToPoint(target.Feet), RuleNow);
        }

        // The last sense tick read the holder of slot, clientId, and saw them.
        private bool LastSaw(int slot, ulong clientId) =>
            _senses != null && (uint)slot < (uint)_senses.Slots && _senses.Read(slot) && _senses.ClientId(slot) == clientId
            && Type05Sight.Visible(_senses.Sample(slot), _sensesSettings);

        // A read of one player through a target handle (slot and client).
        private enum TargetRead : byte
        {
            // The slot no longer holds that client, controlled and alive.
            Lost,
            // The same player, but vanilla does not call them targetable or the reading is not finite.
            Invalid,
            Read,
        }

        // What a Read gives: the player, the view and lines from the robot's eye, their feet, eyes and aim.
        private struct TargetReadout
        {
            public PlayerControllerB Player;
            public Type05SightSample Sample;
            public Vector3 Feet;
            public Vector3 Eyes;
            public Vector3 Aim;
        }

        // Every read of a verified or hunted player: the slot must hold clientId, controlled and alive, then the player
        // must be targetable with a finite view. The sample holds the view and the lines, all Visible reads; as in the
        // tick's read, a target past the sight range gets no rays and is not visible.
        private TargetRead ReadTarget(int slot, ulong clientId, out TargetReadout target)
        {
            target = default;
            PlayerControllerB[] players = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts : null;
            if (players == null || (uint)slot >= (uint)players.Length)
                return TargetRead.Lost;

            PlayerControllerB player = players[slot];
            if (player == null || player.actualClientId != clientId || !player.isPlayerControlled || player.isPlayerDead)
                return TargetRead.Lost;
            if (!CatchTargetable(slot, player) || player.gameplayCamera == null)
                return TargetRead.Invalid;

            Transform camera = player.gameplayCamera.transform;
            target.Player = player;
            target.Eyes = camera.position;
            target.Feet = player.transform.position;
            target.Aim = camera.forward;
            Transform sightEye = SightEye;
            Vector3 gaze = sightEye.forward;
            Vector3 forward = transform.forward;
            if (!Type05SightObservation.TryView(ToPoint(sightEye.position), gaze.x, gaze.y, gaze.z, forward.x, forward.y, forward.z,
                    ToPoint(0.5f * (target.Feet + target.Eyes)), slot == _senses.ChasedSlot, out target.Sample))
                return TargetRead.Invalid;

            if (target.Sample.Distance > _sensesSettings.SightRange)
                return TargetRead.Read;

            bool hidden = !CheckLineOfSightForPosition(target.Eyes, SightCallWidth, int.MaxValue, -1f, camera);
            bool eyeLine = !hidden && CheckLineOfSightForPosition(target.Eyes, SightCallWidth, int.MaxValue, -1f, sightEye);
            hidden = hidden || (eyeLine && Type05Sight.IsCentral(target.Sample) && HiddenByGear(player));
            Type05SightObservation.SetLines(ref target.Sample, hidden, eyeLine, false);
            return TargetRead.Read;
        }

        // Every sense result leaves here: the event line and the mind's bookkeeping (the investigation, the verify, the
        // chase and the search end, a sight result arms the player's guard, identify marks them); then a hunt of the
        // player, by the client the verify scanned or the slot holds this tick, or a search at position for that client.
        private void SenseOutcome(Type05SightReaction outcome, int slot, Vector3 position, bool sightResult, bool identify, string reason,
            double clipNow)
        {
            Type05SensePhase from = State.SensePhase;
            bool hunt = outcome == Type05SightReaction.Hunt;
            ulong clientId = from == Type05SensePhase.Verifying ? _senses.VerifyClientId
                : slot != Type05State.NoTarget ? _senses.ClientId(slot)
                : Type05SearchInput.NoClient;
            _senses.Outcome(slot, sightResult, identify);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense outcome robot {NetworkObjectId} at {RuleNow:F3} slot {slot} {from}: {outcome} at ({position.x:F2}, {position.y:F2}, {position.z:F2}) ({reason}), sight result {Flag(sightResult)}, identify {Flag(identify)}, guard {(_senses.Guarded(slot) ? "armed" : "none")}; next {(hunt ? "hunt" : "search")}"));
            if (hunt)
                BeginHunt(slot, clientId, position, reason, clipNow);
            else
                BeginSearch(slot, clientId, position, reason, false, clipNow);
        }
    }
}
