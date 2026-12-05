using System;
using System.Globalization;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Host only, made with the mind's setup (PrepareMind) and kept through a reboot: the pacing director, its per-slot
        // inputs and selection flags, and the withdrawal's sampled nodes with their distances from its origin.
        private Type05DirectorMind _director;
        private Type05DirectorInput[] _directorInputs;
        private bool[] _directorSelectable;
        private bool[] _directorTried;
        private Vector3[] _withdrawNodes;
        private float[] _withdrawAway;

        // DirectorEnabled was on at the last pacing tick; the rule time of the next tick. Switched off, the next orders
        // step ends a running order (stopped).
        private bool _directorRunning;
        private double _directorTickAt;
        private bool _directorStopped;

        // Real stimuli so far: a count that tells a withdrawal whether a real clue came after its release.
        private int _stimuli;

        // A release's withdrawal waiting for the orders step: from where, until when, the released player, and the
        // stimulus count at the release.
        private bool _withdrawPending;
        private Type05Point _withdrawPendingFrom;
        private double _withdrawPendingUntil;
        private int _withdrawSlot;
        private ulong _withdrawClient;
        private int _withdrawStimuli;

        // The work leg runs to a withdrawal's point.
        private bool _withdrawLeg;

        // The player the running order was sent for: the hint's player or the trail's owner, NoOwner for none.
        private ulong _orderClient = Type05DirectorMind.NoOwner;

        // The deferred trail count the last visit logged, and whether the last hint attempt found no player.
        private int _trailsDeferred;
        private bool _directorNoPlayer;

        // Host, at the mind's setup: a director for every player slot, which starts at its first pacing tick
        // with DirectorEnabled on.
        private void CreateDirector()
        {
            int slots = StartOfRound.Instance != null ? StartOfRound.Instance.allPlayerScripts.Length : 0;
            _director = new Type05DirectorMind(slots);
            _directorInputs = new Type05DirectorInput[slots];
            _directorSelectable = new bool[slots];
            _directorTried = new bool[slots];
            _withdrawNodes = new Vector3[Type05DirectorTuning.WithdrawalSamples];
            _withdrawAway = new float[Type05DirectorTuning.WithdrawalSamples];
        }

        // Despawn and destroy: the director and everything it knew go.
        private void DropDirector()
        {
            _director = null;
            _directorRunning = false;
            _withdrawPending = false;
        }

        // The pacing tick, once a second on the host. DirectorEnabled off clears the director once and stops it; on,
        // every slot's record follows its holder, the pursuit tick runs, then the records' tick, whose release leaves a
        // withdrawal for the orders step.
        private void UpdateDirector()
        {
            if (_director == null || StartOfRound.Instance == null)
                return;

            double now = RuleNow;
            Type05Config config = Plugin.ModConfig;
            if (!config.DirectorEnabled.Value)
            {
                if (_directorRunning)
                    StopDirector(now);
                return;
            }

            int strength = config.DirectorStrength.Value;
            if (!_directorRunning)
                StartDirector(now, config, strength);
            if (now < _directorTickAt)
                return;

            _directorTickAt = now + Type05DirectorTuning.TickSeconds;
            PlayerControllerB[] players = StartOfRound.Instance.allPlayerScripts;
            int slots = Math.Min(players.Length, _director.Slots);
            Type05State state = State;
            bool active = DirectorActive(state.Phase);
            Vector3 robot = transform.position;
            for (int slot = 0; slot < slots; slot++)
            {
                PlayerControllerB player = players[slot];
                bool valid = player != null && player.isPlayerControlled && !player.isPlayerDead;
                ulong clientId = valid ? player.actualClientId : 0UL;
                ulong before = _director.Client(slot);
                Type05DirectorTrack track = _director.Track(slot, valid, clientId, now);
                if (track != Type05DirectorTrack.None)
                    LogRecord(slot, track, before, clientId, player, now);
                if (track == Type05DirectorTrack.Removed || track == Type05DirectorTrack.Replaced)
                    DirectorGone(before, now);

                ref Type05DirectorInput input = ref _directorInputs[slot];
                input.Valid = valid;
                input.ClientId = clientId;
                // The player's position feeds only the proximity pressure and the release's nearest-player test.
                input.RobotDistance = valid && active ? Vector3.Distance(robot, player.transform.position) : float.PositiveInfinity;
                input.Engaged = valid && Engages(slot, clientId);
                input.Visible = valid && LastSaw(slot, clientId);
            }

            Type05DirectorPursuit pursuit = DirectorPursuit(state, active);
            _director.Pursue(now, config.AdaptivePressure.Value && config.SearchTactics.Value, in pursuit, config.DirectorReliefSeconds.Value);
            if (_director.PendingReliefBegun)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director relief pending robot {NetworkObjectId} at {now:F3}: pursuit pressure {_director.PendingRelief:F3}"));
            if (_director.ReliefBegun)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director relief start robot {NetworkObjectId} at {now:F3}: pursuit pressure {_director.PendingRelief:F3}, until {_director.ReliefUntil:F3}"));

            _director.Tick(now, strength, _directorInputs, _random);
            for (int slot = 0; slot < slots; slot++)
            {
                Type05DirectorPhase before = _director.PhaseBefore(slot);
                Type05DirectorPhase phase = _director.Phase(slot);
                if (!_director.Has(slot) || before == phase)
                    continue;

                bool released = _director.EnteredRelease(slot);
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director phase robot {NetworkObjectId} at {now:F3} slot {slot} client {_director.Client(slot)}: {before} -> {phase}{(released ? " (released)" : "")}, pressure {_director.Pressure(slot):F2}, intensity {_director.Intensity(slot):F2}, heat {_director.Heat(slot):F2}, rest until {_director.RestUntil(slot):F3}"));
                if (released)
                    PendWithdrawal(slot, players[slot], strength, now);
            }
        }

        private void StartDirector(double now, Type05Config config, int strength)
        {
            _directorRunning = true;
            _directorTickAt = now;
            _trailsDeferred = 0;
            _director.Start(now);
            Type05DirectorProfile profile = Type05DirectorTuning.Profile(strength);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director begin robot {NetworkObjectId} at {now:F3}: {_director.Slots} slots, strength {strength} (release {profile.Release:F0}, pressure {profile.PressureSeconds:F0} s, rest {profile.RestMin:F0}-{profile.RestMax:F0} s, reach x{profile.Reach:F2}, interval x{profile.Interval:F2}), interval {config.DirectorIntervalSeconds.Value:F1} s, radius {config.DirectorRadius.Value:F2} m, relief {config.DirectorReliefSeconds.Value:F1} s, adaptive pressure {Flag(config.AdaptivePressure.Value)}, cold trails {Flag(config.ColdTrails.Value)}, first attempt {_director.NextHint:F3}"));
        }

        // DirectorEnabled went off: the director forgets everything, the next orders step ends a running order, and no
        // order, trail or withdrawal leg names anyone.
        private void StopDirector(double now)
        {
            _director.Clear();
            _directorRunning = false;
            _directorStopped = true;
            _withdrawPending = false;
            _withdrawLeg = false;
            _orderClient = Type05DirectorMind.NoOwner;
            _searchTrailOwner = Type05DirectorMind.NoOwner;
            _directorNoPlayer = false;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director off robot {NetworkObjectId} at {now:F3}: records, trails, relief and withdrawal cleared"));
        }

        // The record of clientId went (left, died or replaced): the running search's trail will have no owner, the
        // running order names no one, and a withdrawal still waiting for them is dropped. A withdrawal under way runs on.
        private void DirectorGone(ulong clientId, double now)
        {
            if (_searchTrailOwner == clientId)
                _searchTrailOwner = Type05DirectorMind.NoOwner;
            if (_orderClient == clientId)
                _orderClient = Type05DirectorMind.NoOwner;
            if (!_withdrawPending || _withdrawClient != clientId)
                return;

            _withdrawPending = false;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director withdraw dropped robot {NetworkObjectId} at {now:F3} client {clientId}: gone, from {PointText(_withdrawPendingFrom)}, until {_withdrawPendingUntil:F3}"));
        }

        // The trail owner a real search for clientId takes: that client while the director keeps their record, else none.
        private ulong TrailOwner(ulong clientId) =>
            _director != null && _directorRunning && _director.SlotOf(clientId) >= 0 ? clientId : Type05DirectorMind.NoOwner;

        // Awake outside every damage, reboot and dormant phase: the only phases in which players' distances count.
        private static bool DirectorActive(Type05Phase phase) =>
            phase == Type05Phase.Idle || phase == Type05Phase.Walking || phase == Type05Phase.Turning || phase == Type05Phase.Working
            || phase == Type05Phase.Attacking || phase == Type05Phase.Inspecting;

        // Whether the robot hunts, verifies or holds a live catch (attack and recovery) of the holder of slot, clientId.
        internal bool Engages(int slot, ulong clientId) =>
            (_hunt != null && _hunt.Active && _hunt.Slot == slot && _hunt.ClientId == clientId)
            || (_senses != null && _senses.Verifying && _senses.VerifySlot == slot && _senses.VerifyClientId == clientId)
            || (_catchLive && _catchSlot == slot && _catchClientId == clientId);

        // The pursuit tick's input: a catch's victim, else the hunted player, else the verified one; its rate from the
        // senses' latest sample and feet distance. The robot is free in work with no catch and no door work; a real
        // investigation or any search but a hint's holds a pending relief. A low grab that owns the hunt is not a held
        // catch: its player is the hunted one.
        private Type05DirectorPursuit DirectorPursuit(Type05State state, bool active)
        {
            bool catchHolds = CatchHolds;
            Type05SensePhase sense = state.SensePhase;
            Type05DirectorPursuit pursuit = new Type05DirectorPursuit
            {
                Pursuing = catchHolds || sense == Type05SensePhase.Hunting || sense == Type05SensePhase.Verifying,
                Slot = Type05State.NoTarget,
                ClientId = Type05DirectorMind.NoOwner,
                Available = active && sense == Type05SensePhase.None && !catchHolds && !DoorBusy,
                InvestigatingReal = sense == Type05SensePhase.Investigating
                    || (sense == Type05SensePhase.Searching && _searchSource != Type05SearchSource.Hint),
            };
            if (catchHolds)
            {
                pursuit.Slot = _catchSlot;
                pursuit.ClientId = _catchClientId;
            }
            else if (sense == Type05SensePhase.Hunting && _hunt != null && _hunt.Active)
            {
                pursuit.Slot = _hunt.Slot;
                pursuit.ClientId = _hunt.ClientId;
            }
            else if (sense == Type05SensePhase.Verifying && _senses != null && _senses.Verifying)
            {
                pursuit.Slot = _senses.VerifySlot;
                pursuit.ClientId = _senses.VerifyClientId;
            }

            bool visible = LastSaw(pursuit.Slot, pursuit.ClientId);
            pursuit.Rate = Type05DirectorRules.PursuitRate(catchHolds, visible,
                visible ? _senses.FeetDistance(pursuit.Slot) : float.PositiveInfinity);
            return pursuit;
        }

        // A release leaves a withdrawal from the record's anchor, else the player's feet now, for the orders step.
        private void PendWithdrawal(int slot, PlayerControllerB player, int strength, double now)
        {
            bool anchor = _director.TryGetAnchor(slot, out Type05Point from);
            if (!anchor)
            {
                if (player == null)
                    return;
                // The player's feet feed only the withdrawal's origin.
                from = ToPoint(player.transform.position);
            }

            _withdrawPending = true;
            _withdrawPendingFrom = from;
            _withdrawPendingUntil = now + Type05DirectorTuning.WithdrawalSeconds(Type05DirectorTuning.Profile(strength));
            _withdrawSlot = slot;
            _withdrawClient = _director.Client(slot);
            _withdrawStimuli = _stimuli;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director withdraw pending robot {NetworkObjectId} at {now:F3} slot {slot} client {_withdrawClient}: from {PointText(from)} ({(anchor ? "anchor" : "feet")}), until {_withdrawPendingUntil:F3}"));
        }

        // Host, in UpdateMotion after the senses and outside a catch: after DirectorEnabled went off, a running order
        // ends once no door work holds the robot; else a pending withdrawal is applied; else, when the schedule is due, no
        // relief runs and the robot is available, a due cold trail is revisited or a hint sent.
        private void StepDirector(double clipNow)
        {
            if (_directorStopped)
            {
                if (DoorBusy)
                    return;
                _directorStopped = false;
                if (State.SensePhase == Type05SensePhase.Searching && _searchSource != Type05SearchSource.Real)
                    EndSearch("director off", clipNow);
                return;
            }

            double now = RuleNow;
            if (_withdrawPending)
            {
                ApplyWithdrawal(now, clipNow);
                return;
            }

            if (!DirectorAvailable(now) || now < _director.NextHint || _director.Relieved(now))
                return;

            Type05Config config = Plugin.ModConfig;
            if (config.ColdTrails.Value && VisitTrail(now, config, clipNow))
                return;

            SendHint(now, config, clipNow);
        }

        // Whether an order may take the robot: the director runs, the robot works awake (Idle, Walking, Turning or
        // Working, its step neither asleep nor standing for a sense), no sense, catch, door work, stun or reboot holds it,
        // no sense's walk or stop is still settling, no noise from its wake waits, and no real stimulus reached it for 6 s.
        private bool DirectorAvailable(double now)
        {
            if (_director == null || !_directorRunning)
                return false;

            Type05State state = State;
            Type05Phase phase = state.Phase;
            return (phase == Type05Phase.Idle || phase == Type05Phase.Walking || phase == Type05Phase.Turning || phase == Type05Phase.Working)
                && _step != MotionStep.Asleep && _step != MotionStep.SenseStand
                && state.SensePhase == Type05SensePhase.None
                && !CatchBusy
                && !DoorBusy
                && !this.IsStunned()
                && !_rebooting
                && _senseMove == SenseMove.None && _walkDropped == SenseNext.None
                && (_hearing == null || !_hearing.Pending.Active)
                && _director.Quiet(now);
        }

        // The pending withdrawal from the released player P. It is stored first, so the work loop's next stop already
        // heads for its point, and then: the director's order for P ends, a real search for P runs out within 6 s, a
        // plain investigation of P is given up, and a work turn or walk stops for a fresh stop (a work clip, a settle
        // or a retry finishes first). A hunt, a verify, a catch or another player's sense drops it. A real stimulus since
        // the release wins: with the robot in a sense, the withdrawal is only stored and steers later work stops. Door
        // work drops it, even after a real stimulus.
        private void ApplyWithdrawal(double now, double clipNow)
        {
            _withdrawPending = false;
            Type05SensePhase sense = State.SensePhase;
            ulong client = _withdrawClient;
            bool late = now >= _withdrawPendingUntil;
            bool superseded = _stimuli != _withdrawStimuli && sense != Type05SensePhase.None;
            string effect = null;
            if (!late && superseded && !DoorBusy)
            {
                effect = "stored only (superseded by a real clue)";
            }
            else if (!late && !CatchBusy && !DoorBusy)
            {
                if (sense == Type05SensePhase.Searching)
                    effect = _searchSource != Type05SearchSource.Real
                        ? (_orderClient == client ? "order ends" : null)
                        : (_searchClientId == client ? "search cut" : null);
                else if (sense == Type05SensePhase.Investigating)
                    effect = _senses.ClueSlot == _withdrawSlot && _senses.ClientId(_withdrawSlot) == client ? "investigation given up" : null;
                else if (sense == Type05SensePhase.None)
                    effect = "work";
            }

            if (effect == null)
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director withdraw dropped robot {NetworkObjectId} at {now:F3} client {client}: from {PointText(_withdrawPendingFrom)}, until {_withdrawPendingUntil:F3}, robot {(late ? "late" : CatchBusy ? "catching" : DoorBusy ? "door work" : sense.ToString())}"));
                return;
            }

            _director.BeginWithdrawal(_withdrawPendingFrom, _withdrawPendingUntil);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director withdraw applied robot {NetworkObjectId} at {now:F3} client {client}: {effect}, from {PointText(_withdrawPendingFrom)}, until {_withdrawPendingUntil:F3}"));
            if (superseded)
                return;

            if (sense == Type05SensePhase.Searching)
            {
                if (_searchSource != Type05SearchSource.Real)
                {
                    EndSearch("withdraw", clipNow);
                    return;
                }

                _hunt.ShortenSearch(now + Type05DirectorTuning.WithdrawalSearchSeconds);
                return;
            }

            if (sense == Type05SensePhase.Investigating)
            {
                _senses.Outcome(Type05State.NoTarget, false, false);
                WriteSense(Type05ClipPlan.EndSense(State));
                StopForSense(SenseNext.FreshStop, "withdraw", clipNow);
                return;
            }

            if (_step == MotionStep.Glance || _step == MotionStep.Turn || _step == MotionStep.SmoothTurn
                || _step == MotionStep.HoleWait || _step == MotionStep.Walk)
                StopForSense(SenseNext.FreshStop, "withdraw", clipNow);
        }

        // While a withdrawal lasts, the next work stop is the farthest from its origin of up to 12 AI nodes sampled
        // within 38.1 m of the robot, each snapped to the NavMesh first: a snapped point more than 7.62 m farther from
        // the origin than the robot is (the scan stops at one 30.48 m away). Only that point gets a route, adopted as
        // the leg's. False with no withdrawal, no such point or no complete route: the robot works as usual.
        private bool WithdrawalStop()
        {
            double now = RuleNow;
            if (_director == null || !_director.WithdrawalActive(now) || allAINodes == null)
                return false;

            Vector3 position = transform.position;
            Type05Point origin = _director.WithdrawalFrom;
            Vector3 from = ToVector(origin);
            float here = Vector3.Distance(position, from);
            _nodesInRange.Clear();
            for (int i = 0; i < allAINodes.Length; i++)
            {
                if (allAINodes[i] != null && Vector3.Distance(allAINodes[i].transform.position, position) <= Type05DirectorTuning.WithdrawalRadiusMetres)
                    _nodesInRange.Add(i);
            }

            Type05WorkLoop.SampleOrder(_nodesInRange.Count, _random, _sampleOrder);
            int sampled = Math.Min(_sampleOrder.Count, Type05DirectorTuning.WithdrawalSamples);
            float snap = Type05BodyTuning.Metres(NodeSnapUnits);
            int mask = agent.areaMask;
            int count = 0;
            for (int k = 0; k < sampled; k++)
            {
                if (!NavMesh.SamplePosition(allAINodes[_nodesInRange[_sampleOrder[k]]].transform.position, out NavMeshHit hit, snap, mask))
                    continue;

                _withdrawNodes[count] = hit.position;
                _withdrawAway[count] = Vector3.Distance(hit.position, from);
                count++;
            }

            int best = Type05DirectorRules.PickWithdrawal(here, _withdrawAway, count);
            float required = here + Type05DirectorTuning.WithdrawalMarginMetres;
            if (best >= 0 && RouteTo(_withdrawNodes[best]) == NavMeshPathStatus.PathComplete)
            {
                float route = 0f;
                for (int i = 1; i < _cornerCount; i++)
                    route += Vector3.Distance(_corners[i - 1], _corners[i]);
                _noStopLogged = false;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director withdraw selected robot {NetworkObjectId} at {now:F3}: from {PointText(origin)}, distance {here:F2} m, required {required:F2} m, point ({_stop.x:F2}, {_stop.y:F2}, {_stop.z:F2}) {Vector3.Distance(_stop, from):F2} m away, route {route:F2} m, until {_director.WithdrawalUntil:F3}"));
                return true;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director withdraw unavailable robot {NetworkObjectId} at {now:F3}: from {PointText(origin)}, distance {here:F2} m, required {required:F2} m, {count} of {sampled} sampled nodes on the NavMesh, {(best < 0 ? "none far enough" : "route none")}, until {_director.WithdrawalUntil:F3}"));
            return false;
        }

        // The withdrawal's work leg reached its point.
        private void WithdrawalArrived(Vector3 position)
        {
            _withdrawLeg = false;
            if (_director == null)
                return;

            Type05Point origin = _director.WithdrawalFrom;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director withdraw arrived robot {NetworkObjectId} at {RuleNow:F3}: ({position.x:F2}, {position.y:F2}, {position.z:F2}) {Vector3.Distance(position, ToVector(origin)):F2} m from {PointText(origin)}, until {_director.WithdrawalUntil:F3}"));
        }

        // The cold-trail visit: expired trails go, then the first due trail of a player who is not calm is checked. A
        // reachable one begins the revisit and is removed; an unreachable one waits 20 s and the hints run this step.
        private bool VisitTrail(double now, Type05Config config, double clipNow)
        {
            int expired = _director.ExpireTrails(now);
            if (expired > 0)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] cold trail expired robot {NetworkObjectId} at {now:F3}: {expired} trails, count {_director.TrailCount}"));

            int index = _director.DueTrail(now, out int deferred);
            if (deferred != _trailsDeferred)
            {
                _trailsDeferred = deferred;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] cold trail deferred robot {NetworkObjectId} at {now:F3}: {deferred} due trails wait for a calm owner, count {_director.TrailCount}"));
            }

            if (index < 0)
                return false;

            Type05Point trail = _director.TrailPoint(index);
            ulong owner = _director.TrailOwner(index);
            if (!RevisitPoint(trail, out Type05Point point, out float length))
            {
                _director.TrailFailed(index, now);
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] cold trail failed robot {NetworkObjectId} at {now:F3}: point {PointText(trail)}, owner {ClientText(owner)}, no reachable NavMesh point, due {_director.TrailDue(index):F3}, count {_director.TrailCount}"));
                return false;
            }

            _director.TrailAccepted(index);
            float approach = Type05DirectorRules.ApproachSeconds(length, config.WalkSpeed.Value);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] cold trail accepted robot {NetworkObjectId} at {now:F3}: point {PointText(trail)} -> {PointText(point)}, owner {ClientText(owner)}, path {length:F2} m, count {_director.TrailCount}"));
            BeginOrder(Type05SearchSource.ColdTrail, point, approach, owner, now, clipNow);
            _director.RevisitBegun(now, config.DirectorIntervalSeconds.Value);
            return true;
        }

        // A trail's point on the NavMesh within 2.032 m across and 1.016 m up or down, with a complete route from the robot.
        private bool RevisitPoint(Type05Point trail, out Type05Point point, out float length)
        {
            point = default;
            length = 0f;
            const float across = Type05DirectorTuning.RevisitSnapMetres;
            const float rise = Type05DirectorTuning.RevisitSnapHeightMetres;
            if (!NavMesh.SamplePosition(ToVector(trail), out NavMeshHit hit, Mathf.Sqrt(across * across + rise * rise), agent.areaMask))
                return false;

            point = ToPoint(hit.position);
            return Type05Point.PlanarDistance(trail, point) <= across && Math.Abs(point.Y - trail.Y) <= rise
                && _world.PathLength(ToPoint(transform.position), point, out length);
        }

        // Up to three hint attempts: the selected player's zone is searched for a point, once more at a wider radius;
        // a point begins the hint's order, a zone without one keeps that player out for a while. No selectable player
        // or three failures back the schedule off; the line marks only the start of a run with no selectable player.
        private void SendHint(double now, Type05Config config, double clipNow)
        {
            PlayerControllerB[] players = StartOfRound.Instance.allPlayerScripts;
            int slots = Math.Min(players.Length, _director.Slots);
            for (int slot = 0; slot < _directorSelectable.Length; slot++)
            {
                PlayerControllerB player = slot < slots ? players[slot] : null;
                _directorSelectable[slot] = player != null && player.isPlayerControlled && !player.isPlayerDead
                    && player.actualClientId == _director.Client(slot) && player.isInsideFactory && PlayerIsTargetable(player)
                    && !(_catchLive && _catchSlot == slot && _catchClientId == player.actualClientId);
                _directorTried[slot] = false;
            }

            bool adaptive = config.AdaptivePressure.Value && config.SearchTactics.Value;
            int strength = config.DirectorStrength.Value;
            for (int attempt = 0; attempt < Type05DirectorTuning.HintAttempts; attempt++)
            {
                int slot = _director.Select(now, adaptive, _directorSelectable, _directorTried);
                if (slot < 0)
                {
                    _director.NoPlayer(now);
                    if (!_directorNoPlayer)
                        Plugin.Log.LogInfo(FormattableString.Invariant(
                            $"[Type05] director attempt no player robot {NetworkObjectId} at {now:F3}: retrying every {Type05DirectorTuning.NoPlayerRetrySeconds:F0} s until a player is selectable"));
                    _directorNoPlayer = true;
                    return;
                }

                _directorNoPlayer = false;
                _directorTried[slot] = true;
                ulong clientId = _director.Client(slot);
                // The player's feet feed only the zone's anchor, the hint point's distance from them and the hint line.
                Type05Point feet = ToPoint(players[slot].transform.position);
                _director.Zone(slot, feet, now, config.DirectorRadius.Value, strength, adaptive, out Type05DirectorZone zone);
                float radius = zone.Radius;
                bool found = HintPoint(zone.Anchor, radius, feet, out Type05Point point, out float length);
                if (!found)
                {
                    radius = Math.Min(Type05DirectorTuning.RadiusRetryMax, radius * Type05DirectorTuning.RadiusRetryFactor);
                    found = HintPoint(zone.Anchor, radius, feet, out point, out length);
                }

                if (!found)
                {
                    _director.ZoneFailed(slot, now);
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] director attempt failed robot {NetworkObjectId} at {now:F3} slot {slot} client {clientId}: no hint point within {radius:F2} m of {PointText(zone.Anchor)}, zone failures {_director.ZoneFailures(slot)}, excluded until {_director.ZoneFailureUntil(slot):F3}"));
                    continue;
                }

                double quiet = now - _director.LastEncounter(slot);
                _director.Assigned(slot, now, config.DirectorIntervalSeconds.Value, strength);
                float approach = Type05DirectorRules.ApproachSeconds(length, config.WalkSpeed.Value);
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] director hint robot {NetworkObjectId} at {now:F3} slot {slot} client {clientId}: anchor {PointText(zone.Anchor)} ({(zone.FromNoise ? "noise" : "grid")}), point {PointText(point)}, radius {radius:F2} m, anchor distance {Type05Point.Distance(point, zone.Anchor):F2} m, player distance {Type05Point.Distance(point, feet):F2} m, quiet {quiet:F1} s, interval {_director.NextHint - now:F2} s, path {length:F2} m, approach {approach:F1} s"));
                BeginOrder(Type05SearchSource.Hint, point, approach, clientId, now, clipNow);
                _director.HintBegun(slot, now);
                return;
            }

            _director.AttemptsFailed(now);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director attempt failed robot {NetworkObjectId} at {now:F3}: {Type05DirectorTuning.HintAttempts} attempts, failures {_director.FailedAttempts}, next {_director.NextHint:F3}"));
        }

        // Up to 12 samples in the annulus round anchor (0.25 to 1 of radius) at the anchor's height, each snapped to the
        // NavMesh within 2.032 m and tested by the hint point rule; at most 4 of them get a route from the robot. The
        // first with a complete route wins, with its length.
        private bool HintPoint(Type05Point anchor, float radius, Type05Point feet, out Type05Point point, out float length)
        {
            point = default;
            length = 0f;
            int mask = agent.areaMask;
            Type05Point robot = ToPoint(transform.position);
            int queries = 0;
            for (int i = 0; i < Type05DirectorTuning.CandidateAttempts && queries < Type05DirectorTuning.PathQueries; i++)
            {
                double angle = _random.NextDouble() * 2.0 * Math.PI;
                float distance = radius * (Type05DirectorTuning.AnnulusInner + (1f - Type05DirectorTuning.AnnulusInner) * (float)_random.NextDouble());
                Vector3 wanted = new Vector3(anchor.X + distance * (float)Math.Cos(angle), anchor.Y, anchor.Z + distance * (float)Math.Sin(angle));
                if (!NavMesh.SamplePosition(wanted, out NavMeshHit hit, Type05DirectorTuning.RevisitSnapMetres, mask))
                    continue;

                Type05Point candidate = ToPoint(hit.position);
                if (!Type05DirectorRules.HintPointOk(candidate, anchor, radius, feet))
                    continue;

                queries++;
                if (_world.PathLength(robot, candidate, out length))
                {
                    point = candidate;
                    return true;
                }
            }

            length = 0f;
            return false;
        }

        // An order begins the common search at point for no player, its first deadline the approach.
        private void BeginOrder(Type05SearchSource source, Type05Point point, float approach, ulong owner, double now, double clipNow)
        {
            _orderClient = owner;
            string reason = source == Type05SearchSource.Hint ? "director hint" : "cold trail";
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director order begin robot {NetworkObjectId} at {now:F3}: {source}, point {PointText(point)}, approach {approach:F1} s, for client {ClientText(owner)}"));
            BeginSearch(Type05State.NoTarget, Type05SearchInput.NoClient, ToVector(point), reason, false, clipNow, source, approach);
        }

        // A real clue took over the order's search: from now on it is a real search for the clue's client.
        private void PromoteOrder(ulong clientId, string clue, double now)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director order promote robot {NetworkObjectId} at {now:F3}: {_searchSource} by {clue}, client {ClientText(clientId)}"));
            _searchSource = Type05SearchSource.Real;
            _searchClientId = clientId;
            _searchTrailOwner = TrailOwner(clientId);
            _searchRestartDue = false;
        }

        // A real search ran out at its deadline: with the director running and ColdTrails on, its point is a cold trail
        // for its trail owner.
        private void RecordColdTrail(double now)
        {
            if (_director == null || !_directorRunning || !Plugin.ModConfig.ColdTrails.Value)
                return;

            Type05Point point = _hunt.SearchPoint;
            ulong owner = _searchTrailOwner;
            if (!_director.RecordTrail(point, owner, now, _random.NextDouble(), out bool evicted))
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] cold trail duplicate robot {NetworkObjectId} at {now:F3}: point {PointText(point)}, owner {ClientText(owner)}, count {_director.TrailCount}"));
                return;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] cold trail stored robot {NetworkObjectId} at {now:F3}: point {PointText(point)}, owner {ClientText(owner)}, due {_director.TrailDue(_director.TrailCount - 1):F3}, count {_director.TrailCount}{(evicted ? ", oldest evicted" : "")}"));
        }

        // A sight, a scan, a hunt retarget, a search cue or an admitted noise reached the robot.
        private void DirectorStimulus(double now)
        {
            if (_director == null)
                return;

            _director.Stimulus(now);
            _stimuli++;
        }

        // A player's noise offered to the robot heats their record and marks its noise anchor; it never moves the robot.
        private void DirectorNoise(in Type05Noise noise, double now)
        {
            if (_director == null || !_directorRunning || !noise.HasClient)
                return;

            _director.Noise(noise.Slot, noise.ClientId, noise.Kind,
                Type05Hearing.Range(noise.Loudness, noise.Kind, HearingSettings()), noise.Position, now);
        }

        // A hunt ended with a flight its search keeps: one more escape, with AdaptivePressure and SearchTactics on.
        private void DirectorEscape(double now)
        {
            Type05Config config = Plugin.ModConfig;
            if (_director == null || !_directorRunning || !config.AdaptivePressure.Value || !config.SearchTactics.Value)
                return;

            _director.Escaped(now, true);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director escape robot {NetworkObjectId} at {now:F3}: escapes {_director.Escapes}"));
        }

        private void LogRecord(int slot, Type05DirectorTrack track, ulong before, ulong clientId, PlayerControllerB player, double now)
        {
            string removed = player == null || !player.isPlayerDead ? "left" : "died";
            string line = track == Type05DirectorTrack.Created
                ? FormattableString.Invariant($"created client {clientId}")
                : track == Type05DirectorTrack.Removed
                    ? FormattableString.Invariant($"removed client {before} ({removed})")
                    : FormattableString.Invariant($"removed client {before} (replaced), created client {clientId}");
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] director record robot {NetworkObjectId} at {now:F3} slot {slot}: {line}"));
            int orphaned = _director.OrphanedTrails;
            if (orphaned > 0)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] cold trail orphaned robot {NetworkObjectId} at {now:F3} slot {slot}: {orphaned} trails of client {before} lost their owner, count {_director.TrailCount}"));
        }

        private static string ClientText(ulong clientId) =>
            clientId == Type05DirectorMind.NoOwner ? "none" : clientId.ToString(CultureInfo.InvariantCulture);

        private static string PointText(Type05Point point) =>
            FormattableString.Invariant($"({point.X:F2}, {point.Y:F2}, {point.Z:F2})");
    }
}
