using System;

namespace Y4NGZType05
{
    /// <summary>A player's pacing phase.</summary>
    internal enum Type05DirectorPhase
    {
        Build,
        Pressure,
        Release,
        Rest,
    }

    /// <summary>What identity tracking did to a slot's record.</summary>
    internal enum Type05DirectorTrack
    {
        /// <summary>Nothing changed.</summary>
        None,

        /// <summary>A fresh record was created.</summary>
        Created,

        /// <summary>The record was removed: the slot no longer holds that valid player.</summary>
        Removed,

        /// <summary>The record was removed and a fresh one created for another holder.</summary>
        Replaced,
    }

    /// <summary>What began the running search: a sense or a clue that took over an order (Real), a hint, or a cold-trail revisit.</summary>
    internal enum Type05SearchSource : byte
    {
        Real,
        Hint,
        ColdTrail,
    }

    /// <summary>What the runtime reads of one slot for one pacing tick.</summary>
    internal struct Type05DirectorInput
    {
        /// <summary>The slot holds a controlled, living player.</summary>
        public bool Valid;

        public ulong ClientId;

        /// <summary>Robot-to-player distance in metres; +infinity when the robot is not active.</summary>
        public float RobotDistance;

        /// <summary>The robot hunts, verifies or attacks (recovery included) this player.</summary>
        public bool Engaged;

        /// <summary>The senses' latest sample of this player saw them.</summary>
        public bool Visible;
    }

    /// <summary>What the runtime reads of the pursuit for one pursuit tick.</summary>
    internal struct Type05DirectorPursuit
    {
        /// <summary>The robot hunts, verifies or is busy with a catch.</summary>
        public bool Pursuing;

        /// <summary>Pressure per second while pursuing: 0.09 for a catch, else 0.035 plus the visible bonus.</summary>
        public double Rate;

        /// <summary>The pursued player's slot, or -1.</summary>
        public int Slot;

        public ulong ClientId;

        /// <summary>The robot is awake in work: no sense phase, no catch, no door work, no damage phase.</summary>
        public bool Available;

        /// <summary>The robot investigates, or searches for a real source (an order's revisit counts).</summary>
        public bool InvestigatingReal;
    }

    /// <summary>The anchor and radius of a hint zone.</summary>
    internal readonly struct Type05DirectorZone
    {
        public readonly Type05Point Anchor;
        public readonly float Radius;

        /// <summary>The anchor is a quantised recent noise point rather than the player's grid cell.</summary>
        public readonly bool FromNoise;

        public Type05DirectorZone(Type05Point anchor, float radius, bool fromNoise)
        {
            Anchor = anchor;
            Radius = radius;
            FromNoise = fromNoise;
        }
    }

    /// <summary>
    /// The host's pacing director, Unity-free: per-player records (pressure, phase, heat, anchor, exposure, zone
    /// failures), the hint schedule, pursuit pressure and relief, escapes, the withdrawal and the cold trails. Every
    /// record belongs to one holder of a slot and dies with it. Times are rule-clock seconds. Arrays are sized at
    /// construction; nothing allocates afterwards.
    /// </summary>
    internal sealed partial class Type05DirectorMind
    {
        /// <summary>The trail owner value that names no player; the same as Type05SearchInput.NoClient.</summary>
        public const ulong NoOwner = Type05SearchInput.NoClient;

        private struct Record
        {
            public bool Used;
            public ulong Client;
            public double Pressure;
            public Type05DirectorPhase Phase;
            public Type05DirectorPhase PhaseBefore;
            public bool EnteredRelease;
            public double PhaseAt;
            public double Intensity;
            public double Heat;
            public double LastEncounter;
            public double RestUntil;
            public bool HasAnchor;
            public Type05Point Anchor;
            public double AnchorRefreshAt;
            public double AnchorNoiseAt;
            public Type05Point NoisePoint;
            public double NoiseAt;
            public double LastHint;
            public int ZoneFailures;
            public double ZoneFailureUntil;
            public double Exposure;
            public double ExposureSeconds;
        }

