using System;

namespace Y4NGZType05
{
    /// <summary>How sure a piece of evidence is: a sighting or a verified sighting, or a sound.</summary>
    internal enum Type05Certainty : byte
    {
        Sight,
        Verify,
        Sound,
    }

    /// <summary>
    /// What a robot's searches remember, Unity-free: evidence per area, failed approaches and the samples it saw,
    /// remembered hiding areas and the hiding kinds each player prefers, the areas the adjacent fallback visited and
    /// the last observed sighting. Areas are the world's area ids; times are rule-clock seconds. The caller decides
    /// what counts: only an actual sighting or verify teaches hiding, never a sound or a hidden player's momentum.
    /// </summary>
    internal sealed class Type05SearchMemory
    {
        private struct Entry
        {
            public int Area;
            public double Updated;
            public double Evidence;
            public float Strength;
            public double Inspected;
            public double FailedUntil;
            public int SampleCount;
        }

        private const int SampleSlots = Type05SearchTuning.SampleLimit + 1;

        private readonly Entry[] _entries = new Entry[Type05SearchTuning.EvidenceLimit];
        private int _entryCount;
        private readonly Type05Point[] _samplePoints = new Type05Point[Type05SearchTuning.EvidenceLimit * SampleSlots];
        private readonly double[] _sampleTimes = new double[Type05SearchTuning.EvidenceLimit * SampleSlots];

        private readonly int[] _hideArea = new int[Type05SearchTuning.HidingAreaLimit];
        private readonly Type05Point[] _hidePoint = new Type05Point[Type05SearchTuning.HidingAreaLimit];
        private readonly double[] _hideTime = new double[Type05SearchTuning.HidingAreaLimit];
        private readonly float[] _hideVisits = new float[Type05SearchTuning.HidingAreaLimit];
        private readonly bool[] _hideTaken = new bool[Type05SearchTuning.HidingAreaLimit];
        private int _hideCount;

        private const int KindClients = Type05SearchTuning.PlayerSlots;
        private const int KindsLearned = 3;
        private readonly ulong[] _kindClient = new ulong[KindClients];
        private readonly double[] _kindGate = new double[KindClients];
        private readonly float[] _kindValue = new float[KindClients * KindsLearned];
        private readonly double[] _kindAt = new double[KindClients * KindsLearned];
        private int _kindCount;

        private readonly int[] _visitedArea = new int[Type05SearchTuning.VisitedLimit];
        private readonly double[] _visitedAt = new double[Type05SearchTuning.VisitedLimit];
        private int _visitedCount;

        private bool _hasObservation;
        private int _observedSlot;
        private ulong _observedClient;

        /// <summary>An empty memory.</summary>
        public Type05SearchMemory()
        {
            Clear();
        }

        /// <summary>The robot has observed a sighting.</summary>
        public bool HasObservation => _hasObservation;

        /// <summary>Where the last observed sighting stood.</summary>
        public Type05Point ObservationPoint { get; private set; }

        /// <summary>The time of the last observed sighting.</summary>
        public double ObservationTime { get; private set; }

        /// <summary>The player slot of the last observed sighting; Type05State.NoTarget before one.</summary>
        public int ObservedSlot => _observedSlot;

        /// <summary>The actual client id of the last observed sighting's holder; 0 before one.</summary>
        public ulong ObservedClient => _observedClient;

        /// <summary>
        /// The last observed sighting carries a velocity: it followed an actual sighting of the same holder under
        /// ObservationSeconds earlier. Without one the velocity reads zero, which never means standing still.
        /// </summary>
        public bool HasObservationVelocity { get; private set; }

        /// <summary>The flat X velocity of the last observed sighting, metres per second, capped; 0 without HasObservationVelocity.</summary>
        public float ObservationVelocityX { get; private set; }

        /// <summary>The flat Z velocity of the last observed sighting; 0 without HasObservationVelocity.</summary>
        public float ObservationVelocityZ { get; private set; }

        /// <summary>The flat speed of the last observed sighting; 0 without HasObservationVelocity.</summary>
        public float ObservationSpeed => MathF.Sqrt(ObservationVelocityX * ObservationVelocityX + ObservationVelocityZ * ObservationVelocityZ);

        /// <summary>How many areas hold evidence.</summary>
        public int EvidenceCount => _entryCount;

        /// <summary>How many hiding areas are remembered.</summary>
        public int HidingCount => _hideCount;

        /// <summary>How many seen samples an area holds; 0 for an area without evidence.</summary>
        public int SampleCount(int area)
        {
            int index = Find(area);
            return index < 0 ? 0 : _entries[index].SampleCount;
        }

