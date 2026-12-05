using System;

namespace Y4NGZType05
{
    /// <summary>What a sense tick asks of the robot.</summary>
    internal enum Type05SenseCue
    {
        None,

        /// <summary>A player was glimpsed while the pause between glimpses still ran.</summary>
        GlimpseRefused,

        /// <summary>A player was glimpsed: the caller offers the clue.</summary>
        Glimpse,

        /// <summary>A seen player is verified: the caller begins the verify.</summary>
        Scan,

        /// <summary>A seen player is hunted at once.</summary>
        Hunt,

        /// <summary>The robot searches where a seen player is.</summary>
        Search,
    }

    /// <summary>How a player slot changed since the last tick; every change but None forgets the slot.</summary>
    internal enum Type05SlotChange
    {
        None,
        Arrived,
        Left,
        Replaced,
        Died,
        Respawned,
    }

    /// <summary>
    /// One robot's sight on the host. Per player slot: the gauge, this tick's sample and whether the slot was read, the
    /// player's feet and their distance from the robot's feet, the feet a tick ago for the speed, the guard against a
    /// reaction every tick and who holds the slot. Per robot: the sight clock, the glimpse gate, the investigation and
    /// the slot its clue came from, the verify and the identified players. It calls the landed sight, investigate and
    /// verify rules. Ticks, glimpses and the investigation run on rule time; the verify runs on server time. The inputs
    /// S8 supplies are fields at their values before S8.
    /// </summary>
    internal sealed class Type05SenseMind
    {
        /// <summary>A glimpse clue snaps to the NavMesh within this many addon units.</summary>
        public const float GlimpseSnapUnits = 80f;

        /// <summary>The head looks this many addon units above a clue.</summary>
        public const float ClueLookUnits = 40f;

        /// <summary>The sense tick's interval before S8 supplies temper, in seconds.</summary>
        public const double DefaultCadenceSeconds = 0.1;

        private const long NoTick = long.MinValue;

        private enum SlotHolder : byte
        {
            Empty,
            Alive,
            Dead,
        }

        /// <summary>The interval between sense ticks, in rule-time seconds.</summary>
        public double CadenceSeconds { get; set; } = DefaultCadenceSeconds;

        /// <summary>Whether the robot searches (FillMultiplier's searching).</summary>
        public bool Searching { get; set; }

        /// <summary>The slot of the player the robot chases, or NoTarget.</summary>
        public int ChasedSlot { get; set; } = Type05State.NoTarget;

        /// <summary>The caller's fill multiplier and the sighting threshold of FillMultiplier.</summary>
        public float FillMultiplier { get; set; } = 1f;
        public float SightThreshold { get; set; } = 1f;

        /// <summary>The seen pick's distance factor per slot, or null for 1 everywhere.</summary>
        public float[] DistanceFactors { get; set; }

        /// <summary>Whether the robot has hunted recently (Decide's recentHunt).</summary>
        public bool RecentHunt { get; set; }

        /// <summary>The host's senses settings for this tick.</summary>
        public Type05SensesSettings Settings { get; set; } = Type05SensesSettings.Default;

        private readonly Type05SightGauge[] _gauges;
        private readonly Type05SightGauge[] _pickGauges;
        private readonly Type05SightSample[] _samples;
        private readonly bool[] _read;
        private readonly Type05Point[] _feet;
        private readonly float[] _feetDistance;
        private readonly float[] _rates;
        private readonly bool[] _central;
        private readonly bool[] _guarded;
        private readonly Type05Point[] _lastFeet;
        private readonly double[] _lastFeetTime;
        private readonly long[] _lastFeetTick;
        private readonly SlotHolder[] _holders;
        private readonly ulong[] _clientIds;
        private readonly bool[] _known;
        private readonly Type05IdentifiedSet _identified;

        private Type05SightClock _clock;
        private Type05GlimpseGate _gate;
        private Type05InvestigateState _investigation;
        private double _nextTick;
        private long _tick;
        private double _now;
        private float _dt;
        private bool _verifyTargetLost;

        /// <summary>The caller passes the game's player-slot count.</summary>
        public Type05SenseMind(int slots)
        {
            _gauges = new Type05SightGauge[slots];
            _pickGauges = new Type05SightGauge[slots];
            _samples = new Type05SightSample[slots];
            _read = new bool[slots];
            _feet = new Type05Point[slots];
            _feetDistance = new float[slots];
            _rates = new float[slots];
            _central = new bool[slots];
            _guarded = new bool[slots];
            _lastFeet = new Type05Point[slots];
            _lastFeetTime = new double[slots];
            _lastFeetTick = new long[slots];
            _holders = new SlotHolder[slots];
            _clientIds = new ulong[slots];
            _known = new bool[slots];
            _identified = new Type05IdentifiedSet(slots);
            Clear();
        }

