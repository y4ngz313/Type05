using System;

namespace Y4NGZType05
{
    /// <summary>
    /// What a catch does: a standing throw, a low throw (the player carried low), a slap with the left or right hand, or an
    /// execution (the player held by the neck and killed).
    /// </summary>
    internal enum Type05CatchAction : byte
    {
        None = 0,
        Throw = 1,
        LowThrow = 2,
        SlapLeft = 3,
        SlapRight = 4,
        Execute = 5,
    }

    /// <summary>Where a catch stands on the host: Reserved (the robot claimed the player), Held, Thrown (in flight, then until the thrown record ends).</summary>
    internal enum Type05CatchStage : byte
    {
        None = 0,
        Reserved = 1,
        Held = 2,
        Thrown = 3,
    }

    /// <summary>One step of a catch on the victim's machine. Control is the lock grant; the others are the events the clip's table fires.</summary>
    internal enum Type05CatchEffect : byte
    {
        None = 0,
        Control = 1,
        Pickup = 2,
        Launch = 3,
        Damage = 4,
        Release = 5,
        Kill = 6,
    }

    /// <summary>What a victim's machine reports to the host: the catch Refused, Cancelled, the thrown player Landed, or the execution's kill refused.</summary>
    internal enum Type05CatchStatus : byte
    {
        None = 0,
        Refused = 1,
        Cancelled = 2,
        Landed = 3,
        KillRefused = 4,
    }

    /// <summary>Why the victim's machine lets a thrown victim go: not yet (None), at their own landing, or at the launch cap.</summary>
    internal enum Type05ThrowRelease : byte
    {
        None = 0,
        Landed = 1,
        Cap = 2,
    }

    /// <summary>
    /// A catch's effects over its clip, in the order the table fires them: the clip's effect times in seconds, never
    /// decreasing. A hold clip fires Pickup, Launch, Damage and Release; an execution fires Pickup and Kill; a slap fires
    /// Damage.
    /// </summary>
    internal sealed class Type05CatchTimeline
    {
        private const string HoldEvents = "pickup, throw, damage and release";

        private readonly float[] _times;
        private readonly Type05CatchEffect[] _effects;

        private Type05CatchTimeline(float[] times, Type05CatchEffect[] effects)
        {
            _times = times;
            _effects = effects;
        }

        public int Count => _times.Length;

        public float TimeAt(int index) => _times[index];

        public Type05CatchEffect EffectAt(int index) => _effects[index];

        /// <summary>The time of the timeline's first effect of that kind, or -1 when it has none.</summary>
        public float TimeOf(Type05CatchEffect effect)
        {
            for (int i = 0; i < _effects.Length; i++)
            {
                if (_effects[i] == effect)
                {
                    return _times[i];
                }
            }

            return -1f;
        }

        /// <summary>
        /// Compiles the timeline of every action, indexed by Type05CatchAction (None is null), or returns null with the
        /// reason in error. A hold clip needs exactly one pickup, throw, damage and release row, in file order with
        /// non-decreasing times, pickup before the throw, the throw no later than the damage and pickup before the release.
        /// The execution clip needs exactly one pickup and one damage row, pickup first, and no throw or release row; its
        /// damage row is the kill. A slap fires its damage at SlapDamageSeconds, which no table row holds.
        /// </summary>
        public static Type05CatchTimeline[] Compile(Type05RawTables tables, out string error)
        {
            var timelines = new Type05CatchTimeline[(int)Type05CatchAction.Execute + 1];
            error = null;
            for (int i = 1; i < timelines.Length; i++)
            {
                var action = (Type05CatchAction)i;
                Type05CatchTimeline timeline = action == Type05CatchAction.Execute ? CompileExecution(tables, action, out error)
                    : Type05CatchRules.Throws(action) ? CompileHold(tables, action, out error)
                    : Slap();
                if (timeline == null)
                {
                    return null;
                }

                timelines[i] = timeline;
            }

            return timelines;
        }

        private static Type05CatchTimeline Slap() =>
            new Type05CatchTimeline(new[] { Type05CatchTuning.SlapDamageSeconds }, new[] { Type05CatchEffect.Damage });

        private static Type05CatchTimeline CompileHold(Type05RawTables tables, Type05CatchAction action, out string error)
        {
            string clip = Type05ClipPlan.StateName(Type05CatchRules.Clip(action));
            if (tables == null || tables.Gameplay == null || !tables.Gameplay.TryGetValue(clip, out var rows))
            {
                error = $"clip '{clip}' has no {HoldEvents} rows";
                return null;
            }

            var times = new float[rows.Count];
            var effects = new Type05CatchEffect[rows.Count];
            float pickup = -1f, launch = -1f, damage = -1f, release = -1f;
            for (int i = 0; i < rows.Count; i++)
            {
                Type05RawGameplayEvent row = rows[i];
                if (i > 0 && row.Time < times[i - 1])
                {
                    error = $"clip '{clip}' lists its {HoldEvents} rows out of time order";
                    return null;
                }

                times[i] = row.Time;
                effects[i] = row.Effect;
                bool repeated;
                switch (row.Effect)
                {
                    case Type05CatchEffect.Pickup:
                        repeated = pickup >= 0f;
                        pickup = row.Time;
                        break;
                    case Type05CatchEffect.Launch:
                        repeated = launch >= 0f;
                        launch = row.Time;
                        break;
                    case Type05CatchEffect.Damage:
                        repeated = damage >= 0f;
                        damage = row.Time;
                        break;
                    default:
                        repeated = release >= 0f;
                        release = row.Time;
                        break;
                }

                if (repeated)
                {
                    error = $"clip '{clip}' has more than one {row.Effect} row";
                    return null;
                }
            }

            string missing = pickup < 0f ? "pickup" : launch < 0f ? "throw" : damage < 0f ? "damage" : release < 0f ? "release" : null;
            if (missing != null)
            {
                error = $"clip '{clip}' has no {missing} row";
                return null;
            }

            if (!(pickup < launch && launch <= damage && pickup < release))
            {
                error = $"clip '{clip}' must fire pickup before the throw, the throw no later than the damage and pickup before the release";
                return null;
            }

            error = null;
            return new Type05CatchTimeline(times, effects);
        }

