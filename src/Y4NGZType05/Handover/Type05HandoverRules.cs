using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>Why a handover is asked for.</summary>
    internal enum Type05HandoverKind : byte
    {
        Chase,
        SearchIntercept,
        Work,
        Proximity,
        Sound,
        HuntedSound,
        Ambush,
        Depleted,
        Destroyed,
    }

    /// <summary>What stops a handover, in the order the rules test it; None lets it through.</summary>
    internal enum Type05HandoverVeto : byte
    {
        None,
        FirstWake,
        RoundClosed,
        Dead,
        Stunned,
        Catch,
        Door,
        Scan,
        Phase,
        Sense,
        Settling,
        RetireSpot,
        CurrentGone,
    }

    /// <summary>What the robot does when a body wakes after a handover.</summary>
    internal enum Type05WakeNext : byte
    {
        Hunt,
        Investigate,
        Search,
        Ambush,
        Work,
    }

    /// <summary>
    /// The host's verdict on a melee hit a machine reports on a dormant body. Ok sparks on every machine and the awake
    /// robot hears it; BeforeFirstWake, Hidden and Destroyed only spark; Sender, Point, Distance and Rate do neither.
    /// </summary>
    internal enum Type05BodyImpact : byte
    {
        Ok,
        BeforeFirstWake,
        Sender,
        Point,
        Distance,
        Hidden,
        Destroyed,
        Rate,
    }

    /// <summary>The plain values a handover's veto reads.</summary>
    internal readonly struct Type05HandoverInputs
    {
        public readonly Type05HandoverKind Kind;

        /// <summary>The first wake is done.</summary>
        public readonly bool Awake;

        public readonly bool RoundOpen;
        public readonly bool Dead;
        public readonly bool Stunned;
        public readonly bool CatchBusy;
        public readonly bool DoorBusy;
        public readonly bool ScanActive;

        /// <summary>The current body's prop is present.</summary>
        public readonly bool PropPresent;

        public readonly Type05Phase Phase;
        public readonly Type05SensePhase Sense;
        public readonly double Now;

        /// <summary>When the reactor ran out or the fall began; read by the depletion kinds only.</summary>
        public readonly double DepletedAt;

        /// <summary>The spot the current body would retire at is clear of doorways and other bodies.</summary>
        public readonly bool RetireSpotOk;

        public Type05HandoverInputs(Type05HandoverKind kind, bool awake, bool roundOpen, bool dead, bool stunned, bool catchBusy,
            bool doorBusy, bool scanActive, bool propPresent, Type05Phase phase, Type05SensePhase sense, double now, double depletedAt,
            bool retireSpotOk)
        {
            Kind = kind;
            Awake = awake;
            RoundOpen = roundOpen;
            Dead = dead;
            Stunned = stunned;
            CatchBusy = catchBusy;
            DoorBusy = doorBusy;
            ScanActive = scanActive;
            PropPresent = propPresent;
            Phase = phase;
            Sense = sense;
            Now = now;
            DepletedAt = depletedAt;
            RetireSpotOk = retireSpotOk;
        }
    }

    /// <summary>The clip and time a retired body's prop shows, and whether the clip is still playing.</summary>
    internal readonly struct Type05BodyPose
    {
        public readonly Type05Clip Clip;
        public readonly float Time;
        public readonly bool Running;

        public Type05BodyPose(Type05Clip clip, float time, bool running)
        {
            Clip = clip;
            Time = time;
            Running = running;
        }
    }

    /// <summary>The dwell of the dormant proximity check: one body and player pair that must hold for Dwell seconds.</summary>
    internal struct Type05Dwell
    {
        private bool _held;
        private int _body;
        private int _slot;
        private ulong _client;
        private double _since;

        /// <summary>When the held pair started, on the clock Update was given.</summary>
        public readonly double Since => _since;

        /// <summary>
        /// Offers the pair the check qualified this tick. A different pair, or the first, starts the clock; true once the
        /// same pair has held at least Dwell (inclusive).
        /// </summary>
        public bool Update(int body, int slot, ulong client, double now)
        {
            if (!_held || _body != body || _slot != slot || _client != client)
            {
                _held = true;
                _body = body;
                _slot = slot;
                _client = client;
                _since = now;
            }

            return now - _since >= Type05HandoverTuning.Dwell;
        }

        /// <summary>Forgets the pair: no body qualified this tick, or the body took over.</summary>
        public void Clear()
        {
            _held = false;
            _body = 0;
            _slot = 0;
            _client = 0;
            _since = 0;
        }
    }

    /// <summary>
    /// The rules that decide when and to which body the mind moves: the takeover radii, the pursuit and window clocks,
    /// the pick among the bodies, the proximity, hearing and ambush tests, the veto, what follows the wake and what a
    /// retired body's prop shows. Metres and seconds; every comparison is as strict as the tuning names it. Rules that
    /// scan the ledger fill the caller's arrays, so none allocates.
    /// </summary>
    internal static class Type05HandoverRules
    {
        /// <summary>
        /// The takeover radius for a hunted player (or a search point) at distance: minRadius at 0 growing to
        /// maxRadius at 2 * maxRadius and beyond. A chase passes (takeover / 4, takeover), an early search
        /// (takeover, 2 * takeover). Written so the ends are exactly minRadius and maxRadius.
        /// </summary>
        public static float TransferRadius(float distance, float minRadius, float maxRadius)
        {
            float share = Math.Clamp(distance / (2f * maxRadius), 0f, 1f);
            return minRadius * (1f - share) + maxRadius * share;
        }

        /// <summary>A chase or search that began at since is older than both MinPursuit and the delay, strictly.</summary>
        public static bool PursuitLongEnough(double since, double now, float delay) =>
            now - since > Math.Max(Type05HandoverTuning.MinPursuit, delay);

        /// <summary>
        /// A search starting at now opens an early-search window when it follows a chase that was long enough; until is
        /// the window's end, or NegativeInfinity when there is none.
        /// </summary>
        public static bool EarlySearchUntil(double chaseSince, bool hadChase, double now, float delay, out double until)
        {
            bool qualifies = hadChase && PursuitLongEnough(chaseSince, now, delay);
            until = qualifies ? now + Type05HandoverTuning.EarlySearchWindow : double.NegativeInfinity;
            return qualifies;
        }

        /// <summary>The window is open at now; its end is inclusive.</summary>
        public static bool InWindow(double now, double until) => now <= until;

        /// <summary>
        /// Fills indices with the bodies the mind may take that stand within radius of the point (inclusive) and squared
        /// with their squared distances, nearest first, equal distances in index order; returns how many.
        /// </summary>
        public static int Gather(Type05BodyLedger ledger, Type05Point point, float radius, double now, int[] indices, float[] squared)
        {
            float limit = radius * radius;
            int capacity = Math.Min(indices.Length, squared.Length);
            int count = 0;
            for (int i = 0; i < ledger.Count && count < capacity; i++)
            {
                if (!ledger.Eligible(i, now))
                    continue;

                float distance = SquaredDistance(point, ledger.Record(i).Shown);
                if (distance > limit)
                    continue;

                count = Insert(indices, squared, count, i, distance);
            }

            return count;
        }

        /// <summary>The candidate's path is complete and the current body's is not, or the candidate's is strictly shorter.</summary>
        public static bool CloserPath(bool currentComplete, float currentLength, bool candidateComplete, float candidateLength) =>
            candidateComplete && (!currentComplete || candidateLength < currentLength);

        /// <summary>
        /// The body a finished work stint hands over to, chosen among the bodies the mind may take by the caller's
        /// roll (any integer, from its Random); -1 when there is none. scratch holds at least the ledger's capacity.
        /// </summary>
        public static int PickWork(Type05BodyLedger ledger, double now, int roll, int[] scratch)
        {
            int count = 0;
            for (int i = 0; i < ledger.Count && count < scratch.Length; i++)
            {
                if (ledger.Eligible(i, now))
                    scratch[count++] = i;
            }

            if (count == 0)
                return -1;

            int pick = roll % count;
            return scratch[pick < 0 ? pick + count : pick];
        }

        /// <summary>A player is noticed when close, when standing and moving fast on the flat or when seen.</summary>
        public static bool Notices(float distance, bool crouching, float planarSpeed, bool inSight) =>
            distance < Type05HandoverTuning.NoticeClose
            || (!crouching && planarSpeed > Type05HandoverTuning.NoticeSpeed)
            || inSight;

        /// <summary>
        /// The geometry of one body and player pair for the dormant proximity check: strictly inside the radius,
        /// strictly closer than the best pair so far (start it at PositiveInfinity) and strictly under the advantage
        /// share of the leader's squared distance (pass PositiveInfinity with no leader). The caller asks line of sight
        /// and Notices only of a pair that passes.
        /// </summary>
        public static bool ProximityCandidate(float squared, float leaderSquared, float radius, float bestSquared) =>
            squared < radius * radius && squared < bestSquared && squared < Type05HandoverTuning.Advantage * leaderSquared;

        /// <summary>A pair that passes ProximityCandidate and is in line of sight and noticed is the new best pair.</summary>
        public static bool ProximityPair(float squared, float leaderSquared, float radius, float bestSquared, bool lineOfSight, bool notices) =>
            ProximityCandidate(squared, leaderSquared, radius, bestSquared) && lineOfSight && notices;

        /// <summary>A body wakes this long after the last transfer at the earliest (inclusive).</summary>
        public static bool GapOver(double lastTransfer, double now) => now - lastTransfer >= Type05HandoverTuning.TransferGap;

        /// <summary>
        /// The body that hears a noise: the current body at currentPosition and the bodies the mind may take, those
        /// strictly inside the unattenuated range, nearest first (the current body first among equals); the first the
        /// caller's canHear accepts wins. The result may be the current body, which means no transfer; -1 when none
        /// hears. indices and squared hold at least the ledger's capacity.
        /// </summary>
        public static int PickHearer(Type05BodyLedger ledger, Type05Point noise, Type05Point currentPosition, float range, double now,
            int[] indices, float[] squared, Func<int, bool> canHear)
        {
            float limit = range * range;
            int capacity = Math.Min(indices.Length, squared.Length);
            int count = 0;
            if (ledger.Ready && capacity > 0)
            {
                float distance = SquaredDistance(noise, currentPosition);
                if (distance < limit)
                    count = Insert(indices, squared, count, ledger.Current, distance);
            }

            for (int i = 0; i < ledger.Count && count < capacity; i++)
            {
                if (!ledger.Eligible(i, now))
                    continue;

                float distance = SquaredDistance(noise, ledger.Record(i).Shown);
                if (distance < limit)
                    count = Insert(indices, squared, count, i, distance);
            }

            for (int k = 0; k < count; k++)
            {
                if (canHear(indices[k]))
                    return indices[k];
            }

            return -1;
        }

        /// <summary>
        /// The body a hunted player's noise wakes: the nearest body the mind may take that is strictly inside
        /// HuntedNoiseScale times the proximity radius, strictly under the advantage share of the leader's squared
        /// distance and hears it; it wakes only if it also has an approach. -1 when there is none.
        /// </summary>
        public static int HuntedNoiseCandidate(Type05BodyLedger ledger, Type05Point noise, float proximity, float leaderSquared, double now,
            Func<int, bool> canHear, Func<int, bool> approach)
        {
            float reach = Type05HandoverTuning.HuntedNoiseScale * proximity;
            float reachSquared = reach * reach;
            float advantage = Type05HandoverTuning.Advantage * leaderSquared;
            int best = -1;
            float bestSquared = float.PositiveInfinity;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (!ledger.Eligible(i, now))
                    continue;

                float distance = SquaredDistance(noise, ledger.Record(i).Shown);
                if (!(distance < reachSquared && distance < advantage && distance < bestSquared) || !canHear(i))
                    continue;

                best = i;
                bestSquared = distance;
            }

            return best >= 0 && approach(best) ? best : -1;
        }

        /// <summary>
        /// The predicted point of a fleeing player: the observation is at most ObservationAge old (inclusive) and
        /// moves at least AmbushMinSpeed (inclusive); the point leads it by AmbushLeadSeconds of its velocity, capped at
        /// AmbushLeadCap on the flat. predicted is the observation point when there is no prediction.
        /// </summary>
        public static bool Prediction(bool hasObservation, Type05Point point, bool hasVelocity, float vx, float vz, double observedAt, double now,
            out Type05Point predicted)
        {
            predicted = point;
            if (!hasObservation || !hasVelocity || now - observedAt > Type05HandoverTuning.AmbushObservationAge)
                return false;

            float speedSquared = vx * vx + vz * vz;
            if (speedSquared < Type05HandoverTuning.AmbushMinSpeed * Type05HandoverTuning.AmbushMinSpeed)
                return false;

            float leadX = vx * Type05HandoverTuning.AmbushLeadSeconds;
            float leadZ = vz * Type05HandoverTuning.AmbushLeadSeconds;
            float lead = MathF.Sqrt(leadX * leadX + leadZ * leadZ);
            if (lead > Type05HandoverTuning.AmbushLeadCap)
            {
                float scale = Type05HandoverTuning.AmbushLeadCap / lead;
                leadX *= scale;
                leadZ *= scale;
            }

            predicted = new Type05Point(point.X + leadX, point.Y, point.Z + leadZ);
            return true;
        }

        /// <summary>
        /// A body can take the ambush: strictly within AmbushRadius of the predicted point, strictly within
        /// AmbushHeight of it and strictly more than AmbushAhead ahead of the observed player along their run (v is
        /// the run's velocity on the flat).
        /// </summary>
        public static bool AmbushFits(Type05Point body, Type05Point predicted, Type05Point observed, float vx, float vz)
        {
            float dx = body.X - predicted.X;
            float dy = body.Y - predicted.Y;
            float dz = body.Z - predicted.Z;
            if (!(dx * dx + dy * dy + dz * dz < Type05HandoverTuning.AmbushRadius * Type05HandoverTuning.AmbushRadius)
                || !(MathF.Abs(dy) < Type05HandoverTuning.AmbushHeight))
            {
                return false;
            }

            float speed = MathF.Sqrt(vx * vx + vz * vz);
            if (!(speed > 0f))
                return false;

            float ahead = ((body.X - observed.X) * vx + (body.Z - observed.Z) * vz) / speed;
            return ahead > Type05HandoverTuning.AmbushAhead;
        }

        /// <summary>An ambush body's path is complete and the current body's is not, or it saves strictly more than AmbushSaving.</summary>
        public static bool AmbushSaves(bool currentComplete, float currentLength, bool candidateComplete, float candidateLength) =>
            candidateComplete && (!currentComplete || candidateLength + Type05HandoverTuning.AmbushSaving < currentLength);

        /// <summary>An ambush may start: the cooldown is over and the last transfer is at least AmbushMinSinceTransfer old (both inclusive).</summary>
        public static bool AmbushDue(double now, double nextAmbush, double lastTransfer) =>
            now >= nextAmbush && now - lastTransfer >= Type05HandoverTuning.AmbushMinSinceTransfer;

        /// <summary>A waiting body turns to the watched point when it is strictly farther than AmbushTurnDistance and strictly off its heading by more than AmbushTurnYaw.</summary>
        public static bool AmbushTurn(float planarToWatch, float yawDifferenceDegrees) =>
            planarToWatch > Type05HandoverTuning.AmbushTurnDistance && MathF.Abs(yawDifferenceDegrees) > Type05HandoverTuning.AmbushTurnYaw;

        /// <summary>The body the mind may take that stands nearest the point, whatever the distance; -1 when there is none.</summary>
        public static int NearestEligible(Type05BodyLedger ledger, Type05Point from, double now)
        {
            int best = -1;
            float bestSquared = float.PositiveInfinity;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (!ledger.Eligible(i, now))
                    continue;

                float distance = SquaredDistance(from, ledger.Record(i).Shown);
                if (best < 0 || distance < bestSquared)
                {
                    best = i;
                    bestSquared = distance;
                }
            }

            return best;
        }

        /// <summary>
        /// The surviving Shutdown body still before its reboot time that reboots first, the nearer to the point among
        /// equal times; -1 when there is none. The current body is not one.
        /// </summary>
        public static int NearestCooling(Type05BodyLedger ledger, Type05Point from, double now)
        {
            int best = -1;
            double bestRecover = double.PositiveInfinity;
            float bestSquared = float.PositiveInfinity;
            for (int i = 0; i < ledger.Count; i++)
            {
                if (i == ledger.Current || !ledger.Survives(i))
                    continue;

                Type05BodyRecord record = ledger.Record(i);
                if (record.Shown.Mode != Type05BodyMode.Shutdown || !(record.RecoverAt > now))
                    continue;

                float distance = SquaredDistance(from, record.Shown);
                if (best < 0 || record.RecoverAt < bestRecover || (record.RecoverAt == bestRecover && distance < bestSquared))
                {
                    best = i;
                    bestRecover = record.RecoverAt;
                    bestSquared = distance;
                }
            }

            return best;
        }

        /// <summary>A retired body parks clear of doorways (not strictly under both door distances) and of other bodies.</summary>
        public static bool RetireSpotOk(float doorPlanar, float doorVertical, bool overlaps) =>
            !(doorPlanar < Type05HandoverTuning.DoorPlanar && doorVertical < Type05HandoverTuning.DoorVertical) && !overlaps;

        /// <summary>A handover that happens by choice, not because the body ran out of power.</summary>
        public static bool IsVoluntary(Type05HandoverKind kind) => kind != Type05HandoverKind.Depleted && kind != Type05HandoverKind.Destroyed;

        /// <summary>
        /// What stops a handover, tested in the enum's order, or None. The first wake, the round, death, a stun, a
        /// catch, a door operation and a scan stop every kind. A voluntary kind also needs the robot
        /// Idle, Walking, Turning or Working in the sense phase its kind belongs to, a clear retire spot and the current
        /// prop present; Depleted needs the Shutdown phase and Destroyed the Dying phase, and each waits
        /// DepletionSettle after DepletedAt (inclusive). Chase needs Hunting, SearchIntercept and Ambush Searching,
        /// Sound and Work no sense, HuntedSound Hunting or Verifying, and Proximity any.
        /// </summary>
        public static Type05HandoverVeto Veto(in Type05HandoverInputs inputs)
        {
            bool voluntary = IsVoluntary(inputs.Kind);
            if (!inputs.Awake)
                return Type05HandoverVeto.FirstWake;
            if (!inputs.RoundOpen)
                return Type05HandoverVeto.RoundClosed;
            if (inputs.Dead)
                return Type05HandoverVeto.Dead;
            if (inputs.Stunned)
                return Type05HandoverVeto.Stunned;
            if (inputs.CatchBusy)
                return Type05HandoverVeto.Catch;
            if (inputs.DoorBusy)
                return Type05HandoverVeto.Door;
            if (inputs.ScanActive)
                return Type05HandoverVeto.Scan;

            if (!PhaseAllows(inputs.Kind, inputs.Phase))
                return Type05HandoverVeto.Phase;
            if (!SenseAllows(inputs.Kind, inputs.Sense))
                return Type05HandoverVeto.Sense;
            if (!voluntary && inputs.Now - inputs.DepletedAt < Type05HandoverTuning.DepletionSettle)
                return Type05HandoverVeto.Settling;
            if (voluntary)
            {
                if (!inputs.RetireSpotOk)
                    return Type05HandoverVeto.RetireSpot;
                if (!inputs.PropPresent)
                    return Type05HandoverVeto.CurrentGone;
            }

            return Type05HandoverVeto.None;
        }

        private static bool PhaseAllows(Type05HandoverKind kind, Type05Phase phase)
        {
            switch (kind)
            {
                case Type05HandoverKind.Depleted:
                    return phase == Type05Phase.Shutdown;
                case Type05HandoverKind.Destroyed:
                    return phase == Type05Phase.Dying;
                default:
                    return phase == Type05Phase.Idle || phase == Type05Phase.Walking || phase == Type05Phase.Turning
                        || phase == Type05Phase.Working;
            }
        }

        private static bool SenseAllows(Type05HandoverKind kind, Type05SensePhase sense)
        {
            switch (kind)
            {
                case Type05HandoverKind.Chase:
                    return sense == Type05SensePhase.Hunting;
                case Type05HandoverKind.SearchIntercept:
                case Type05HandoverKind.Ambush:
                    return sense == Type05SensePhase.Searching;
                case Type05HandoverKind.Sound:
                case Type05HandoverKind.Work:
                    return sense == Type05SensePhase.None;
                case Type05HandoverKind.HuntedSound:
                    return sense == Type05SensePhase.Hunting || sense == Type05SensePhase.Verifying;
                default:
                    return true;
            }
        }

        /// <summary>
        /// What the robot does as a body wakes: a valid target is hunted when seen, else investigated on a sound clue,
        /// else searched for; with no target a sound clue is investigated, a search in progress goes on, a live ambush
        /// waits and otherwise the robot works.
        /// </summary>
        public static Type05WakeNext WakeNext(bool hasTarget, bool targetVisible, bool soundClue, bool searching, bool ambushLive)
        {
            if (hasTarget)
                return targetVisible ? Type05WakeNext.Hunt : soundClue ? Type05WakeNext.Investigate : Type05WakeNext.Search;
            if (soundClue)
                return Type05WakeNext.Investigate;
            if (searching)
                return Type05WakeNext.Search;
            return ambushLive ? Type05WakeNext.Ambush : Type05WakeNext.Work;
        }

        /// <summary>
        /// What a retired body's prop shows at now; lengths holds each clip's length indexed by Type05Clip. Sleep and
        /// Active show sleep at 0 (an Active body's prop is hidden). Resting plays the wake clip backwards from its end
        /// to its start, then sleeps. Shutdown plays the shutdown clip and holds its end. Destroyed plays the first fall
        /// clip, then the second, and holds its end. A time before the clip start counts as 0.
        /// </summary>
        public static Type05BodyPose PoseFor(Type05BodyMode mode, double clipStart, double now, IReadOnlyList<float> lengths)
        {
            double elapsed = Math.Max(0.0, now - clipStart);
            switch (mode)
            {
                case Type05BodyMode.Resting:
                {
                    double length = lengths[(int)Type05Clip.WakeReverse];
                    return elapsed < length
                        ? new Type05BodyPose(Type05Clip.WakeReverse, (float)Math.Clamp(length - elapsed, 0.0, length), true)
                        : new Type05BodyPose(Type05Clip.Sleep, 0f, false);
                }

                case Type05BodyMode.Shutdown:
                {
                    double length = lengths[(int)Type05Clip.Shutdown];
                    return new Type05BodyPose(Type05Clip.Shutdown, (float)Math.Min(elapsed, length), elapsed < length);
                }

                case Type05BodyMode.Destroyed:
                {
                    double startLength = lengths[(int)Type05Clip.FallStart];
                    if (elapsed < startLength)
                        return new Type05BodyPose(Type05Clip.FallStart, (float)elapsed, true);

                    double endLength = lengths[(int)Type05Clip.FallEnd];
                    double endElapsed = elapsed - startLength;
                    return new Type05BodyPose(Type05Clip.FallEnd, (float)Math.Min(endElapsed, endLength), endElapsed < endLength);
                }

                default:
                    return new Type05BodyPose(Type05Clip.Sleep, 0f, false);
            }
        }

        /// <summary>
        /// The host's verdict on a melee hit reported on a dormant body whose centre is centre. The spark first: the sender
        /// plays a controlled, living player (senderAlive) standing at player, point is finite and at most ImpactPointReach
        /// from the centre, the player at most ImpactPlayerReach from it, and sinceRelay (seconds since the body's last
        /// relayed hit) is at least ImpactRelaySeconds. Then the sound: the first wake is done and the body is shown and not
        /// destroyed. The tests run in that order; the first that fails names the verdict.
        /// </summary>
        public static Type05BodyImpact ImpactAccepted(bool senderAlive, Type05Point point, Type05Point centre, Type05Point player,
            double sinceRelay, bool firstWakeDone, bool shown, bool destroyed)
        {
            if (!senderAlive)
                return Type05BodyImpact.Sender;
            if (!Type05SightObservation.Finite(point) || Type05Point.Distance(point, centre) > Type05HandoverTuning.ImpactPointReach)
                return Type05BodyImpact.Point;
            if (Type05Point.Distance(player, centre) > Type05HandoverTuning.ImpactPlayerReach)
                return Type05BodyImpact.Distance;
            if (sinceRelay < Type05HandoverTuning.ImpactRelaySeconds)
                return Type05BodyImpact.Rate;
            if (!firstWakeDone)
                return Type05BodyImpact.BeforeFirstWake;
            if (!shown)
                return Type05BodyImpact.Hidden;
            return destroyed ? Type05BodyImpact.Destroyed : Type05BodyImpact.Ok;
        }

        /// <summary>The verdict sparks on every machine: Ok, BeforeFirstWake, Hidden and Destroyed.</summary>
        public static bool ImpactRelays(Type05BodyImpact verdict) =>
            verdict == Type05BodyImpact.Ok || verdict == Type05BodyImpact.BeforeFirstWake
            || verdict == Type05BodyImpact.Hidden || verdict == Type05BodyImpact.Destroyed;

        /// <summary>The verdict as the body impact line names it.</summary>
        public static string ImpactText(Type05BodyImpact verdict)
        {
            switch (verdict)
            {
                case Type05BodyImpact.Ok:
                    return "ok";
                case Type05BodyImpact.BeforeFirstWake:
                    return "before-first-wake";
                case Type05BodyImpact.Sender:
                    return "sender";
                case Type05BodyImpact.Point:
                    return "point";
                case Type05BodyImpact.Distance:
                    return "distance";
                case Type05BodyImpact.Hidden:
                    return "hidden";
                case Type05BodyImpact.Destroyed:
                    return "destroyed";
                default:
                    return "rate";
            }
        }

        private static float SquaredDistance(Type05Point point, in Type05BodyState shown)
        {
            float dx = shown.X - point.X;
            float dy = shown.Y - point.Y;
            float dz = shown.Z - point.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static float SquaredDistance(Type05Point a, Type05Point b)
        {
            float dx = b.X - a.X;
            float dy = b.Y - a.Y;
            float dz = b.Z - a.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        // Puts one entry into the arrays kept ascending by squared distance, after any entry at an equal distance; the
        // arrays have room for it. Returns the new count.
        private static int Insert(int[] indices, float[] squared, int count, int index, float distance)
        {
            int at = count;
            while (at > 0 && squared[at - 1] > distance)
            {
                squared[at] = squared[at - 1];
                indices[at] = indices[at - 1];
                at--;
            }

            squared[at] = distance;
            indices[at] = index;
            return count + 1;
        }
    }
}