        public int Slots => _gauges.Length;

        /// <summary>The seconds the last tick stepped every gauge by.</summary>
        public float StepSeconds => _dt;

        public bool Investigating => _investigation.Active;

        public Type05Point Clue => _investigation.Clue;

        public double StopUntil => _investigation.StopUntil;

        public Type05Point TurnTarget => _investigation.TurnTarget;

        /// <summary>The slot the current clue came from, or NoTarget.</summary>
        public int ClueSlot { get; private set; }

        public bool Verifying => VerifySlot != Type05State.NoTarget;

        /// <summary>The verified player's slot, or NoTarget.</summary>
        public int VerifySlot { get; private set; }

        /// <summary>The client who held VerifySlot when the verify began.</summary>
        public ulong VerifyClientId { get; private set; }

        /// <summary>
        /// Whether the verify's slot still holds the client it began on: false once that client left the slot or
        /// another took it, for the rest of the verify.
        /// </summary>
        public bool HoldsVerifyTarget => Verifying && !_verifyTargetLost;

        /// <summary>The server time the verify began at.</summary>
        public double VerifyStartTime { get; private set; }

        /// <summary>The verified player's feet at the last tick the robot saw them (Visible), else at the verify's start.</summary>
        public Type05Point VerifyFeet { get; private set; }

        /// <summary>The robot may glimpse while it neither verifies nor chases a player.</summary>
        public bool RobotMayGlimpse => !Verifying && ChasedSlot == Type05State.NoTarget;

        public Type05SightGauge Gauge(int slot) => _gauges[slot];

        public Type05SightSample Sample(int slot) => _samples[slot];

        /// <summary>The client that held the slot at its last record.</summary>
        public ulong ClientId(int slot) => _clientIds[slot];

        /// <summary>Whether this tick read the slot's player; an unread slot steps at rate 0.</summary>
        public bool Read(int slot) => _read[slot];

        public float Rate(int slot) => _rates[slot];

        public bool Central(int slot) => _central[slot];

        public bool Guarded(int slot) => (uint)slot < (uint)_guarded.Length && _guarded[slot];

        public bool IsIdentified(int slot) => _identified.IsIdentified(slot);

        public Type05Point Feet(int slot) => _feet[slot];

        public float FeetDistance(int slot) => _feetDistance[slot];

        /// <summary>
        /// Starts a sense tick when one is due at rule time now, every CadenceSeconds: one sight clock step for every
        /// player, and every slot unread until the caller reads it. False when no tick is due.
        /// </summary>
        public bool BeginTick(double now)
        {
            if (now < _nextTick)
            {
                return false;
            }

            _nextTick = now + CadenceSeconds;
            _dt = _clock.Advance(now);
            _now = now;
            _tick++;
            Array.Clear(_read, 0, _read.Length);
            return true;
        }

        /// <summary>
        /// Records who holds a slot this tick: controlled, dead (and not controlled) or empty, and the client. A change
        /// since the last record (a player arriving, leaving, dying or respawning, or another client in the slot)
        /// forgets the slot. The first record after Clear only records.
        /// </summary>
        public Type05SlotChange TrackPlayer(int slot, bool controlled, bool dead, ulong clientId)
        {
            SlotHolder holder = controlled ? SlotHolder.Alive : dead ? SlotHolder.Dead : SlotHolder.Empty;
            Type05SlotChange change = Type05SlotChange.None;
            if (_known[slot])
            {
                SlotHolder was = _holders[slot];
                if (holder == SlotHolder.Empty)
                {
                    change = was == SlotHolder.Empty ? Type05SlotChange.None : Type05SlotChange.Left;
                }
                else if (was == SlotHolder.Empty)
                {
                    change = Type05SlotChange.Arrived;
                }
                else if (clientId != _clientIds[slot])
                {
                    change = Type05SlotChange.Replaced;
                }
                else if (holder != was)
                {
                    change = holder == SlotHolder.Dead ? Type05SlotChange.Died : Type05SlotChange.Respawned;
                }
            }

            _known[slot] = true;
            _holders[slot] = holder;
            _clientIds[slot] = clientId;
            if (change != Type05SlotChange.None)
            {
                if (Verifying && slot == VerifySlot && (holder == SlotHolder.Empty || clientId != VerifyClientId))
                {
                    _verifyTargetLost = true;
                }

                Forget(slot);
            }

            return change;
        }