        private static Type05CatchTimeline CompileExecution(Type05RawTables tables, Type05CatchAction action, out string error)
        {
            string clip = Type05ClipPlan.StateName(Type05CatchRules.Clip(action));
            if (tables == null || tables.Gameplay == null || !tables.Gameplay.TryGetValue(clip, out var rows))
            {
                error = $"clip '{clip}' has no pickup and damage rows";
                return null;
            }

            float pickup = -1f, kill = -1f;
            for (int i = 0; i < rows.Count; i++)
            {
                Type05RawGameplayEvent row = rows[i];
                bool isPickup = row.Effect == Type05CatchEffect.Pickup;
                if (!isPickup && row.Effect != Type05CatchEffect.Damage)
                {
                    error = $"clip '{clip}' has a {row.Effect} row, which an execution never fires";
                    return null;
                }

                if ((isPickup ? pickup : kill) >= 0f)
                {
                    error = $"clip '{clip}' has more than one {row.Effect} row";
                    return null;
                }

                if (isPickup)
                    pickup = row.Time;
                else
                    kill = row.Time;
            }

            string missing = pickup < 0f ? "pickup" : kill < 0f ? "damage" : null;
            if (missing != null)
            {
                error = $"clip '{clip}' has no {missing} row";
                return null;
            }

            if (!(pickup < kill))
            {
                error = $"clip '{clip}' must fire pickup before the damage";
                return null;
            }

            error = null;
            return new Type05CatchTimeline(new[] { pickup, kill }, new[] { Type05CatchEffect.Pickup, Type05CatchEffect.Kill });
        }
    }

    /// <summary>
    /// Walks a timeline as the clip's elapsed time advances. Each effect fires once, in table order, one per TryNext call;
    /// the caller loops until it returns false. Live is true from Begin until Cancel.
    /// </summary>
    internal struct Type05CatchCursor
    {
        private Type05CatchTimeline _timeline;
        private int _next;
        private bool _live;

        public bool Live => _live;

        public void Begin(Type05CatchTimeline timeline)
        {
            _timeline = timeline;
            _next = 0;
            _live = timeline != null;
        }

        public bool TryNext(float elapsed, out Type05CatchEffect effect)
        {
            if (_live && _next < _timeline.Count && _timeline.TimeAt(_next) <= elapsed)
            {
                effect = _timeline.EffectAt(_next++);
                return true;
            }

            effect = Type05CatchEffect.None;
            return false;
        }

        /// <summary>Nothing fires after this.</summary>
        public void Cancel()
        {
            _live = false;
        }
    }

    /// <summary>
    /// The victim's machine's record of one robot's catch: the serial it follows, the effects applied to it and whether it
    /// was cancelled. Serials start at 1 and only rise.
    /// </summary>
    internal struct Type05CatchLedger
    {
        private byte _applied;
        private bool _cancelled;

        public int Serial { get; private set; }

        /// <summary>
        /// Applies effect of serial once. A serial below the ledger's, a stale snapshot, a cancelled serial, an effect
        /// already applied and a Launch or Kill before Control are refused; a higher serial starts the ledger over.
        /// </summary>
        public bool TryApply(int serial, Type05CatchEffect effect, int snapshotSerial, Type05CatchStage snapshotStage)
        {
            if (effect == Type05CatchEffect.None || Type05CatchRules.Stale(serial, snapshotSerial, snapshotStage) || serial < Serial)
            {
                return false;
            }

            if (serial > Serial)
            {
                Serial = serial;
                _applied = 0;
                _cancelled = false;
            }

            int bit = 1 << (int)effect;
            bool needsControl = effect == Type05CatchEffect.Launch || effect == Type05CatchEffect.Kill;
            if (_cancelled || (_applied & bit) != 0 || (needsControl && (_applied & (1 << (int)Type05CatchEffect.Control)) == 0))
            {
                return false;
            }

            _applied |= (byte)bit;
            return true;
        }

        /// <summary>Marks serial cancelled; a serial above the ledger's starts the ledger over, cancelled. A lower serial changes nothing.</summary>
        public void Cancel(int serial)
        {
            if (serial < Serial)
            {
                return;
            }

            if (serial > Serial)
            {
                Serial = serial;
                _applied = 0;
            }

            _cancelled = true;
        }