        private readonly Record[] _records;

        private bool _ticked;
        private double _lastTick;

        private double _nextHint;
        private int _failedAttempts;

        private double _lastStimulus;

        private bool _pursuitTicked;
        private double _pursuitLast;
        private double _pursuitPressure;
        private bool _wasPursuing;
        private bool _hasPending;
        private double _pending;
        private double _reliefUntil;
        private bool _pendingBegun;
        private bool _reliefBegun;
        private int _escapes;
        private double _lastEscape;

        private Type05Point _withdrawFrom;
        private double _withdrawUntil;

        /// <summary>A director for this many player slots, knowing nothing.</summary>
        public Type05DirectorMind(int slots)
        {
            _records = new Record[slots];
            Clear();
        }

        /// <summary>The number of player slots.</summary>
        public int Slots => _records.Length;

        /// <summary>Forgets every record, trail, schedule, relief, escape, withdrawal and stimulus.</summary>
        public void Clear()
        {
            for (int i = 0; i < _records.Length; i++)
            {
                _records[i] = default;
            }

            _trailCount = 0;
            _orphaned = 0;
            _ticked = false;
            _lastTick = 0.0;
            _nextHint = 0.0;
            _failedAttempts = 0;
            _lastStimulus = double.NegativeInfinity;
            _pursuitTicked = false;
            _pursuitLast = 0.0;
            _pursuitPressure = 0.0;
            _wasPursuing = false;
            _hasPending = false;
            _pending = 0.0;
            _reliefUntil = 0.0;
            _pendingBegun = false;
            _reliefBegun = false;
            _escapes = 0;
            _lastEscape = double.NegativeInfinity;
            _withdrawFrom = default;
            _withdrawUntil = double.NegativeInfinity;
        }

        // ---------------------------------------------------------------- identity and records

        /// <summary>
        /// Keeps the slot's record in line with its holder: a record whose holder is no longer the valid player is
        /// removed (its trails lose their owner); a valid holder without a record gets a fresh one. A creation after the
        /// first tick resets the failure count and brings the next attempt to no later than now + 3.
        /// </summary>
        public Type05DirectorTrack Track(int slot, bool valid, ulong clientId, double now)
        {
            _orphaned = 0;
            if ((uint)slot >= (uint)_records.Length)
            {
                return Type05DirectorTrack.None;
            }

            bool removed = false;
            if (_records[slot].Used && !(valid && _records[slot].Client == clientId))
            {
                OrphanTrails(_records[slot].Client);
                _records[slot] = default;
                removed = true;
            }

            bool created = false;
            if (valid && !_records[slot].Used)
            {
                _records[slot] = new Record
                {
                    Used = true,
                    Client = clientId,
                    Phase = Type05DirectorPhase.Build,
                    PhaseBefore = Type05DirectorPhase.Build,
                    PhaseAt = now,
                    LastEncounter = now,
                    AnchorNoiseAt = double.NegativeInfinity,
                    NoiseAt = double.NegativeInfinity,
                    LastHint = -1000.0,
                };
                created = true;
                if (_ticked)
                {
                    _failedAttempts = 0;
                    _nextHint = Math.Min(_nextHint, now + Type05DirectorTuning.FirstAttemptSeconds);
                }
            }

            if (created)
            {
                return removed ? Type05DirectorTrack.Replaced : Type05DirectorTrack.Created;
            }

            return removed ? Type05DirectorTrack.Removed : Type05DirectorTrack.None;
        }

        /// <summary>The slot has a record.</summary>
        public bool Has(int slot) => (uint)slot < (uint)_records.Length && _records[slot].Used;