        /// <summary>The evidence strength of a certainty: 1 for a sight or verify; for a sound clamp(0.35 + 0.3 loudness, 0.35, 0.95) with extra noises on, else 0.65.</summary>
        public static float EvidenceStrength(Type05Certainty certainty, float loudness, bool extraNoises)
        {
            if (certainty != Type05Certainty.Sound)
            {
                return 1f;
            }

            if (!extraNoises)
            {
                return Type05SearchTuning.SoundStrengthFlat;
            }

            float heard = float.IsFinite(loudness) ? loudness : 1f;
            return Math.Clamp(
                Type05SearchTuning.SoundStrengthBase + Type05SearchTuning.SoundStrengthPerLoudness * heard,
                Type05SearchTuning.SoundStrengthMin,
                Type05SearchTuning.SoundStrengthMax);
        }

        /// <summary>Everything goes: evidence, samples, hiding, preferences, visits and the observation.</summary>
        public void Clear()
        {
            _entryCount = 0;
            _hideCount = 0;
            _kindCount = 0;
            _visitedCount = 0;
            _hasObservation = false;
            _observedSlot = Type05State.NoTarget;
            _observedClient = 0UL;
            ObservationPoint = default;
            ObservationTime = double.NegativeInfinity;
            HasObservationVelocity = false;
            ObservationVelocityX = 0f;
            ObservationVelocityZ = 0f;
        }

        /// <summary>A search begins: the areas the adjacent fallback visited are forgotten.</summary>
        public void ClearVisited()
        {
            _visitedCount = 0;
        }

        /// <summary>
        /// Records evidence at the area nearest a point (within 3.048 m on the same floor): its time, strength and
        /// certainty. A point with no area records nothing.
        /// </summary>
        public void Observe(IType05SearchWorld world, Type05Point point, Type05Certainty certainty, float loudness, bool extraNoises, double now)
        {
            int area = AreaOf(world, point);
            if (area < 0)
            {
                return;
            }

            int index = Touch(area, now);
            _entries[index].Evidence = now;
            _entries[index].Strength = EvidenceStrength(certainty, loudness, extraNoises);
        }

        /// <summary>The evidence of an area at now: strength * exp(-age / 45); 0 for an area without evidence.</summary>
        public float Evidence(int area, double now)
        {
            int index = Find(area);
            if (index < 0 || double.IsNegativeInfinity(_entries[index].Evidence))
            {
                return 0f;
            }

            double age = Math.Max(0.0, now - _entries[index].Evidence);
            return (float)(_entries[index].Strength * Math.Exp(-age / Type05SearchTuning.EvidenceDecaySeconds));
        }

        /// <summary>A failed approach to the area nearest a point (not an interrupted one): it costs 4 until now + 8 s.</summary>
        public void Failed(IType05SearchWorld world, Type05Point point, double now)
        {
            int area = AreaOf(world, point);
            if (area >= 0)
            {
                Failed(area, now);
            }
        }

        /// <summary>A failed approach to an area: it costs 4 until now + 8 s.</summary>
        public void Failed(int area, double now)
        {
            int index = Touch(area, now);
            _entries[index].FailedUntil = now + Type05SearchTuning.FailedSeconds;
        }

        /// <summary>
        /// A sample the robot saw from a lead's area: stored in that area (clearing its failure) and in the sample's
        /// own area, with the area marked inspected. An area of -1 is skipped.
        /// </summary>
        public void RecordSeen(int originArea, int sampleArea, Type05Point sample, double now)
        {
            if (originArea >= 0)
            {
                int index = Touch(originArea, now);
                AddSample(index, sample, now);
                _entries[index].FailedUntil = double.NegativeInfinity;
            }

            if (sampleArea >= 0 && sampleArea != originArea)
            {
                AddSample(Touch(sampleArea, now), sample, now);
            }
        }

        /// <summary>
        /// What visiting a point costs: 4 while its area's failure stands (strictly before failedUntil), plus the
        /// largest seen sample within 1.143 m of it, 3 * (1 - age / 45), unless evidence newer than the inspection
        /// exists.
        /// </summary>
        public float Penalty(int area, Type05Point point, double now)
        {
            int index = Find(area);
            if (index < 0)
            {
                return 0f;
            }

            float penalty = now < _entries[index].FailedUntil ? Type05SearchTuning.FailedPenalty : 0f;
            if (!double.IsNegativeInfinity(_entries[index].Inspected) && _entries[index].Evidence <= _entries[index].Inspected)
            {
                float worst = 0f;
                int start = index * SampleSlots;
                for (int i = 0; i < _entries[index].SampleCount; i++)
                {
                    if (Type05Point.Distance(point, _samplePoints[start + i]) >= Type05SearchTuning.SampleRadius)
                    {
                        continue;
                    }

                    double fade = 1.0 - (now - _sampleTimes[start + i]) / Type05SearchTuning.SampleFadeSeconds;
                    worst = MathF.Max(worst, Type05SearchTuning.SamplePenalty * (float)Math.Max(0.0, fade));
                }

                penalty += worst;
            }

            return penalty;
        }