        public void Reset()
        {
            Serial = 0;
            _applied = 0;
            _cancelled = false;
        }
    }

    /// <summary>
    /// The host's record of who survived a catch, per player slot: the client that held the slot then. A new holder of the
    /// slot inherits nothing. Storage is fixed at construction.
    /// </summary>
    internal sealed class Type05CatchHistory
    {
        private readonly ulong[] _clients;
        private readonly bool[] _marked;

        public Type05CatchHistory(int slots)
        {
            _clients = new ulong[slots];
            _marked = new bool[slots];
        }

        public void MarkSurvived(int slot, ulong clientId)
        {
            if ((uint)slot < (uint)_marked.Length)
            {
                _clients[slot] = clientId;
                _marked[slot] = true;
            }
        }

        public bool Survived(int slot, ulong clientId) =>
            (uint)slot < (uint)_marked.Length && _marked[slot] && _clients[slot] == clientId;

        public void Clear()
        {
            Array.Clear(_marked, 0, _marked.Length);
            Array.Clear(_clients, 0, _clients.Length);
        }
    }

    /// <summary>
    /// The host's record of who lived through an execution, per player slot: the client that held the slot then and the
    /// time their spare ends. A new holder of the slot inherits nothing. Storage is fixed at construction.
    /// </summary>
    internal sealed class Type05CatchSpares
    {
        private readonly ulong[] _clients;
        private readonly double[] _until;

        public Type05CatchSpares(int slots)
        {
            _clients = new ulong[slots];
            _until = new double[slots];
        }

        public void Spare(int slot, ulong clientId, double until)
        {
            if ((uint)slot < (uint)_until.Length)
            {
                _clients[slot] = clientId;
                _until[slot] = until;
            }
        }

        /// <summary>The slot's spared client is spared strictly before the spare's end.</summary>
        public bool Spared(int slot, ulong clientId, double now) =>
            (uint)slot < (uint)_until.Length && _clients[slot] == clientId && now < _until[slot];

        public void Clear()
        {
            Array.Clear(_until, 0, _until.Length);
            Array.Clear(_clients, 0, _clients.Length);
        }
    }

    /// <summary>The catch's rules: which attack, whether a catch starts, the thrown record, the victim's release and slow and the protocol checks; no clock, no Unity.</summary>
    internal static class Type05CatchRules
    {
        /// <summary>The absolute difference of two yaws in degrees, wrapped into [0, 180].</summary>
        public static float YawDifference(float yawA, float yawB)
        {
            float difference = Math.Abs((yawA - yawB) % 360f);
            return difference > 180f ? 360f - difference : difference;
        }

        /// <summary>The Unity yaw in degrees, in [0, 360), of a flat direction: 0 is +Z, turning clockwise seen from above toward +X.</summary>
        public static float DirectionYaw(float dx, float dz)
        {
            float yaw = (float)(Math.Atan2(dx, dz) * (180.0 / Math.PI));
            if (yaw < 0f)
            {
                yaw += 360f;
            }

            return yaw >= 360f ? 0f : yaw;
        }

        /// <summary>
        /// A victim whose eyes' yaw differs from the yaw of the direction toward the robot by more than 90 degrees looks
        /// away from it: the robot stands outside the victim's forward half-plane.
        /// </summary>
        public static bool Behind(float yawDifference) => yawDifference > Type05CatchTuning.BehindDegrees;

        /// <summary>
        /// The attack on a victim. An execution candidate not under cover is executed, with no draw. Otherwise, behind the
        /// victim, half the time (one draw, only when behind) a slap with a side picked by a second draw; otherwise a throw,
        /// low when low (the victim crouches or stands under cover). With contextual on, a standing throw whose space is
        /// blocked becomes the low throw. A slap never changes, and neither does an execution.
        /// </summary>
        public static Type05CatchAction Select(float yawDifference, bool low, bool underCover, bool execute, bool contextual, bool standingBlocked,
            Random random)
        {
            if (execute && !underCover)
            {
                return Type05CatchAction.Execute;
            }

            if (Behind(yawDifference) && random.Next(2) == 0)
            {
                return random.Next(2) == 0 ? Type05CatchAction.SlapLeft : Type05CatchAction.SlapRight;
            }

            Type05CatchAction action = low ? Type05CatchAction.LowThrow : Type05CatchAction.Throw;
            return contextual && action == Type05CatchAction.Throw && standingBlocked ? Type05CatchAction.LowThrow : action;
        }

        /// <summary>
        /// A fatal catch executes a victim when every catch kills, after they survived a throw or a slap (with afterThrow),
        /// or at or under healthPercent health, of vanilla's 100.
        /// </summary>
        public static bool ExecutionCandidate(bool fatal, bool killOnFirstGrab, bool afterThrow, bool survived, int health, int healthPercent) =>
            fatal && (killOnFirstGrab || (afterThrow && survived) || health <= healthPercent);

