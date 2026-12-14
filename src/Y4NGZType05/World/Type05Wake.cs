using System;
using UnityEngine;
using Y4NGZType05.Patches;

namespace Y4NGZType05.World
{
    /// <summary>
    /// The host's side of the dormant start: the round's wake rules and Random, the roll gate on the
    /// enemy type, the decision handed from a spawn to the robot it creates, and the mind. Every member
    /// acts on the server only, except <see cref="Reset"/>, which also clears a client.
    /// </summary>
    internal static class Type05Wake
    {
        // Salts the map seed so the round's Random differs from vanilla's seeded generators.
        private const int RoundSeedSalt = 0x54303035;

        internal static readonly Type05WakeRules Rules = new Type05WakeRules();

        private static System.Random _random;
        private static Type05SpawnDecision _pending;
        private static bool _hasPending;

        /// <summary>The placement ran this round on the host; the roll gate applies only then.</summary>
        internal static bool RoundActive { get; private set; }

        /// <summary>The host's own SpawnEnemyGameObject call for a waking mind is in progress.</summary>
        internal static bool OwnSpawn { get; private set; }

        /// <summary>The robot that is the held or awake mind; null while a roll's mind waits for its robot or none exists.</summary>
        internal static Type05AI Mind { get; private set; }

        /// <summary>The rules clock, host only.</summary>
        internal static double RulesNow => Time.timeAsDouble;

        /// <summary>One Random for the round's placement and wake rules, seeded from the map seed on first use.</summary>
        internal static System.Random Random
        {
            get
            {
                if (_random == null)
                    _random = new System.Random((StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0) ^ RoundSeedSalt);
                return _random;
            }
        }

        internal static bool HasPending => _hasPending;

        /// <summary>Closes the vanilla roll to Type-05 while the rules cannot take one.</summary>
        internal static void ApplyGate()
        {
            EnemyType type = Plugin.Type05EnemyType;
            if (type != null)
                type.spawningDisabled = RoundActive && !Rules.CanTakeRoll;
        }

        internal static void BeginRound(int bodies)
        {
            Rules.BeginRound(bodies);
            RoundActive = true;
            ApplyGate();
        }

        internal static void Put(Type05SpawnDecision decision)
        {
            _pending = decision;
            _hasPending = true;
        }

        internal static bool TryTake(out Type05SpawnDecision decision)
        {
            decision = _pending;
            bool had = _hasPending;
            _pending = Type05SpawnDecision.None;
            _hasPending = false;
            return had;
        }

        internal static void SetMind(Type05AI ai)
        {
            Mind = ai;
        }

        internal static void OnLanded()
        {
            double now = RulesNow;
            Type05WakeWindow window = Plugin.ModConfig.WakeWindow;
            Rules.NoteLanded(now, window, Random);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] landed t={Rules.LandedAt:F2} day={DayTime():F1} earliestWake={Rules.EarliestWakeAt:F2} delay={Rules.EarliestWakeAt - Rules.LandedAt:F1}s window={window.MinSeconds:F1}-{window.MaxSeconds:F1}s"));
        }