        /// <summary>
        /// The player's speed in m/s from their feet at the previous tick to feet now; it keeps feet for the next tick.
        /// False when the previous tick has no feet of this slot (or the feet are not finite): the read is invalid then.
        /// </summary>
        public bool TrySpeed(int slot, Type05Point feet, out float speed)
        {
            bool previous = _lastFeetTick[slot] == _tick - 1;
            Type05Point last = _lastFeet[slot];
            double lastTime = _lastFeetTime[slot];
            if (Type05SightObservation.Finite(feet))
            {
                _lastFeet[slot] = feet;
                _lastFeetTime[slot] = _now;
                _lastFeetTick[slot] = _tick;
            }
            else
            {
                _lastFeetTick[slot] = NoTick;
            }

            speed = 0f;
            return previous && Type05SightObservation.TryPlanarSpeed(last, lastTime, feet, _now, out speed);
        }

        /// <summary>
        /// This tick's read of a slot's player: the completed sample, the feet and their distance from the robot's feet.
        /// False, and the slot stays unread, when the feet or the distance are not finite.
        /// </summary>
        public bool Observe(int slot, in Type05SightSample sample, Type05Point feet, float feetDistance)
        {
            if (!Type05SightObservation.Finite(feet) || !float.IsFinite(feetDistance))
            {
                return false;
            }

            _samples[slot] = sample;
            _feet[slot] = feet;
            _feetDistance[slot] = feetDistance;
            _read[slot] = true;
            return true;
        }

        /// <summary>
        /// Ends the tick. Every gauge steps: a read slot at its rate and fill multiplier, an unread one at rate 0, so it
        /// is unrated and cannot be picked. A guard clears once its gauge is below the glimpse level, and the pick runs
        /// with guarded slots unrated. While verifying it only follows the target's feet while the target holds its slot
        /// and is visible, so another player in the slot never feeds the verify.
        /// Otherwise a seen player gets the verify rule's reaction (slot and identify set), and a glimpsed one a glimpse
        /// when the gate lets it, or GlimpseRefused.
        /// </summary>
        public Type05SenseCue EndTick(out int slot, out bool identify)
        {
            slot = Type05State.NoTarget;
            identify = false;
            for (int i = 0; i < _gauges.Length; i++)
            {
                float rate = 0f;
                bool central = false;
                float multiplier = 1f;
                if (_read[i])
                {
                    rate = Type05Sight.Rate(_samples[i], Settings, out central);
                    multiplier = Type05Sight.FillMultiplier(Searching, i == ChasedSlot, FillMultiplier, SightThreshold);
                }

                _gauges[i].Step(rate, central, _dt, _now, multiplier);
                _rates[i] = rate;
                _central[i] = central;
                if (_guarded[i] && _gauges[i].Value < Type05SensesTuning.GlimpseLevel)
                {
                    _guarded[i] = false;
                }

                _pickGauges[i] = _gauges[i];
                if (_guarded[i])
                {
                    _pickGauges[i].Rated = false;
                }
            }

            if (Verifying)
            {
                if (!_verifyTargetLost && _read[VerifySlot] && Type05Sight.Visible(_samples[VerifySlot], Settings))
                {
                    VerifyFeet = _feet[VerifySlot];
                }

                return Type05SenseCue.None;
            }

            int pick = Type05Sight.Pick(_pickGauges, _samples, out bool seen, DistanceFactors);
            if (pick < 0)
            {
                return Type05SenseCue.None;
            }

            slot = pick;
            if (!seen)
            {
                return _gate.TryAccept(RobotMayGlimpse, _now) ? Type05SenseCue.Glimpse : Type05SenseCue.GlimpseRefused;
            }

            bool visible = Type05Sight.Visible(_samples[pick], Settings);
            switch (Type05Verify.Decide(_feetDistance[pick], _identified.IsIdentified(pick), RecentHunt, visible, out identify))
            {
                case Type05SightReaction.Scan:
                    return Type05SenseCue.Scan;
                case Type05SightReaction.Hunt:
                    return Type05SenseCue.Hunt;
                default:
                    return Type05SenseCue.Search;
            }
        }

        /// <summary>A clue glimpsed from slot's player enters the investigation at rule time now.</summary>
        public Type05ClueOffer OfferGlimpse(int slot, Type05Point clue, double now)
        {
            ClueSlot = slot;
            return Type05Investigate.OfferGlimpse(ref _investigation, clue, now);
        }

        /// <summary>
        /// Whether a noise of this loudness would change nothing: the robot verifies, or an investigation runs whose noise
        /// is louder (Type05Investigate.OfferNoise's quieter rule).
        /// </summary>
        public bool NoiseOutranked(float loudness) => Verifying || (_investigation.Active && loudness < _investigation.Loudness);