        /// <summary>
        /// Takes in an actual sighting or verify of the holder of a slot: the observed sighting, whose velocity is the
        /// flat move from the last actual sighting of the same holder under a second ago, capped at 15.24 m/s (a first
        /// sighting, another holder's or one a second or more later has none), and, with hiding memory on and the
        /// player crouching or measured slower than 0.635 m/s, the hiding area and the holder's hiding kind.
        /// </summary>
        public void Sighted(IType05SearchWorld world, int slot, ulong clientId, Type05Point feet, bool crouching, bool hidingMemory,
            double now)
        {
            if (!Type05SightObservation.Finite(feet))
            {
                return;
            }

            bool measured = false;
            float vx = 0f;
            float vz = 0f;
            if (_hasObservation && _observedSlot == slot && _observedClient == clientId)
            {
                double dt = now - ObservationTime;
                if (dt > 0.0 && dt < Type05HuntTuning.ObservationSeconds)
                {
                    measured = true;
                    vx = (float)((feet.X - ObservationPoint.X) / dt);
                    vz = (float)((feet.Z - ObservationPoint.Z) / dt);
                }
            }

            float speed = MathF.Sqrt(vx * vx + vz * vz);
            float cap = Type05BodyTuning.Metres(Type05HuntTuning.ObservationMaxSpeedUnits);
            if (speed > cap)
            {
                vx *= cap / speed;
                vz *= cap / speed;
            }

            _hasObservation = true;
            _observedSlot = slot;
            _observedClient = clientId;
            ObservationPoint = feet;
            ObservationTime = now;
            HasObservationVelocity = measured;
            ObservationVelocityX = vx;
            ObservationVelocityZ = vz;

            if (hidingMemory && (crouching || (measured && ObservationSpeed < Type05SearchTuning.HidingSlowSpeed)))
            {
                RecordHiding(world, feet, now);
                LearnKind(world, clientId, feet, now);
            }
        }

        /// <summary>The holder's liking for a hiding kind at now: the learned value fading linearly to 0 over 600 s; 0 for Open or an unknown holder.</summary>
        public float Preference(ulong clientId, Type05HideKind kind, double now)
        {
            int client = FindClient(clientId);
            if (client < 0 || kind == Type05HideKind.Open)
            {
                return 0f;
            }

            int slot = client * KindsLearned + (int)kind - 1;
            double fade = 1.0 - (now - _kindAt[slot]) / Type05SearchTuning.KindFadeSeconds;
            return _kindValue[slot] * (float)Math.Max(0.0, fade);
        }

        /// <summary>
        /// Writes at most limit remembered hiding points into into, most visited first and the earlier remembered on a
        /// tie, those under 300 s old and within 11.43 m of origin; returns how many.
        /// </summary>
        public int RememberedHiding(Type05Point origin, double now, int limit, Type05Point[] into)
        {
            int wanted = Math.Min(limit, into.Length);
            for (int i = 0; i < _hideCount; i++)
            {
                _hideTaken[i] = false;
            }

            int written = 0;
            while (written < wanted)
            {
                int best = -1;
                for (int i = 0; i < _hideCount; i++)
                {
                    if (_hideTaken[i] || now - _hideTime[i] >= Type05SearchTuning.HidingAreaSeconds
                        || Type05Point.Distance(origin, _hidePoint[i]) >= Type05SearchTuning.HidingAreaReach)
                    {
                        continue;
                    }

                    if (best < 0 || _hideVisits[i] > _hideVisits[best])
                    {
                        best = i;
                    }
                }

                if (best < 0)
                {
                    break;
                }

                _hideTaken[best] = true;
                into[written++] = _hidePoint[best];
            }

            return written;
        }

        /// <summary>Marks an area visited by the adjacent fallback at now.</summary>
        public void Visit(int area, double now)
        {
            for (int i = 0; i < _visitedCount; i++)
            {
                if (_visitedArea[i] == area)
                {
                    _visitedAt[i] = now;
                    return;
                }
            }

            int index = _visitedCount;
            if (index == _visitedArea.Length)
            {
                index = 0;
                for (int i = 1; i < _visitedCount; i++)
                {
                    if (_visitedAt[i] < _visitedAt[index])
                    {
                        index = i;
                    }
                }
            }
            else
            {
                _visitedCount++;
            }

            _visitedArea[index] = area;
            _visitedAt[index] = now;
        }