        /// <summary>The slot whose record belongs to this client, or -1.</summary>
        public int SlotOf(ulong clientId)
        {
            for (int i = 0; i < _records.Length; i++)
            {
                if (_records[i].Used && _records[i].Client == clientId)
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>The client the slot's record belongs to; NoOwner when it has none.</summary>
        public ulong Client(int slot) => Has(slot) ? _records[slot].Client : NoOwner;

        /// <summary>The slot's record is in release or rest.</summary>
        public bool Calm(int slot) =>
            Has(slot) && (_records[slot].Phase == Type05DirectorPhase.Release || _records[slot].Phase == Type05DirectorPhase.Rest);

        /// <summary>The slot's record is in the pressure phase.</summary>
        public bool InPressure(int slot) => Has(slot) && _records[slot].Phase == Type05DirectorPhase.Pressure;

        /// <summary>The record's phase; Build without a record.</summary>
        public Type05DirectorPhase Phase(int slot) => Has(slot) ? _records[slot].Phase : Type05DirectorPhase.Build;

        /// <summary>The record's phase before the last tick.</summary>
        public Type05DirectorPhase PhaseBefore(int slot) => Has(slot) ? _records[slot].PhaseBefore : Type05DirectorPhase.Build;

        /// <summary>The record entered release during the last tick, even if it went on to rest.</summary>
        public bool EnteredRelease(int slot) => Has(slot) && _records[slot].EnteredRelease;

        /// <summary>When the record entered its phase.</summary>
        public double PhaseAt(int slot) => Has(slot) ? _records[slot].PhaseAt : 0.0;

        /// <summary>Pressure points, 0 to 100.</summary>
        public double Pressure(int slot) => Has(slot) ? _records[slot].Pressure : 0.0;

        /// <summary>The intensity the last tick measured.</summary>
        public double Intensity(int slot) => Has(slot) ? _records[slot].Intensity : 0.0;

        /// <summary>Noise heat, 0 to 30.</summary>
        public double Heat(int slot) => Has(slot) ? _records[slot].Heat : 0.0;

        /// <summary>When the current rest may end.</summary>
        public double RestUntil(int slot) => Has(slot) ? _records[slot].RestUntil : 0.0;

        /// <summary>The last time the player was in contact with the robot.</summary>
        public double LastEncounter(int slot) => Has(slot) ? _records[slot].LastEncounter : 0.0;

        /// <summary>When a hint last began for the player; -1000 before any.</summary>
        public double LastHint(int slot) => Has(slot) ? _records[slot].LastHint : -1000.0;

        /// <summary>The record's anchor, if it has one.</summary>
        public bool TryGetAnchor(int slot, out Type05Point anchor)
        {
            if (Has(slot) && _records[slot].HasAnchor)
            {
                anchor = _records[slot].Anchor;
                return true;
            }

            anchor = default;
            return false;
        }

        /// <summary>The record's exposure to the robot's pursuit, 0 to 1.</summary>
        public double Exposure(int slot) => Has(slot) ? _records[slot].Exposure : 0.0;

        /// <summary>The seconds the player has spent pursued.</summary>
        public double ExposureSeconds(int slot) => Has(slot) ? _records[slot].ExposureSeconds : 0.0;

        /// <summary>
        /// The pacing tick for every record whose holder is still the input's valid player: intensity, contact, pressure,
        /// heat and the ordered phase transitions. dt is the time since the last tick, 0 to 1.5 (0 on the first).
        /// </summary>
        public void Tick(double now, int strength, Type05DirectorInput[] inputs, Random random)
        {
            Type05DirectorProfile profile = Type05DirectorTuning.Profile(strength);
            double dt = _ticked ? Math.Clamp(now - _lastTick, 0.0, Type05DirectorTuning.MaxElapsedSeconds) : 0.0;
            _ticked = true;
            _lastTick = now;

            for (int slot = 0; slot < _records.Length; slot++)
            {
                ref Record record = ref _records[slot];
                if (!record.Used)
                {
                    continue;
                }

                record.PhaseBefore = record.Phase;
                record.EnteredRelease = false;
                Type05DirectorInput input = inputs[slot];
                if (!input.Valid || input.ClientId != record.Client)
                {
                    continue;
                }

                double intensity = Type05DirectorRules.Intensity(input.RobotDistance, input.Engaged, input.Visible);
                record.Intensity = intensity;
                if (Type05DirectorRules.Contact(input.RobotDistance, input.Engaged, input.Visible))
                {
                    record.LastEncounter = now;
                }

                record.Pressure = Math.Clamp(
                    record.Pressure + dt * (intensity > 0.0 ? intensity : -Type05DirectorTuning.PressureDecay),
                    0.0,
                    Type05DirectorTuning.PressureMax);
                record.Heat = Math.Max(0.0, record.Heat - Type05DirectorTuning.HeatDecay * dt);

                if (record.Phase == Type05DirectorPhase.Build && intensity > Type05DirectorTuning.PressureIntensity)
                {
                    Enter(ref record, Type05DirectorPhase.Pressure, now);
                }

                if (record.Phase == Type05DirectorPhase.Pressure && record.Pressure <= 0.0
                    && now - record.PhaseAt > Type05DirectorTuning.PressureEndSeconds)
                {
                    Enter(ref record, Type05DirectorPhase.Build, now);
                }

                if (record.Phase == Type05DirectorPhase.Pressure
                    && (record.Pressure >= profile.Release
                        || (now - record.PhaseAt > profile.PressureSeconds && record.Pressure > Type05DirectorTuning.TimedReleasePressure)))
                {
                    Enter(ref record, Type05DirectorPhase.Release, now);
                    record.EnteredRelease = true;
                }

                if (record.Phase == Type05DirectorPhase.Release
                    && (input.RobotDistance > Type05DirectorTuning.ReleaseNearestMetres
                        || (now - record.PhaseAt > Type05DirectorTuning.ReleaseSeconds && intensity < Type05DirectorTuning.ReleaseCalmIntensity)))
                {
                    Enter(ref record, Type05DirectorPhase.Rest, now);
                    record.RestUntil = now + profile.RestMin + (profile.RestMax - profile.RestMin) * random.NextDouble();
                }

                if (record.Phase == Type05DirectorPhase.Rest && now >= record.RestUntil && record.Pressure < profile.RestCeiling)
                {
                    Enter(ref record, Type05DirectorPhase.Build, now);
                }
            }
        }

        private static void Enter(ref Record record, Type05DirectorPhase phase, double now)
        {
            record.Phase = phase;
            record.PhaseAt = now;
        }

        // ---------------------------------------------------------------- heat and anchor

        /// <summary>
        /// A noise the robot was offered from this player: heat by kind (gunfire 3, voice 0.1, other range / 25.4 x
        /// 0.25), capped at 30; an amount of at least 0.1 also marks the noise point, snapped to the 3.2512 m grid on
        /// X and Z. A slot without a record of that client ignores it.
        /// </summary>
        public void Noise(int slot, ulong clientId, Type05RangeKind kind, float rangeMetres, Type05Point point, double now)
        {
            if (!Has(slot) || _records[slot].Client != clientId || !Type05DirectorRules.Finite(point))
            {
                return;
            }

            double amount;
            switch (kind)
            {
                case Type05RangeKind.Gunfire:
                    amount = Type05DirectorTuning.HeatGunfire;
                    break;
                case Type05RangeKind.Voice:
                    amount = Type05DirectorTuning.HeatVoice;
                    break;
                default:
                    if (!float.IsFinite(rangeMetres))
                    {
                        return;
                    }

                    amount = Math.Max(0.0, rangeMetres / Type05DirectorTuning.HeatOtherRangeMetres * Type05DirectorTuning.HeatOtherScale);
                    break;
            }

            ref Record record = ref _records[slot];
            record.Heat = Math.Min(Type05DirectorTuning.HeatCap, record.Heat + amount);
            if (amount >= Type05DirectorTuning.HeatAnchorMinimum)
            {
                record.NoisePoint = new Type05Point(
                    Type05DirectorRules.Snap(point.X, Type05DirectorTuning.NoiseCellMetres),
                    point.Y,
                    Type05DirectorRules.Snap(point.Z, Type05DirectorTuning.NoiseCellMetres));
                record.NoiseAt = now;
            }
        }

        /// <summary>
        /// The slot's hint zone. The anchor is kept for 8 s, refreshed at once by a newer recent noise: the noise point
        /// when a noise is under 20 s old, else the player's feet on the 6.5024 m grid (Y kept). The radius is the base
        /// times escapes (when adaptive), reach, heat, quiet and pressure factors, floored at 4.064 m (6.096 m with a
        /// recent noise). False when the slot has no record.
        /// </summary>
        public bool Zone(int slot, Type05Point feet, double now, float baseRadius, int strength, bool adaptive, out Type05DirectorZone zone)
        {
            if (!Has(slot))
            {
                zone = default;
                return false;
            }

            Type05DirectorProfile profile = Type05DirectorTuning.Profile(strength);
            ref Record record = ref _records[slot];
            bool noisy = now - record.NoiseAt < Type05DirectorTuning.NoiseRecentSeconds;
            if (!record.HasAnchor || now >= record.AnchorRefreshAt || (noisy && record.AnchorNoiseAt != record.NoiseAt))
            {
                record.Anchor = noisy
                    ? record.NoisePoint
                    : new Type05Point(
                        Type05DirectorRules.Snap(feet.X, Type05DirectorTuning.PlayerCellMetres),
                        feet.Y,
                        Type05DirectorRules.Snap(feet.Z, Type05DirectorTuning.PlayerCellMetres));
                record.HasAnchor = true;
                record.AnchorRefreshAt = now + Type05DirectorTuning.AnchorRefreshSeconds;
                record.AnchorNoiseAt = noisy ? record.NoiseAt : double.NegativeInfinity;
            }

            double escape = adaptive ? 1.0 - Type05DirectorTuning.EscapeCut * Math.Min(Type05DirectorTuning.EscapeCap, _escapes) : 1.0;
            double heat = 1.0 - Type05DirectorTuning.RadiusHeatCut * Math.Min(record.Heat, Type05DirectorTuning.RadiusHeatCap) / Type05DirectorTuning.RadiusHeatCap;
            double quiet = now - record.LastEncounter > profile.QuietSeconds ? Type05DirectorTuning.RadiusQuietFactor : 1.0;
            double pressure = record.Phase == Type05DirectorPhase.Pressure ? Type05DirectorTuning.RadiusPressureFactor : 1.0;
            double floor = noisy ? Type05DirectorTuning.RadiusNoiseFloorMetres : Type05DirectorTuning.RadiusFloorMetres;
            double radius = Math.Max(floor, baseRadius * escape * profile.Reach * heat * quiet * pressure);
            zone = new Type05DirectorZone(record.Anchor, (float)radius, record.AnchorNoiseAt != double.NegativeInfinity);
            return true;
        }

        // ---------------------------------------------------------------- selection

        /// <summary>
        /// The slot to send the robot toward, or -1. A candidate has a record, is selectable, is not calm, is not
        /// zone-excluded and was not tried this tick; its score is min(120, seconds since its last hint) minus
        /// exposure x 60 when adaptive. The highest wins; a tie keeps the lowest slot.
        /// </summary>
        public int Select(double now, bool adaptive, bool[] selectable, bool[] tried)
        {
            int best = -1;
            double bestScore = double.NegativeInfinity;
            for (int slot = 0; slot < _records.Length; slot++)
            {
                ref Record record = ref _records[slot];
                if (!record.Used || !selectable[slot] || tried[slot] || Calm(slot) || record.ZoneFailureUntil > now)
                {
                    continue;
                }

                double score = Math.Min(120.0, now - record.LastHint) - (adaptive ? record.Exposure * 60.0 : 0.0);
                if (score > bestScore)
                {
                    best = slot;
                    bestScore = score;
                }
            }

            return best;
        }

        // ---------------------------------------------------------------- schedule

        /// <summary>The earliest time the next hint or revisit may be attempted.</summary>
        public double NextHint => _nextHint;

        /// <summary>The attempt rounds in a row that found no point.</summary>
        public int FailedAttempts => _failedAttempts;

        /// <summary>The director starts: the first attempt comes 3 s later.</summary>
        public void Start(double now) => _nextHint = now + Type05DirectorTuning.FirstAttemptSeconds;

        /// <summary>No selectable player: try again in 2 s.</summary>
        public void NoPlayer(double now) => _nextHint = now + Type05DirectorTuning.NoPlayerRetrySeconds;

        /// <summary>Zone failures in a row for the slot's record.</summary>
        public int ZoneFailures(int slot) => Has(slot) ? _records[slot].ZoneFailures : 0;

        /// <summary>The time the slot's zone failure stops excluding it.</summary>
        public double ZoneFailureUntil(int slot) => Has(slot) ? _records[slot].ZoneFailureUntil : 0.0;

        /// <summary>The slot's zone found no point: it is excluded for min(60, 5 x 2^n) s, n the failures so far.</summary>
        public void ZoneFailed(int slot, double now)
        {
            if (!Has(slot))
            {
                return;
            }

            ref Record record = ref _records[slot];
            record.ZoneFailures++;
            record.ZoneFailureUntil = now + Math.Min(
                Type05DirectorTuning.ZoneFailureMax,
                Type05DirectorTuning.ZoneFailureBase * Math.Pow(2.0, record.ZoneFailures));
        }

        /// <summary>Every attempt this round failed: the next round waits min(30, 2^n) s, n the rounds failed so far.</summary>
        public void AttemptsFailed(double now)
        {
            _failedAttempts++;
            _nextHint = now + Math.Min(Type05DirectorTuning.GlobalRetryMax, Math.Pow(2.0, _failedAttempts));
        }

        /// <summary>A point was found for the slot: failures reset, its zone failure clears, the next attempt waits the interval.</summary>
        public void Assigned(int slot, double now, float baseSeconds, int strength)
        {
            _failedAttempts = 0;
            if (Has(slot))
            {
                _records[slot].ZoneFailures = 0;
                _records[slot].ZoneFailureUntil = 0.0;
            }

            _nextHint = now + Type05DirectorRules.Interval(baseSeconds, strength, InPressure(slot));
        }

        /// <summary>A hint order began for the slot.</summary>
        public void HintBegun(int slot, double now)
        {
            if (Has(slot))
            {
                _records[slot].LastHint = now;
            }
        }

        /// <summary>A cold-trail revisit began: the next attempt waits min(6, base) s.</summary>
        public void RevisitBegun(double now, float baseSeconds) =>
            _nextHint = now + Math.Min(Type05DirectorTuning.RevisitDelayMax, baseSeconds);

        // ---------------------------------------------------------------- stimulus

        /// <summary>A real stimulus reached the robot.</summary>
        public void Stimulus(double now) => _lastStimulus = now;

        /// <summary>No real stimulus for 6 s (none yet is quiet).</summary>
        public bool Quiet(double now) => now - _lastStimulus >= Type05DirectorTuning.QuietSeconds;

        // ---------------------------------------------------------------- pursuit, exposure, escapes, relief

        /// <summary>Pursuit pressure, 0 to 1.</summary>
        public double PursuitPressure => _pursuitPressure;

        /// <summary>The time new hints wait for after a sustained pursuit; 0 for none.</summary>
        public double ReliefUntil => _reliefUntil;

        /// <summary>A relief is running.</summary>
        public bool Relieved(double now) => now < _reliefUntil;

        /// <summary>A relief waits for the robot to be free.</summary>
        public bool HasPendingRelief => _hasPending;

        /// <summary>The pursuit pressure the pending relief was set at.</summary>
        public double PendingRelief => _pending;

        /// <summary>The last pursuit tick set a pending relief.</summary>
        public bool PendingReliefBegun => _pendingBegun;

        /// <summary>The last pursuit tick started a relief (ReliefUntil).</summary>
        public bool ReliefBegun => _reliefBegun;

        /// <summary>The escape count, 0 to 5.</summary>
        public int Escapes => _escapes;

        /// <summary>
        /// The pursuit tick: exposure decays and the pursued record's rises, pursuit pressure follows, a pursuit that
        /// ends above 0.65 leaves a pending relief which starts once the robot is free, and an escape fades after 120 s.
        /// With enabled false all of it is off and cleared.
        /// </summary>
        public void Pursue(double now, bool enabled, in Type05DirectorPursuit pursuit, float reliefSeconds)
        {
            _pendingBegun = false;
            _reliefBegun = false;
            double dt = _pursuitTicked ? Math.Clamp(now - _pursuitLast, 0.0, Type05DirectorTuning.MaxElapsedSeconds) : 0.0;
            _pursuitTicked = true;
            _pursuitLast = now;

            if (!enabled)
            {
                _pursuitPressure = 0.0;
                _reliefUntil = 0.0;
                _hasPending = false;
                _pending = 0.0;
                _wasPursuing = false;
                return;
            }

            for (int slot = 0; slot < _records.Length; slot++)
            {
                if (_records[slot].Used)
                {
                    _records[slot].Exposure = Math.Max(0.0, _records[slot].Exposure - Type05DirectorTuning.ExposureDecay * dt);
                }
            }

            if (pursuit.Pursuing && Has(pursuit.Slot) && _records[pursuit.Slot].Client == pursuit.ClientId)
            {
                ref Record record = ref _records[pursuit.Slot];
                record.Exposure = Math.Min(
                    Type05DirectorTuning.PursuitCap,
                    record.Exposure + dt * (pursuit.Rate + Type05DirectorTuning.ExposureGainBase));
                record.ExposureSeconds += dt;
            }

            _pursuitPressure = Math.Clamp(
                _pursuitPressure + dt * (pursuit.Pursuing ? pursuit.Rate : -Type05DirectorTuning.PursuitDecay),
                0.0,
                Type05DirectorTuning.PursuitCap);

            if (_wasPursuing && !pursuit.Pursuing && _pursuitPressure > Type05DirectorTuning.PursuitReliefFloor)
            {
                _hasPending = true;
                _pending = _pursuitPressure;
                _pendingBegun = true;
            }

            if (pursuit.Available && !pursuit.Pursuing && !pursuit.InvestigatingReal && _hasPending)
            {
                _reliefUntil = now + reliefSeconds * _pending;
                _hasPending = false;
                _reliefBegun = true;
            }

            _wasPursuing = pursuit.Pursuing;

            if (now - _lastEscape > Type05DirectorTuning.EscapeDecaySeconds)
            {
                _escapes = Math.Max(0, _escapes - 1);
                _lastEscape = now;
            }
        }

        /// <summary>A hunt ended with an observed flight: one more escape, up to 5. Ignored when not enabled.</summary>
        public void Escaped(double now, bool enabled)
        {
            if (!enabled)
            {
                return;
            }

            _escapes = Math.Min(Type05DirectorTuning.EscapeCap, _escapes + 1);
            _lastEscape = now;
        }

        // ---------------------------------------------------------------- withdrawal

        /// <summary>Where the robot withdraws from.</summary>
        public Type05Point WithdrawalFrom => _withdrawFrom;

        /// <summary>When the withdrawal ends.</summary>
        public double WithdrawalUntil => _withdrawUntil;

        /// <summary>The robot withdraws from a point until a time.</summary>
        public void BeginWithdrawal(Type05Point from, double until)
        {
            _withdrawFrom = from;
            _withdrawUntil = until;
        }

        /// <summary>A withdrawal is running.</summary>
        public bool WithdrawalActive(double now) => now < _withdrawUntil;

        /// <summary>Ends the withdrawal.</summary>
        public void ClearWithdrawal() => _withdrawUntil = double.NegativeInfinity;
    }
}