        /// <summary>
        /// A heard clue from slot's player (or NoTarget) at rule time now. Ignored while verifying (scan or grace), else
        /// Type05Investigate.OfferNoise; Started or Replaced records ClueSlot = slot, Ignored changes nothing.
        /// </summary>
        public Type05ClueOffer OfferNoise(int slot, Type05Point clue, float loudness, double now)
        {
            if (Verifying)
            {
                return Type05ClueOffer.Ignored;
            }

            Type05ClueOffer offer = Type05Investigate.OfferNoise(ref _investigation, clue, loudness, now);
            if (offer != Type05ClueOffer.Ignored)
            {
                ClueSlot = slot;
            }

            return offer;
        }

        /// <summary>The investigation's step (Type05Investigate.Step) at rule time now.</summary>
        public Type05InvestigateAction InvestigateStep(Type05Point robotFeet, float forwardX, float forwardZ, double now, bool routeEnded,
            out bool turnBody)
        {
            return Type05Investigate.Step(ref _investigation, robotFeet, forwardX, forwardZ, now, routeEnded, out turnBody);
        }

        /// <summary>The verify of slot's player begins at server time serverNow; the investigation ends.</summary>
        public void BeginVerify(int slot, double serverNow)
        {
            Type05Investigate.End(ref _investigation);
            ClueSlot = Type05State.NoTarget;
            VerifySlot = slot;
            VerifyClientId = _clientIds[slot];
            VerifyStartTime = serverNow;
            VerifyFeet = _feet[slot];
            _verifyTargetLost = false;
        }

        /// <summary>The verify's phase at server time serverNow: Type05Verify.Phase on the server time since it began.</summary>
        public Type05VerifyPhase VerifyPhase(double serverNow, bool visible, bool targetValid, out bool identify)
        {
            return Type05Verify.Phase(serverNow - VerifyStartTime, visible, targetValid, out identify);
        }

        /// <summary>
        /// Every sense result ends here: the investigation, the verify, the chase (EndChase) and the search end. A sight
        /// result arms slot's guard, so that player starts no new reaction until their gauge drops below the glimpse level;
        /// identify marks them identified. A verify whose target no longer holds its slot ends without either for the
        /// slot's new holder.
        /// </summary>
        public void Outcome(int slot, bool sightResult, bool identify)
        {
            bool targetLost = Verifying && slot == VerifySlot && _verifyTargetLost;
            Type05Investigate.End(ref _investigation);
            ClueSlot = Type05State.NoTarget;
            EndVerify();
            EndChase();
            Searching = false;
            if ((uint)slot >= (uint)_gauges.Length || targetLost)
            {
                return;
            }

            if (sightResult)
            {
                _guarded[slot] = true;
            }

            if (identify)
            {
                _identified.Identify(slot);
            }
        }

        /// <summary>
        /// The chase ends: the chased player's guard is released, so their next sighting reacts through Decide at once,
        /// and no slot is chased.
        /// </summary>
        public void EndChase()
        {
            if ((uint)ChasedSlot < (uint)_guarded.Length)
            {
                _guarded[ChasedSlot] = false;
            }

            ChasedSlot = Type05State.NoTarget;
        }

        /// <summary>Forgets a slot's player: identification, gauge, sample, guard and position history.</summary>
        public void Forget(int slot)
        {
            _identified.Forget(slot);
            ClearSlot(slot);
        }

        /// <summary>The wake reset: every gauge, sample, position history and guard, and the sight clock.</summary>
        public void ResetSight()
        {
            for (int slot = 0; slot < _gauges.Length; slot++)
            {
                ClearSlot(slot);
            }

            _clock = default;
            _nextTick = 0.0;
        }

        /// <summary>
        /// The despawn and round reset: ResetSight, the glimpse pause, the investigation and its clue slot, the verify,
        /// the chase and the search, the identified players and the slot records.
        /// </summary>
        public void Clear()
        {
            ResetSight();
            _gate = default;
            _investigation = default;
            ClueSlot = Type05State.NoTarget;
            EndVerify();
            ChasedSlot = Type05State.NoTarget;
            Searching = false;
            _identified.Clear();
            Array.Clear(_known, 0, _known.Length);
        }

        private void ClearSlot(int slot)
        {
            _gauges[slot] = default;
            _samples[slot] = default;
            _read[slot] = false;
            _rates[slot] = 0f;
            _central[slot] = false;
            _guarded[slot] = false;
            _lastFeetTick[slot] = NoTick;
        }

        private void EndVerify()
        {
            VerifySlot = Type05State.NoTarget;
            VerifyClientId = 0;
            VerifyStartTime = 0.0;
            VerifyFeet = default;
            _verifyTargetLost = false;
        }
    }
}