        /// <summary>The clip an action plays.</summary>
        public static Type05Clip Clip(Type05CatchAction action)
        {
            switch (action)
            {
                case Type05CatchAction.Throw:
                    return Type05Clip.GrabThrow;
                case Type05CatchAction.LowThrow:
                    return Type05Clip.GrabLow;
                case Type05CatchAction.SlapLeft:
                    return Type05Clip.SlapLeft;
                case Type05CatchAction.SlapRight:
                    return Type05Clip.SlapRight;
                case Type05CatchAction.Execute:
                    return Type05Clip.KillGrab;
                default:
                    throw new ArgumentOutOfRangeException(nameof(action), action, "The action has no clip.");
            }
        }

        /// <summary>A throw and an execution hold their victim in the hand; a slap does not.</summary>
        public static bool Holds(Type05CatchAction action) =>
            action == Type05CatchAction.Throw || action == Type05CatchAction.LowThrow || action == Type05CatchAction.Execute;

        /// <summary>A throw flies its victim: the held turn, the throw plan, its lanes and the launch are a throw's alone.</summary>
        public static bool Throws(Type05CatchAction action) => action == Type05CatchAction.Throw || action == Type05CatchAction.LowThrow;

        /// <summary>
        /// A hold clip's sounds wait while its catch has not picked the victim up: those before the pickup play from it,
        /// at their own times, and an aborted pickup plays none.
        /// </summary>
        public static bool SoundsWait(Type05CatchStage stage, Type05CatchAction action) => stage == Type05CatchStage.Reserved && Holds(action);

        /// <summary>
        /// Why a catch does not start, or null when it does: "busy" (the robot is not free), "events" (the timelines are
        /// not compiled), "identity" (the target is not a known player), "dead", "uncontrolled" (the player is not in
        /// control of a body), "claimed" (another catch holds the player), "spared" (the player lived through an
        /// execution moments ago), "unseen" (not sensed: seen, or for a low grab behind its clear low reach line) or
        /// "reach" (out of the catch's reach: strictly under the hunt's ready reach, or a low grab's LowReach). The first
        /// that applies, in that order.
        /// </summary>
        public static string AdmitRefusal(bool busy, bool eventsLoaded, bool identity, bool dead, bool controlled, bool claimed, bool spared,
            bool sensed, bool inReach)
        {
            if (busy)
                return "busy";
            if (!eventsLoaded)
                return "events";
            if (!identity)
                return "identity";
            if (dead)
                return "dead";
            if (!controlled)
                return "uncontrolled";
            if (claimed)
                return "claimed";
            if (spared)
                return "spared";
            if (!sensed)
                return "unseen";
            return inReach ? null : "reach";
        }

        /// <summary>
        /// Why the pickup does not take the player, or null when it does: "identity", "dead", "uncontrolled", "claimed",
        /// "reach" (the player's feet are not within admission's reach of the robot's root where the catch was admitted,
        /// the low reach for a low grab's catch) or "space" (a standing throw lost the room admission measured).
        /// </summary>
        public static string PickupRefusal(bool identity, bool dead, bool controlled, bool claimed, Type05Point admittedRoot, Type05Point feet,
            bool lowGrab, bool spaceClear)
        {
            if (!identity)
                return "identity";
            if (dead)
                return "dead";
            if (!controlled)
                return "uncontrolled";
            if (claimed)
                return "claimed";
            if (!(lowGrab ? Type05LowGrabRules.LowReach(admittedRoot, feet) : Type05HuntMind.InReach(true, Type05Point.Distance(admittedRoot, feet))))
                return "reach";
            return spaceClear ? null : "space";
        }

        /// <summary>
        /// A failed pickup still refuses its victim while neither their feet nor the robot's root moved more than
        /// PickupRetryMoveMetres from where it failed; no time ends it.
        /// </summary>
        public static bool PickupRetryHeld(float victimMoved, float robotMoved) =>
            victimMoved <= Type05CatchTuning.PickupRetryMoveMetres && robotMoved <= Type05CatchTuning.PickupRetryMoveMetres;

        /// <summary>A thrown player may land strictly more than MayLandAfterSeconds after the launch.</summary>
        public static bool MayLand(double now, double launch) => now > launch + Type05CatchTuning.MayLandAfterSeconds;

        /// <summary>
        /// A released player the controller never moved clear goes back to where they stood if they are inside the level:
        /// one never launched (placed by the hand), or launched from a start that already overlapped the level. A release
        /// by a teleport never does: the teleport places the player.
        /// </summary>
        public static bool ReturnsFromGeometry(bool launched, bool launchBlocked, bool teleported) =>
            !teleported && (!launched || launchBlocked);

        /// <summary>
        /// The host's thrown record ends strictly after LandedRecordSeconds from the landing report, or after LaunchCapSeconds
        /// from the launch, whichever comes first; until then the robot keeps its thrown victim and catches no one. The clip's
        /// release event never ends it.
        /// </summary>
        public static bool RecoveryOver(double now, double launch, bool landed, double landedAt) =>
            (landed && now > landedAt + Type05CatchTuning.LandedRecordSeconds) || now > launch + Type05CatchTuning.LaunchCapSeconds;

        /// <summary>
        /// The victim's machine lets a thrown victim go at their own landing, which comes only after MayLand, or strictly after
        /// LaunchCapSeconds from the launch without one.
        /// </summary>
        public static Type05ThrowRelease ThrowRelease(double now, double launch, bool landed, double landedAt) =>
            landed && MayLand(landedAt, launch) ? Type05ThrowRelease.Landed
            : now > launch + Type05CatchTuning.LaunchCapSeconds ? Type05ThrowRelease.Cap
            : Type05ThrowRelease.None;

