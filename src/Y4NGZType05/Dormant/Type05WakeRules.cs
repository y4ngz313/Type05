using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>Roll: the vanilla spawn roll's vent spawn. Forced: any direct spawn by a debug tool or another mod.</summary>
    internal enum Type05SpawnSource : byte
    {
        Roll = 0,
        Forced = 1,
    }

    /// <summary>
    /// WakeNow: the enemy takes body Body now. Hold: body Body is reserved for the mind, which wakes at WakeAt
    /// (delivered later by Tick). RiseInPlace: no body; the robot wakes where it spawned. Decline: this spawn
    /// must not produce a robot.
    /// </summary>
    internal enum Type05SpawnOutcome : byte
    {
        None = 0,
        WakeNow = 1,
        Hold = 2,
        RiseInPlace = 3,
        Decline = 4,
    }

    /// <summary>What a vanilla roll does when no dormant body is left.</summary>
    internal enum Type05NoBodyRoll : byte
    {
        KeepOutOfRoll = 0,
        RiseWhereSpawned = 1,
    }

    /// <summary>The answer to one spawn. Source is that spawn's source, so the host knows whether a robot exists (Forced) or must be spawned (Roll) when the mind wakes.</summary>
    internal readonly struct Type05SpawnDecision
    {
        public static readonly Type05SpawnDecision None = new Type05SpawnDecision(Type05SpawnOutcome.None, Type05State.NoBody, 0.0, Type05SpawnSource.Roll);

        public readonly Type05SpawnOutcome Outcome;
        public readonly int Body;
        public readonly double WakeAt;
        public readonly Type05SpawnSource Source;

        public Type05SpawnDecision(Type05SpawnOutcome outcome, int body, double wakeAt, Type05SpawnSource source)
        {
            Outcome = outcome;
            Body = body;
            WakeAt = wakeAt;
            Source = source;
        }
    }

    /// <summary>
    /// One mind at a time wakes at a dormant body, never before an earliest time picked at random after the
    /// ship landed. It reads no clock; the host passes the time in.
    /// </summary>
    internal sealed class Type05WakeRules
    {
        // What a vanilla roll does when no dormant body is left; the only place this choice lives.
        public const Type05NoBodyRoll NoBodyRoll = Type05NoBodyRoll.KeepOutOfRoll;

        private enum MindState : byte
        {
            None = 0,
            Held = 1,
            Awake = 2,
        }

        private readonly Type05NoBodyRoll _noBodyRoll;
        private readonly HashSet<int> _removed = new HashSet<int>();
        private int _bodyCount;
        private MindState _mind;
        private int _mindBody = Type05State.NoBody;
        private Type05SpawnSource _mindSource;
        private bool _landed;
        private bool _closed;
        private double _landedAt;
        private double _earliestWakeAt = double.PositiveInfinity;

        public Type05WakeRules(Type05NoBodyRoll noBodyRoll = NoBodyRoll)
        {
            _noBodyRoll = noBodyRoll;
        }

        public int BodyCount => _bodyCount;

        /// <summary>Bodies that are neither removed this round nor the mind's body.</summary>
        public int DormantCount => _bodyCount - _removed.Count - (_mindBody != Type05State.NoBody ? 1 : 0);

        /// <summary>The body the mind holds or woke at; Type05State.NoBody when there is none or it rose in place.</summary>
        public int MindBody => _mindBody;

        public bool IsHeld => _mind == MindState.Held;

        public bool IsAwake => _mind == MindState.Awake;

        public bool Landed => _landed;

        public double LandedAt => _landedAt;

        /// <summary>Infinity before landing.</summary>
        public double EarliestWakeAt => _earliestWakeAt;

        /// <summary>The ship is leaving: CloseRound ran and neither BeginRound nor EndRound since.</summary>
        public bool Closed => _closed;

        /// <summary>The round is not closed, no mind is held or awake, and a body is left or the no-body choice lets a roll rise in place.</summary>
        public bool CanTakeRoll => !_closed && _mind == MindState.None
            && (DormantCount > 0 || _noBodyRoll == Type05NoBodyRoll.RiseWhereSpawned);

        public bool IsDormant(int body) => body >= 0 && body < _bodyCount && body != _mindBody && !_removed.Contains(body);

        /// <summary>Clears the round, then stands bodyCount bodies, indexed 0 to bodyCount - 1 in the planner's order.</summary>
        public void BeginRound(int bodyCount)
        {
            EndRound();
            _bodyCount = Math.Max(0, bodyCount);
        }

        // Only the host's delayed placement can populate an already open round. Preserve its
        // original landing time, wake roll and any mind a direct spawn has already created.
        internal void FinishPlacement(int bodyCount)
        {
            if (!_closed && _bodyCount == 0)
                _bodyCount = Math.Max(0, bodyCount);
        }

        /// <summary>The first call per round wins: it picks the earliest wake time inside the window.</summary>
        public void NoteLanded(double now, Type05WakeWindow window, Random random)
        {
            if (_landed)
            {
                return;
            }

            _landed = true;
            _landedAt = now;
            _earliestWakeAt = now + window.MinSeconds + random.NextDouble() * (window.MaxSeconds - window.MinSeconds);
        }

        public Type05SpawnDecision OnSpawn(double now, Type05SpawnSource source, Random random)
        {
            if (_closed || _mind != MindState.None)
            {
                return new Type05SpawnDecision(Type05SpawnOutcome.Decline, Type05State.NoBody, 0.0, source);
            }

            return Answer(_landed && now >= _earliestWakeAt, now, source, random);
        }

        // A spawn with no mind out: the k-th dormant body in ascending index order, woken now or held until the
        // earliest wake time, or what that source gets when no body is left.
        private Type05SpawnDecision Answer(bool wakeNow, double now, Type05SpawnSource source, Random random)
        {
            int dormant = DormantCount;
            if (dormant == 0)
            {
                if (source == Type05SpawnSource.Roll && _noBodyRoll == Type05NoBodyRoll.KeepOutOfRoll)
                {
                    return new Type05SpawnDecision(Type05SpawnOutcome.Decline, Type05State.NoBody, 0.0, source);
                }

                _mind = MindState.Awake;
                return new Type05SpawnDecision(Type05SpawnOutcome.RiseInPlace, Type05State.NoBody, 0.0, source);
            }

            int body = DormantBody(random.Next(dormant));
            _mindBody = body;
            _mindSource = source;
            if (wakeNow)
            {
                _mind = MindState.Awake;
                return new Type05SpawnDecision(Type05SpawnOutcome.WakeNow, body, now, source);
            }

            _mind = MindState.Held;
            return new Type05SpawnDecision(Type05SpawnOutcome.Hold, body, _earliestWakeAt, source);
        }

        /// <summary>Wakes a held mind whose time has come; Source is that of the spawn it held.</summary>
        public Type05SpawnDecision Tick(double now)
        {
            if (_closed || _mind != MindState.Held || !_landed || now < _earliestWakeAt)
            {
                return Type05SpawnDecision.None;
            }

            _mind = MindState.Awake;
            return new Type05SpawnDecision(Type05SpawnOutcome.WakeNow, _mindBody, now, _mindSource);
        }

        /// <summary>Wakes a held mind immediately regardless of EarliestWakeAt (e.g. an Afterlife ghost possessing a dormant robot).</summary>
        public bool ForceWakeHeld()
        {
            if (_closed || _mind != MindState.Held)
                return false;

            _mind = MindState.Awake;
            return true;
        }

        /// <summary>
        /// The held or awake mind is gone; false, with nothing changed, when none is. A body the mind had stays
        /// dormant when bodyRemains (no robot took it) and is gone for the round otherwise (a robot woke from it).
        /// Landing, the earliest wake time and a closed round stay.
        /// </summary>
        public bool ReleaseMind(bool bodyRemains)
        {
            if (_mind == MindState.None)
            {
                return false;
            }

            if (_mindBody != Type05State.NoBody && !bodyRemains)
            {
                _removed.Add(_mindBody);
            }

            _mind = MindState.None;
            _mindBody = Type05State.NoBody;
            _mindSource = Type05SpawnSource.Roll;
            return true;
        }

        /// <summary>
        /// The awake mind moved into body, a dormant one: it is the mind's body now, and the body it left stays dormant
        /// with no release, refund or roll. False, with nothing changed, when no mind is awake or body is not dormant.
        /// </summary>
        public bool SetMindBody(int body)
        {
            if (_mind != MindState.Awake || !IsDormant(body))
            {
                return false;
            }

            _mindBody = body;
            return true;
        }

        /// <summary>
        /// Body is gone for the round without a robot taking it (another mod or a debug tool removed it); false,
        /// with nothing changed, when it is neither dormant nor a held roll's. A dormant body leaves the pick. A
        /// held roll, which has no robot yet, is answered again as the same roll but never woken here: heldRoll
        /// holds it at another dormant body until the same earliest wake time, or, with none left, is what a roll
        /// with no body gets. The body of an awake mind or a held forced mind is its robot's place and stays.
        /// </summary>
        public bool RemoveBody(int body, Random random, out Type05SpawnDecision heldRoll)
        {
            heldRoll = Type05SpawnDecision.None;
            if (IsDormant(body))
            {
                _removed.Add(body);
                return true;
            }

            if (body != _mindBody || _mind != MindState.Held || _mindSource != Type05SpawnSource.Roll)
            {
                return false;
            }

            ReleaseMind(bodyRemains: false);
            heldRoll = Answer(false, 0.0, Type05SpawnSource.Roll, random);
            return true;
        }

        /// <summary>
        /// The ship is leaving. A held roll's mind, which has no robot yet, is dropped and its body stays dormant;
        /// an awake mind or a held forced mind, whose robot exists, stays until ReleaseMind. Until BeginRound or
        /// EndRound every spawn is declined, no held mind wakes and no roll is taken.
        /// </summary>
        public void CloseRound()
        {
            _closed = true;
            if (_mind == MindState.Held && _mindSource == Type05SpawnSource.Roll)
            {
                ReleaseMind(bodyRemains: true);
            }
        }

        public void EndRound()
        {
            _bodyCount = 0;
            _removed.Clear();
            _mind = MindState.None;
            _mindBody = Type05State.NoBody;
            _mindSource = Type05SpawnSource.Roll;
            _landed = false;
            _closed = false;
            _landedAt = 0.0;
            _earliestWakeAt = double.PositiveInfinity;
        }

        private int DormantBody(int rank)
        {
            for (int body = 0; body < _bodyCount; body++)
            {
                if (!_removed.Contains(body) && rank-- == 0)
                {
                    return body;
                }
            }

            throw new InvalidOperationException("The rank lies beyond the dormant bodies.");
        }
    }
}