        internal static void OnRollPicked(RoundManager round, EnemyVent vent, float spawnTime)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] roll picked t={RulesNow:F2} day={DayTime():F1} emerges={spawnTime:F1} vent='{vent.name}' power={round.currentEnemyPower:F1}/{round.currentMaxInsidePower:F1} spawned={Plugin.Type05EnemyType.numberSpawned}"));
        }

        /// <summary>A roll's vent spawn time came; it never opens the vent or spawns from it.</summary>
        internal static void OnRollEmerged(RoundManager round, EnemyVent vent)
        {
            vent.occupied = false;
            double now = RulesNow;
            DropGoneBodies();
            Type05SpawnDecision decision = Rules.OnSpawn(now, Type05SpawnSource.Roll, Random);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] roll emerged t={now:F2} day={DayTime():F1} outcome={decision.Outcome} body={decision.Body} earliestWake={Rules.EarliestWakeAt:F2} power={round.currentEnemyPower:F1}/{round.currentMaxInsidePower:F1}"));
            // Only a robot spawned now is this vent's enemy for LethalLevelLoader.
            if (decision.Outcome != Type05SpawnOutcome.WakeNow)
                LethalLevelLoaderVentCache.Clear(vent);

            switch (decision.Outcome)
            {
                case Type05SpawnOutcome.WakeNow:
                    SpawnMindAt(round, decision, vent);
                    break;
                case Type05SpawnOutcome.Hold:
                    // Tick spawns the robot at the held body once the earliest wake time passes.
                    break;
                case Type05SpawnOutcome.RiseInPlace:
                    // The rules keep a roll out of RiseInPlace while no body is left; undo the mind it made.
                    Plugin.Log.LogWarning("[Type05] a roll rose in place, which the rules never give a roll; declining it.");
                    Rules.ReleaseMind(bodyRemains: true);
                    RefundRoll(round);
                    break;
                default:
                    RefundRoll(round);
                    break;
            }

            ApplyGate();
        }

        /// <summary>
        /// A direct spawn of Type-05 by anything but the host's own wake: decides it and, for a body, moves the
        /// spawn onto it. False when the spawn must not create a robot.
        /// </summary>
        internal static bool OnForcedSpawn(ref Vector3 position, ref float yaw)
        {
            double now = RulesNow;
            DropGoneBodies();
            Type05SpawnDecision decision = Rules.OnSpawn(now, Type05SpawnSource.Forced, Random);
            bool create = true;
            switch (decision.Outcome)
            {
                case Type05SpawnOutcome.WakeNow:
                case Type05SpawnOutcome.Hold:
                    if (Type05Bodies.TryGetPose(decision.Body, out Vector3 bodyPosition, out float bodyYaw))
                    {
                        position = bodyPosition;
                        yaw = bodyYaw;
                    }

                    Put(decision);
                    break;
                case Type05SpawnOutcome.RiseInPlace:
                    Put(decision);
                    break;
                default:
                    create = false;
                    break;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] forced spawn t={now:F2} outcome={decision.Outcome} body={decision.Body} wakeAt={decision.WakeAt:F2} pos=({position.x:F2},{position.y:F2},{position.z:F2})"));
            ApplyGate();
            return create;
        }

        /// <summary>A Type-05 robot spawned with no decision waiting: a spawner that bypassed SpawnEnemyGameObject or its random type.</summary>
        internal static Type05SpawnDecision OnUnannouncedSpawn()
        {
            double now = RulesNow;
            DropGoneBodies();
            Type05SpawnDecision decision = Rules.OnSpawn(now, Type05SpawnSource.Forced, Random);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] forced spawn (unannounced) t={now:F2} outcome={decision.Outcome} body={decision.Body} wakeAt={decision.WakeAt:F2}"));
            ApplyGate();
            return decision;
        }

        /// <summary>
        /// A decision still waiting after its spawn returned was taken by no robot. Its body stays dormant; a
        /// roll's charge comes back as for a declined roll, and a forced spawn was never charged.
        /// </summary>
        internal static void OnTakeOrphan(RoundManager round)
        {
            if (!TryTake(out Type05SpawnDecision decision))
                return;

            Plugin.Log.LogWarning(FormattableString.Invariant(
                $"[Type05] no robot took the spawn decision outcome={decision.Outcome} body={decision.Body} source={decision.Source}; the body stays dormant."));
            Rules.ReleaseMind(bodyRemains: true);
            if (decision.Source == Type05SpawnSource.Roll)
                RefundRoll(round);
            ApplyGate();
        }

        /// <summary>Wakes a held mind once its earliest wake time passes; a cheap no-op otherwise.</summary>
        internal static void Tick(RoundManager round)
        {
            if (!Rules.IsHeld)
                return;

            // The earliest wake time is infinity before landing.
            double now = RulesNow;
            if (now < Rules.EarliestWakeAt)
                return;

            DropGoneBodies();
            Type05SpawnDecision decision = Rules.Tick(now);
            if (decision.Outcome != Type05SpawnOutcome.WakeNow)
                return;

            if (decision.Source == Type05SpawnSource.Roll)
            {
                SpawnMindAt(round, decision, null);
            }
            else if (Mind != null)
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] wake t={decision.WakeAt:F2} source={decision.Source} body={decision.Body} (held robot)"));
                Mind.BeginWaking();
            }
            else
            {
                Plugin.Log.LogWarning(FormattableString.Invariant($"[Type05] the held mind of body {decision.Body} has no robot; releasing it."));
                Rules.ReleaseMind(bodyRemains: false);
            }

            ApplyGate();
        }

        /// <summary>Host: wakes a held Dormant mind immediately when an Afterlife ghost possesses it so Tick never wakes it twice.</summary>
        internal static bool WakeHeldForPossession(Type05AI ai)
        {
            if (Mind != ai || !Rules.IsHeld)
                return true;

            if (!Rules.ForceWakeHeld())
                return false;

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] wake forced by possession t={RulesNow:F2} body={Rules.MindBody}"));
            ApplyGate();
            return true;
        }

        /// <summary>The server despawned the mind's robot.</summary>
        internal static void OnMindRemoved(Type05AI ai, int body)
        {
            if (Mind != ai)
            {
                Plugin.Log.LogInfo("[Type05] a robot that is not this round's mind despawned; the rules are unchanged.");
                return;
            }

            bool released = Rules.ReleaseMind(bodyRemains: false);
            Mind = null;
            bool bodyDespawned = Type05Bodies.DespawnBody(body);
            ApplyGate();
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] mind released t={RulesNow:F2} rules={released} body={body} bodyDespawned={bodyDespawned} canTakeRoll={Rules.CanTakeRoll}"));
        }

        /// <summary>
        /// The awake mind moved from body from into body to. A body left destroyed is gone for the round, so no roll
        /// can wake it; one left resting or shut down stays dormant.
        /// </summary>
        internal static void OnMindMoved(int from, int to, bool fromDestroyed)
        {
            if (!Rules.SetMindBody(to))
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] the wake rules refused the mind's move from body {from} to body {to} t={RulesNow:F2}; mindBody={Rules.MindBody} awake={Rules.IsAwake}"));
            if (fromDestroyed)
                Rules.RemoveBody(from, Random, out _);
            ApplyGate();
        }

        /// <summary>
        /// Body index went on the server without a wake or a reset (another mod, a debug tool). The mind's ledger never
        /// offers it again and the rules drop it; a held roll at it moves to another dormant body or, with none left, ends
        /// with no robot and its power refunded, as a declined roll does. A body the rules no longer count on changes
        /// nothing more.
        /// </summary>
        internal static void OnBodyRemoved(int body)
        {
            Mind?.OnBodyRemovedHandover(body);
            if (!Rules.RemoveBody(body, Random, out Type05SpawnDecision heldRoll))
                return;

            Plugin.Log.LogWarning(FormattableString.Invariant(
                $"[Type05] body {body} is gone without a wake or a reset t={RulesNow:F2}; dormant={Rules.DormantCount} heldRoll={heldRoll.Outcome} heldBody={heldRoll.Body}"));
            // A roll never rises in place (see OnRollEmerged), so either answer ends the held roll with no robot.
            if (heldRoll.Outcome == Type05SpawnOutcome.Decline || heldRoll.Outcome == Type05SpawnOutcome.RiseInPlace)
            {
                Rules.ReleaseMind(bodyRemains: true);
                RoundManager round = RoundManager.Instance;
                if (round != null)
                    RefundRoll(round);
            }

            ApplyGate();
        }

        /// <summary>
        /// The ship is leaving: no spawn wakes or rises any more and no hand-over commits, while a robot already spawned
        /// stays until unload.
        /// </summary>
        internal static void OnShipLeave()
        {
            Rules.CloseRound();
            Mind?.OnShipLeaveHandover();
            ApplyGate();
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] ship leaving t={RulesNow:F2} day={DayTime():F1}; rules closed, every spawn declined until reset, held={Rules.IsHeld} awake={Rules.IsAwake} mindBody={Rules.MindBody}"));
        }

        /// <summary>
        /// Forgets the round: with forgetRound (the server, or any machine when a session starts) the rules, Random,
        /// pending decision and mind; on every machine the roll gate opens, so spawningDisabled is never left true.
        /// </summary>
        internal static void Reset(bool forgetRound)
        {
            if (forgetRound)
            {
                Rules.EndRound();
                RoundActive = false;
                _random = null;
                _pending = Type05SpawnDecision.None;
                _hasPending = false;
                OwnSpawn = false;
                Mind = null;
            }

            if (Plugin.Type05EnemyType != null)
                Plugin.Type05EnemyType.spawningDisabled = false;
        }

        // A roll's mind wakes at its body. vent is the roll's vent when the mind wakes at its emergence, else null.
        private static void SpawnMindAt(RoundManager round, Type05SpawnDecision decision, EnemyVent vent)
        {
            if (!Type05Bodies.TryGetPose(decision.Body, out Vector3 position, out float yaw))
            {
                Plugin.Log.LogWarning(FormattableString.Invariant($"[Type05] cannot wake body {decision.Body}: no pose; it stays dormant."));
                Rules.ReleaseMind(bodyRemains: true);
                LethalLevelLoaderVentCache.Clear(vent);
                RefundRoll(round);
                return;
            }

            Put(decision);
            OwnSpawn = true;
            try
            {
                round.SpawnEnemyGameObject(position, yaw, -1, Plugin.Type05EnemyType);
            }
            finally
            {
                OwnSpawn = false;
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] wake t={decision.WakeAt:F2} source={decision.Source} body={decision.Body} pos=({position.x:F2},{position.y:F2},{position.z:F2}) power={round.currentEnemyPower:F1}/{round.currentMaxInsidePower:F1}"));
        }

        // Every body the rules may pick or wake at is checked first: one no longer spawned here leaves the rules.
        private static void DropGoneBodies()
        {
            for (int body = 0; body < Rules.BodyCount; body++)
            {
                if (!Type05Body.TryGet(body, out _))
                    OnBodyRemoved(body);
            }
        }

        // A roll that ends without a robot gives back what it charged, as a vanilla death does.
        private static void RefundRoll(RoundManager round)
        {
            float before = round.currentEnemyPower;
            round.currentEnemyPower = Type05RollRefund.PowerAfterDecline(before, Plugin.Type05EnemyType.PowerLevel);
            round.cannotSpawnMoreInsideEnemies = false;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] roll left no robot; power refunded {before:F1} -> {round.currentEnemyPower:F1}"));
        }

        private static float DayTime() => TimeOfDay.Instance != null ? TimeOfDay.Instance.currentDayTime : -1f;
    }
}