        /// <summary>Only a release at the landing slows the victim.</summary>
        public static bool Slows(Type05ThrowRelease release) => release == Type05ThrowRelease.Landed;

        /// <summary>The landing slow begun at start is over strictly after LandedSlowSeconds.</summary>
        public static bool SlowOver(double now, double start) => SlowOver(now, start, Type05CatchTuning.LandedSlowSeconds);

        /// <summary>A movement slow begun at start is over strictly after duration seconds.</summary>
        public static bool SlowOver(double now, double start, double duration) => now > start + duration;

        /// <summary>A snapshot of a later catch, or of the same catch already ended, makes a message of serial stale.</summary>
        public static bool Stale(int serial, int snapshotSerial, Type05CatchStage snapshotStage) =>
            snapshotSerial > serial || (snapshotSerial == serial && snapshotStage == Type05CatchStage.None);

        /// <summary>
        /// The player a search after a catch scores hiding kinds for: the client the catch recorded while it still held a
        /// victim slot, as a hunt's end passes the hunted client; no victim slot, Type05SearchInput.NoClient.
        /// </summary>
        public static ulong SearchClient(int slot, ulong recordedClientId) =>
            slot != Type05State.NoTarget ? recordedClientId : Type05SearchInput.NoClient;

        /// <summary>
        /// Whether the host takes a victim's status: Refused and Cancelled while Held or Thrown; Landed only while Thrown,
        /// not yet landed and past MayLand; KillRefused only while Held and after the kill was sent; None never.
        /// </summary>
        public static bool StatusAccepted(Type05CatchStage stage, Type05CatchStatus status, bool landed, double now, double launch, bool killSent)
        {
            switch (status)
            {
                case Type05CatchStatus.Refused:
                case Type05CatchStatus.Cancelled:
                    return stage == Type05CatchStage.Held || stage == Type05CatchStage.Thrown;
                case Type05CatchStatus.Landed:
                    return stage == Type05CatchStage.Thrown && !landed && MayLand(now, launch);
                case Type05CatchStatus.KillRefused:
                    return stage == Type05CatchStage.Held && killSent;
                default:
                    return false;
            }
        }