        /// <summary>When the fallback visited an area this search; negative infinity when it has not.</summary>
        public double VisitedAt(int area)
        {
            for (int i = 0; i < _visitedCount; i++)
            {
                if (_visitedArea[i] == area)
                {
                    return _visitedAt[i];
                }
            }

            return double.NegativeInfinity;
        }

        private static int AreaOf(IType05SearchWorld world, Type05Point point) =>
            world.NearestArea(point, Type05SearchTuning.AreaRadius, Type05SearchTuning.AreaRise);

        private int Find(int area)
        {
            for (int i = 0; i < _entryCount; i++)
            {
                if (_entries[i].Area == area)
                {
                    return i;
                }
            }

            return -1;
        }

        // The area's entry, created when absent (the least recently updated one goes when full), marked updated.
        private int Touch(int area, double now)
        {
            int index = Find(area);
            if (index < 0)
            {
                if (_entryCount < _entries.Length)
                {
                    index = _entryCount++;
                }
                else
                {
                    index = 0;
                    for (int i = 1; i < _entryCount; i++)
                    {
                        if (_entries[i].Updated < _entries[index].Updated)
                        {
                            index = i;
                        }
                    }
                }

                _entries[index] = new Entry
                {
                    Area = area,
                    Evidence = double.NegativeInfinity,
                    Inspected = double.NegativeInfinity,
                    FailedUntil = double.NegativeInfinity,
                };
            }

            _entries[index].Updated = now;
            return index;
        }

        private void AddSample(int index, Type05Point sample, double now)
        {
            int start = index * SampleSlots;
            int kept = 0;
            for (int i = 0; i < _entries[index].SampleCount; i++)
            {
                if (now - _sampleTimes[start + i] > Type05SearchTuning.SampleKeepSeconds)
                {
                    continue;
                }

                _samplePoints[start + kept] = _samplePoints[start + i];
                _sampleTimes[start + kept] = _sampleTimes[start + i];
                kept++;
            }

            if (kept > Type05SearchTuning.SampleLimit)
            {
                kept = 0;
            }

            _samplePoints[start + kept] = sample;
            _sampleTimes[start + kept] = now;
            _entries[index].SampleCount = kept + 1;
            _entries[index].Inspected = now;
        }

        private void RecordHiding(IType05SearchWorld world, Type05Point feet, double now)
        {
            int area = world.NearestArea(feet, Type05SearchTuning.HidingAreaRadius, Type05SearchTuning.AreaRise);
            if (area < 0)
            {
                return;
            }

            int index = -1;
            for (int i = 0; i < _hideCount; i++)
            {
                if (_hideArea[i] == area)
                {
                    index = i;
                    break;
                }
            }

            if (index < 0)
            {
                if (_hideCount < _hideArea.Length)
                {
                    index = _hideCount++;
                }
                else
                {
                    index = 0;
                    for (int i = 1; i < _hideCount; i++)
                    {
                        if (_hideTime[i] < _hideTime[index])
                        {
                            index = i;
                        }
                    }
                }

                _hideArea[index] = area;
                _hideVisits[index] = 0f;
            }

            _hidePoint[index] = feet;
            _hideTime[index] = now;
            _hideVisits[index] = MathF.Min(Type05SearchTuning.HidingVisitCap, _hideVisits[index] + Type05SearchTuning.HidingVisitStep);
        }

        private int FindClient(ulong clientId)
        {
            for (int i = 0; i < _kindCount; i++)
            {
                if (_kindClient[i] == clientId)
                {
                    return i;
                }
            }

            return -1;
        }

        // The gate is the holder's: it closes for KindGateSeconds after each try, a non-open result or not.
        private void LearnKind(IType05SearchWorld world, ulong clientId, Type05Point feet, double now)
        {
            int client = FindClient(clientId);
            if (client >= 0 && now < _kindGate[client])
            {
                return;
            }

            if (client < 0)
            {
                if (_kindCount < KindClients)
                {
                    client = _kindCount++;
                }
                else
                {
                    client = 0;
                    for (int i = 1; i < _kindCount; i++)
                    {
                        if (_kindGate[i] < _kindGate[client])
                        {
                            client = i;
                        }
                    }
                }

                _kindClient[client] = clientId;
                for (int i = 0; i < KindsLearned; i++)
                {
                    _kindValue[client * KindsLearned + i] = 0f;
                }
            }

            _kindGate[client] = now + Type05SearchTuning.KindGateSeconds;
            Type05HideKind kind = Type05SearchPlan.ClassifyAt(world, feet);
            if (kind != Type05HideKind.Open)
            {
                float faded = Preference(clientId, kind, now);
                int slot = client * KindsLearned + (int)kind - 1;
                _kindValue[slot] = MathF.Min(Type05SearchTuning.KindCap, faded + Type05SearchTuning.KindStep);
                _kindAt[slot] = now;
            }
        }
    }
}