        /// <summary>
        /// The execution's head crush request through BloodFX's two calls: the authorized fixed limb mask of HeadCrushKey,
        /// then the request of HeadCrushKind for victim, whose answer alone decides. Either call missing: nothing is called,
        /// mask -1, false. A call that throws: false with the mask as far as it is known (-1 when the query threw, and the
        /// request is then never made). Never retried.
        /// </summary>
        public static bool TryHeadCrush<T>(Func<string, int> query, Func<T, string, int, bool> request, T victim, out int mask)
        {
            mask = -1;
            if (query == null || request == null)
                return false;

            try
            {
                mask = query(Type05CatchTuning.HeadCrushKey);
                return request(victim, Type05CatchTuning.HeadCrushKey, Type05CatchTuning.HeadCrushKind);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// The punch's world velocity: KillPunchDirection turned by the robot root's rotation (qx, qy, qz, qw), as Unity's
        /// Quaternion * Vector3 turns it, times KillPunchSpeed.
        /// </summary>
        public static (float X, float Y, float Z) KillPunchVelocity(float qx, float qy, float qz, float qw)
        {
            (float x, float y, float z) = Type05CatchTuning.KillPunchDirection;
            // v + w t + q x t, with t = 2 (q x v).
            float tx = 2f * (qy * z - qz * y);
            float ty = 2f * (qz * x - qx * z);
            float tz = 2f * (qx * y - qy * x);
            const float speed = Type05CatchTuning.KillPunchSpeed;
            return ((x + qw * tx + qy * tz - qz * ty) * speed,
                (y + qw * ty + qz * tx - qx * tz) * speed,
                (z + qw * tz + qx * ty - qy * tx) * speed);
        }

        /// <summary>
        /// The execution's death from what the BloodFX bridge reported: true (Crushing) only when BloodFX took the head crush,
        /// else false (Unknown). velocity is the punch for the robot root's rotation (qx, qy, qz, qw) when BloodFX took it or
        /// is not installed, and exactly zero when BloodFX is installed and did not take it, as BloodFX's caller contract
        /// asks: its velocity rule gibs an untagged death faster than its threshold, which the punch passes.
        /// </summary>
        public static bool ExecutionKill(bool bloodFxInstalled, bool crushRequested, float qx, float qy, float qz, float qw,
            out (float X, float Y, float Z) velocity)
        {
            velocity = crushRequested || !bloodFxInstalled ? KillPunchVelocity(qx, qy, qz, qw) : (0f, 0f, 0f);
            return crushRequested;
        }

        /// <summary>A player the senses may target: one vanilla calls targetable who is not spared.</summary>
        public static bool Targetable(bool targetable, bool spared) => targetable && !spared;

        /// <summary>
        /// Why a held victim is lost, or null while the catch goes on: their slot must still hold their client,
        /// connected, alive and controlled, and not a host dummy. Nothing else is asked. A catch is touch, so a victim
        /// who turns hidden from sight or untargetable while held stays caught, and vanilla's targetable rule, which
        /// refuses every held player, has no say.
        /// </summary>
        public static string VictimLost(bool present, bool connected, bool sameClient, bool hostDummy, bool dead, bool controlled)
        {
            if (!present || !connected)
                return "victim-left";
            if (!sameClient || hostDummy)
                return "victim-changed";
            if (dead)
                return "victim-dead";
            return controlled ? null : "victim-left";
        }
    }

    /// <summary>Where a low grab goes: no goal, an approach point within its low reach of the player, or a post to watch them from.</summary>
    internal enum Type05LowMode : byte
    {
        None,
        Approach,
        Post,
    }

    /// <summary>How a low grab senses its player at a tick: not at all, seen, seen moments ago, near behind its clear low reach line, or only still committed.</summary>
    internal enum Type05LowSense : byte
    {
        None,
        Visible,
        Recent,
        Reach,
        Committed,
    }

    /// <summary>A low grab's step at a tick: walk to its goal, wait there, fail its approach point, or give up its watch from a post.</summary>
    internal enum Type05LowStep : byte
    {
        Walk,
        Wait,
        Failed,
        GaveUp,
    }

    /// <summary>
    /// The player's feet and cover a low grab's tick may use: none (the low grab stops), the live ones (a sensed tick), or
    /// the remembered ones of the last sensed tick (an unsensed tick still committed to the player).
    /// </summary>
    internal enum Type05LowBasis : byte
    {
        None,
        Live,
        Remembered,
    }

    /// <summary>
    /// The low grab's watch over its goal: the goal and its mode, the watch (the wait at the goal) and the approach's walk
    /// timer, on the rule clock. The default holds no goal and runs neither.
    /// </summary>
    internal struct Type05LowGrabWatch
    {
        public Type05LowMode Mode;
        public bool HasGoal;
        public Type05Point Goal;
        public bool Watching;
        public double WatchSince;
        public bool Walking;
        public double WalkSince;

        /// <summary>The watch stops; the walk timer, the goal and its mode stay.</summary>
        public void StopWatch() => Watching = false;

        /// <summary>A grab: the watch and the walk timer stop.</summary>
        public void Grabbed()
        {
            Watching = false;
            Walking = false;
        }

        /// <summary>
        /// The tick's goal and mode: another mode, no goal before, or a goal more than LowGoalShiftMetres from the last stops
        /// the watch and the walk timer. True when they stopped.
        /// </summary>
        public bool Aim(Type05LowMode mode, Type05Point goal)
        {
            bool reset = mode != Mode || !HasGoal || Type05Point.Distance(goal, Goal) > Type05CatchTuning.LowGoalShiftMetres;
            if (reset)
            {
                Watching = false;
                Walking = false;
            }

            Mode = mode;
            Goal = goal;
            HasGoal = true;
            return reset;
        }

        /// <summary>
        /// The step with the robot distance metres from the goal at now. Farther than LowArriveMetres it walks: an approach
        /// stops the watch and times the walk from its first such tick, failing strictly past LowApproachWalkSeconds (the
        /// timer stops), while a post's watch runs on. Within it waits, the watch starting at its first such tick: an
        /// approach fails strictly past LowApproachWaitSeconds (the watch stops), a post gives up strictly past
        /// watchSeconds (the watch and the mode stop).
        /// </summary>
        public Type05LowStep Step(float distance, double now, float watchSeconds)
        {
            if (distance > Type05CatchTuning.LowArriveMetres)
            {
                if (Mode == Type05LowMode.Approach)
                {
                    Watching = false;
                    if (!Walking)
                    {
                        Walking = true;
                        WalkSince = now;
                    }

                    if (now - WalkSince > Type05CatchTuning.LowApproachWalkSeconds)
                    {
                        Walking = false;
                        return Type05LowStep.Failed;
                    }
                }

                return Type05LowStep.Walk;
            }

            if (!Watching)
            {
                Watching = true;
                WatchSince = now;
            }

            if (Mode == Type05LowMode.Approach && now - WatchSince > Type05CatchTuning.LowApproachWaitSeconds)
            {
                Watching = false;
                return Type05LowStep.Failed;
            }

            if (Mode == Type05LowMode.Post && now - WatchSince > watchSeconds)
            {
                Watching = false;
                Mode = Type05LowMode.None;
                return Type05LowStep.GaveUp;
            }

            return Type05LowStep.Wait;
        }
    }

    /// <summary>
    /// The low grab's goal for one robot: the last one found, for which player (slot and client) and round which feet,
    /// how long it holds, and the approach point that failed for that player, remembered until FailedUntil. The default
    /// holds nothing.
    /// </summary>
    internal struct Type05LowGrabGoals
    {
        public bool Has;
        public int Slot;
        public ulong ClientId;
        public Type05Point From;
        public double Until;
        public double Next;
        public Type05LowMode Mode;
        public Type05Point Goal;
        public bool HasFailed;
        public Type05Point FailedPoint;
        public double FailedUntil;

        /// <summary>The failed approach point is remembered at now.</summary>
        public bool Remembers(double now) => HasFailed && now < FailedUntil;

        /// <summary>
        /// The goal round feet for the player in slot (clientId), the robot at robot: the last one for that player while
        /// GoalReused holds, else a new search (FindGoal) avoiding that player's remembered failed point; another player's
        /// failed point is forgotten. None: no goal.
        /// </summary>
        public Type05LowMode Find(IType05SearchWorld world, int slot, ulong clientId, Type05Point robot, Type05Point feet, double now)
        {
            bool same = Has && Slot == slot && ClientId == clientId;
            if (same && Type05LowGrabRules.GoalReused(Mode, now, Until, Next, Type05Point.Distance(From, feet)))
                return Mode;

            HasFailed = same && Remembers(now);
            Mode = Type05LowGrabRules.FindGoal(world, robot, feet, HasFailed, FailedPoint, out Goal);
            Has = true;
            Slot = slot;
            ClientId = clientId;
            From = feet;
            Until = now + Type05CatchTuning.LowGoalHoldSeconds;
            Next = now + Type05CatchTuning.LowGoalRecomputeSeconds;
            return Mode;
        }

        /// <summary>
        /// The approach point failed at now: it is remembered for LowFailedSeconds, and the next Find searches again. A post
        /// or no goal does not fail.
        /// </summary>
        public void Fail(double now)
        {
            if (!Has || Mode != Type05LowMode.Approach)
                return;

            HasFailed = true;
            FailedPoint = Goal;
            FailedUntil = now + Type05CatchTuning.LowFailedSeconds;
            Until = double.NegativeInfinity;
            Next = double.NegativeInfinity;
        }
    }

    /// <summary>
    /// The low grab's rules (the addon's LowGrabStep and LowGrabPoint), Unity-free: a hunted player under cover is pulled
    /// out low once the robot reaches them; until then the robot walks to an approach point within its low reach, or
    /// watches from a post when it finds none. Points are metres, times rule-clock seconds.
    /// </summary>
    internal static class Type05LowGrabRules
    {
        /// <summary>The low grab may run for its target: LowGrab on, a search world, and the target not excluded since a give-up.</summary>
        public static bool Allowed(bool enabled, bool hasWorld, bool excluded) => enabled && hasWorld && !excluded;

        /// <summary>The low grab holds its target: under cover, at most LowGrabRangeMetres away.</summary>
        public static bool Holds(bool underCover, float distance) => underCover && distance <= Type05CatchTuning.LowGrabRangeMetres;

        /// <summary>The player in slot (clientId) is excluded at now by a give-up on the player in gaveUpSlot (gaveUpClientId) lasting until until.</summary>
        public static bool Excluded(int slot, ulong clientId, double now, int gaveUpSlot, ulong gaveUpClientId, double until) =>
            slot == gaveUpSlot && clientId == gaveUpClientId && now < until;

        /// <summary>
        /// How the low grab senses its target: seen; else seen at most the chase momentum plus LowGrabRecentSeconds ago
        /// (sinceSeen); else strictly nearer than LowGrabSenseMetres with the low reach line clear; else not.
        /// </summary>
        public static Type05LowSense Sense(bool visible, double sinceSeen, float momentum, float distance, bool lineClear)
        {
            if (visible)
                return Type05LowSense.Visible;
            if (sinceSeen <= momentum + Type05CatchTuning.LowGrabRecentSeconds)
                return Type05LowSense.Recent;
            return distance < Type05CatchTuning.LowGrabSenseMetres && lineClear ? Type05LowSense.Reach : Type05LowSense.None;
        }

        /// <summary>An unsensed target stays committed while it is the target last sensed, at most LowGrabCommitSeconds ago.</summary>
        public static bool Committed(bool sameTarget, double now, double committedAt) =>
            sameTarget && now - committedAt <= Type05CatchTuning.LowGrabCommitSeconds;

        /// <summary>
        /// The tick's feet and cover, decided by the sense alone: a sensed tick uses the live ones; an unsensed tick still
        /// Committed to its target uses those its last sensed tick found; else none, and the low grab stops.
        /// </summary>
        public static Type05LowBasis Basis(Type05LowSense sense, bool sameTarget, double now, double committedAt) =>
            sense != Type05LowSense.None ? Type05LowBasis.Live
            : Committed(sameTarget, now, committedAt) ? Type05LowBasis.Remembered
            : Type05LowBasis.None;

        /// <summary>Feet within LowReachMetres of the robot's root seen from above and within LowReachRiseMetres of its height.</summary>
        public static bool LowReach(Type05Point root, Type05Point feet) =>
            Type05Point.PlanarDistance(root, feet) <= Type05CatchTuning.LowReachMetres
            && Math.Abs(feet.Y - root.Y) <= Type05CatchTuning.LowReachRiseMetres;

        /// <summary>The final grab: the target in the low reach with the low reach line clear.</summary>
        public static bool Reaches(Type05Point root, Type05Point feet, bool lineClear) => lineClear && LowReach(root, feet);

        /// <summary>The low reach line from root raised LowLineFromMetres to feet raised LowLineToMetres meets nothing solid.</summary>
        public static bool LineClear(IType05SearchWorld world, Type05Point root, Type05Point feet) =>
            world.Clear(new Type05Point(root.X, root.Y + Type05CatchTuning.LowLineFromMetres, root.Z),
                new Type05Point(feet.X, feet.Y + Type05CatchTuning.LowLineToMetres, feet.Z));

        /// <summary>A snapped candidate may be a post: within LowReachRiseMetres of the feet's height and LowGoalMinMetres or farther from them seen from above.</summary>
        public static bool PostFits(Type05Point candidate, Type05Point feet) =>
            Math.Abs(candidate.Y - feet.Y) <= Type05CatchTuning.LowReachRiseMetres
            && Type05Point.PlanarDistance(candidate, feet) >= Type05CatchTuning.LowGoalMinMetres;

        /// <summary>A snapped candidate may be an approach point: it fits as a post, within LowApproachMaxMetres of the feet seen from above.</summary>
        public static bool ApproachFits(Type05Point candidate, Type05Point feet) =>
            PostFits(candidate, feet) && Type05Point.PlanarDistance(candidate, feet) <= Type05CatchTuning.LowApproachMaxMetres;

        /// <summary>A candidate strictly nearer than LowFailedNearMetres to the remembered failed point (failed).</summary>
        public static bool NearFailed(Type05Point candidate, bool failed, Type05Point failedPoint) =>
            failed && Type05Point.Distance(candidate, failedPoint) < Type05CatchTuning.LowFailedNearMetres;

        /// <summary>A post's score, lower is better: its distance to the feet plus LowPostRobotShare of its distance to the robot.</summary>
        public static float PostScore(Type05Point candidate, Type05Point feet, Type05Point robot) =>
            Type05Point.Distance(candidate, feet) + Type05CatchTuning.LowPostRobotShare * Type05Point.Distance(candidate, robot);

        /// <summary>
        /// The last goal holds at now: strictly before next, or strictly before until with the feet moved strictly less than
        /// LowApproachMovedMetres (LowPostMovedMetres for a post) since it was searched.
        /// </summary>
        public static bool GoalReused(Type05LowMode mode, double now, double until, double next, float moved) =>
            now < next
            || (now < until && moved < (mode == Type05LowMode.Post ? Type05CatchTuning.LowPostMovedMetres : Type05CatchTuning.LowApproachMovedMetres));

        /// <summary>
        /// The goal round feet: an approach point, else a post. Candidates lie LowGrabDirections ways round the feet at each
        /// radius, admitted by the world (snapped within LowSnapMetres where the robot's hull fits). An approach point fits
        /// ApproachFits, is not NearFailed and has its low reach line clear, scored by its distance to the robot; a post fits
        /// PostFits, scored by PostScore. Of the best two by score the first with a complete route from the robot wins.
        /// None when neither ring set gives one.
        /// </summary>
        public static Type05LowMode FindGoal(IType05SearchWorld world, Type05Point robot, Type05Point feet, bool failed, Type05Point failedPoint,
            out Type05Point goal)
        {
            if (Pick(world, robot, feet, false, failed, failedPoint, out goal))
                return Type05LowMode.Approach;
            return Pick(world, robot, feet, true, false, default, out goal) ? Type05LowMode.Post : Type05LowMode.None;
        }

        // One ring set's candidates in one pass, keeping the best two by score; then the first of them with a route.
        private static bool Pick(IType05SearchWorld world, Type05Point robot, Type05Point feet, bool post, bool failed, Type05Point failedPoint,
            out Type05Point goal)
        {
            float[] radii = post ? Type05CatchTuning.LowPostRadii : Type05CatchTuning.LowApproachRadii;
            int count = 0;
            Type05Point first = default;
            Type05Point second = default;
            float firstScore = 0f;
            float secondScore = 0f;
            for (int direction = 0; direction < Type05CatchTuning.LowGrabDirections; direction++)
            {
                float angle = direction * (2f * MathF.PI / Type05CatchTuning.LowGrabDirections);
                float x = MathF.Cos(angle);
                float z = MathF.Sin(angle);
                for (int ring = 0; ring < radii.Length; ring++)
                {
                    var wanted = new Type05Point(feet.X + x * radii[ring], feet.Y, feet.Z + z * radii[ring]);
                    if (world.Admit(wanted, Type05CatchTuning.LowSnapMetres, Type05CatchTuning.LowSnapMetres, Type05CatchTuning.LowReachRiseMetres,
                            out Type05Point snapped) != Type05LeadReject.None)
                        continue;

                    bool fits = post
                        ? PostFits(snapped, feet)
                        : ApproachFits(snapped, feet) && !NearFailed(snapped, failed, failedPoint) && LineClear(world, snapped, feet);
                    if (!fits)
                        continue;

                    float score = post ? PostScore(snapped, feet, robot) : Type05Point.Distance(snapped, robot);
                    if (count == 0 || score < firstScore)
                    {
                        second = first;
                        secondScore = firstScore;
                        first = snapped;
                        firstScore = score;
                    }
                    else if (count == 1 || score < secondScore)
                    {
                        second = snapped;
                        secondScore = score;
                    }

                    count++;
                }
            }

            goal = default;
            if (count > 0 && world.PathLength(robot, first, out _))
                goal = first;
            else if (count > 1 && world.PathLength(robot, second, out _))
                goal = second;
            else
                return false;
            return true;
        }
    }
}
