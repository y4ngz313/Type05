using System;

namespace Y4NGZType05
{
    /// <summary>
    /// The robot's temper, its record of who hurt it and how it recognises them, and what it learned of where a
    /// player escapes to, Unity-free. Every per-player record carries the holder's client id, so a new holder of a
    /// slot inherits nothing. Times are rule-clock seconds.
    /// </summary>
    internal sealed class Type05Personality
    {
        private sealed class Record
        {
            public bool Used;
            public ulong Client;
            public int Attacks;
            public double DamagedAt;
            public double LastSeen;
            public double CuedAt;
            public double EscapeAt;
            public double LearnedSample;
            public int HabitCount;
            public readonly int[] HabitKey = new int[Type05SearchTuning.HabitLimit];
            public readonly int[] HabitEscapes = new int[Type05SearchTuning.HabitLimit];
            public readonly float[] HabitX = new float[Type05SearchTuning.HabitLimit];
            public readonly float[] HabitZ = new float[Type05SearchTuning.HabitLimit];
            public readonly double[] HabitTime = new double[Type05SearchTuning.HabitLimit];

            public void Reset(ulong client)
            {
                Used = true;
                Client = client;
                Attacks = 0;
                DamagedAt = double.NegativeInfinity;
                LastSeen = double.NegativeInfinity;
                CuedAt = double.NegativeInfinity;
                EscapeAt = double.NegativeInfinity;
                LearnedSample = double.NegativeInfinity;
                HabitCount = 0;
            }

            public int HabitIndex(int key)
            {
                for (int i = 0; i < HabitCount; i++)
                {
                    if (HabitKey[i] == key)
                    {
                        return i;
                    }
                }

                return -1;
            }
        }

        private readonly Record[] _records = new Record[Type05SearchTuning.PlayerSlots];

        private int _recognisedSlot;
        private ulong _recognisedClient;
        private double _recognisedUntil;

        private int _historySlot;
        private ulong _historyClient;
        private int _historyCount;
        private readonly Type05Point[] _historyPoints = new Type05Point[Type05SearchTuning.HistoryPoints];
        private readonly double[] _historyTimes = new double[Type05SearchTuning.HistoryPoints];

        private readonly Type05Cover[] _covers = new Type05Cover[Type05SearchTuning.EscapeCoverLimit];
        private readonly Type05Point[] _corners = new Type05Point[4];
        private readonly float[] _cornerScores = new float[4];
        private readonly bool[] _cornerTaken = new bool[4];

        /// <summary>A personality with no records, habits or recognition.</summary>
        public Type05Personality()
        {
            for (int i = 0; i < _records.Length; i++)
            {
                _records[i] = new Record();
            }

            Clear();
        }

        /// <summary>The temper, 0 (calm) to 1 (the reactor at or under 15% of the maximum); 0 for a non-finite input or a maximum at or below zero.</summary>
        public static float Temper(float reactor, float maximum)
        {
            if (!float.IsFinite(reactor) || !float.IsFinite(maximum) || maximum <= 0f)
            {
                return 0f;
            }

            double ratio = (double)reactor / maximum;
            return (float)Math.Clamp((Type05SearchTuning.TemperStartRatio - ratio) / Type05SearchTuning.TemperSpan, 0.0, 1.0);
        }

        /// <summary>The listen after a lost hunt, cut by temper.</summary>
        public static float ListenSeconds(float seconds, float temper) =>
            seconds * (1f - Type05SearchTuning.ListenTemperCut * temper);

        /// <summary>The seconds between sense ticks: shorter with temper.</summary>
        public static double CadenceSeconds(float temper) =>
            Type05SearchTuning.CadenceSeconds - Type05SearchTuning.CadenceTemperCut * temper;

        /// <summary>The sighting threshold, lowered by temper.</summary>
        public static float SightThreshold(float threshold, float temper) =>
            threshold * (1f - Type05SearchTuning.ThresholdTemperCut * temper);

        /// <summary>The chase speed factor: the larger of the temper's and, for a recognised attacker, the recognition's; never their product.</summary>
        public static float ChaseFactor(float temper, bool recognised) =>
            MathF.Max(1f + Type05SearchTuning.ChaseTemperGain * temper, recognised ? Type05SearchTuning.RecognizedChaseFactor : 1f);

        /// <summary>The slot's holder is the target the recognition names and it has not run out.</summary>
        public bool Recognized(int slot, ulong clientId, double now) =>
            _recognisedSlot == slot && _recognisedClient == clientId && now < _recognisedUntil;

        /// <summary>The time recognition ends.</summary>
        public double RecognizedUntil => _recognisedUntil;

        /// <summary>The slot's sight history belongs to this slot, or -1.</summary>
        public int HistorySlot => _historySlot;

        /// <summary>How many samples the sight history holds.</summary>
        public int HistoryCount => _historyCount;

        /// <summary>The escape habits the holder has at the prop with this key: its count of escapes, 0 when none.</summary>
        public int HabitEscapes(int slot, ulong clientId, int coverKey)
        {
            Record record = Find(slot, clientId);
            if (record == null)
            {
                return 0;
            }

            int index = record.HabitIndex(coverKey);
            return index < 0 ? 0 : record.HabitEscapes[index];
        }

        /// <summary>
        /// Counts a positive incoming hit from the holder of a slot: attacks plus one, capped, and the time it
        /// happened. A record of another holder is replaced. Returns the holder's attacks; 0 for a slot out of range.
        /// </summary>
        public int Impact(int slot, ulong clientId, double now)
        {
            if ((uint)slot >= (uint)_records.Length)
            {
                return 0;
            }

            Record record = _records[slot];
            if (!record.Used || record.Client != clientId)
            {
                record.Reset(clientId);
            }

            record.Attacks = Math.Min(Type05SearchTuning.AttackCap, record.Attacks + 1);
            record.DamagedAt = now;
            return record.Attacks;
        }

        /// <summary>0.85 for a holder who hurt the robot less than 300 s ago, else 1; a record of another holder counts as absent.</summary>
        public float SelectionFactor(int slot, ulong clientId, double now)
        {
            return Recent(Find(slot, clientId), now) ? Type05SearchTuning.AttackerSelectionFactor : 1f;
        }

        /// <summary>
        /// An actual sighting of the holder of a slot. For a recent attacker it holds recognition of that slot and
        /// holder until now + 8 s and returns true; cue is true when the holder was last seen over 5 s ago and the
        /// last cue was over 25 s ago. A valid holder's last-seen time always updates, before its first attack too
        /// (a record of another holder is replaced), so its first hit keeps it.
        /// </summary>
        public bool Sighted(int slot, ulong clientId, double now, out bool cue)
        {
            cue = false;
            if ((uint)slot >= (uint)_records.Length)
            {
                return false;
            }

            Record record = _records[slot];
            if (!record.Used || record.Client != clientId)
            {
                record.Reset(clientId);
            }

            double sinceSeen = now - record.LastSeen;
            double sinceCue = now - record.CuedAt;
            record.LastSeen = now;
            if (!Recent(record, now))
            {
                return false;
            }

            cue = sinceSeen > Type05SearchTuning.CueUnseenSeconds && sinceCue > Type05SearchTuning.CueRepeatSeconds;
            if (cue)
            {
                record.CuedAt = now;
            }

            _recognisedSlot = slot;
            _recognisedClient = clientId;
            _recognisedUntil = now + Type05SearchTuning.RecognitionSeconds;
            return true;
        }

        /// <summary>The chase ended or its target changed: recognition ends.</summary>
        public void EndRecognition()
        {
            _recognisedSlot = Type05State.NoTarget;
            _recognisedClient = 0UL;
            _recognisedUntil = double.NegativeInfinity;
        }

        /// <summary>A reboot: the running recognition ends; attacker records and habits stay.</summary>
        public void ClearAction() => EndRecognition();

        /// <summary>The slot's holder changed or left: its record, recognition and sight history go.</summary>
        public void Forget(int slot)
        {
            if ((uint)slot < (uint)_records.Length)
            {
                _records[slot].Used = false;
                _records[slot].Attacks = 0;
                _records[slot].HabitCount = 0;
            }

            if (_recognisedSlot == slot)
            {
                EndRecognition();
            }

            if (_historySlot == slot)
            {
                ClearHistory();
            }
        }

        /// <summary>Everything goes: records, habits, recognition and history.</summary>
        public void Clear()
        {
            for (int i = 0; i < _records.Length; i++)
            {
                _records[i].Used = false;
                _records[i].Attacks = 0;
                _records[i].HabitCount = 0;
            }

            EndRecognition();
            ClearHistory();
        }

        /// <summary>
        /// Adds a sight of the holder of a slot at feet to the sight history: one sample per 0.25 s, the newest 8; a
        /// gap over 3 s clears it, and a new target replaces it.
        /// </summary>
        public void Watch(int slot, ulong clientId, Type05Point feet, double now)
        {
            if ((uint)slot >= (uint)_records.Length)
            {
                return;
            }

            if (_historySlot != slot || _historyClient != clientId)
            {
                ClearHistory();
                _historySlot = slot;
                _historyClient = clientId;
            }
            else if (_historyCount > 0 && now - _historyTimes[_historyCount - 1] > Type05SearchTuning.HistoryGapSeconds)
            {
                _historyCount = 0;
            }

            if (_historyCount > 0 && now - _historyTimes[_historyCount - 1] < Type05SearchTuning.HistoryIntervalSeconds)
            {
                return;
            }

            if (_historyCount == Type05SearchTuning.HistoryPoints)
            {
                for (int i = 1; i < _historyCount; i++)
                {
                    _historyPoints[i - 1] = _historyPoints[i];
                    _historyTimes[i - 1] = _historyTimes[i];
                }

                _historyCount--;
            }

            _historyPoints[_historyCount] = feet;
            _historyTimes[_historyCount] = now;
            _historyCount++;
        }

        /// <summary>
        /// A lost hunt: when the sight history shows an escape (two samples at least 0.635 m apart on the flat, the
        /// newest at most 3 s old and newer than the last learned one, 1.5 s after the last escape), the nearest solid
        /// prop within 2.54 m of the newest sample gets one more escape in the holder's habits, with the flat
        /// direction the player moved. True when a habit was recorded.
        /// </summary>
        public bool LearnEscape(IType05SearchWorld world, double now)
        {
            if (_historySlot < 0 || _historyCount < 2)
            {
                return false;
            }

            Type05Point first = _historyPoints[0];
            Type05Point last = _historyPoints[_historyCount - 1];
            double lastTime = _historyTimes[_historyCount - 1];
            float moved = Type05Point.PlanarDistance(first, last);
            if (moved < Type05SearchTuning.EscapeMinMetres || now - lastTime > Type05SearchTuning.EscapeMaxAgeSeconds)
            {
                return false;
            }

            Record record = Find(_historySlot, _historyClient);
            if (record == null)
            {
                record = _records[_historySlot];
                record.Reset(_historyClient);
            }

            if (now - record.EscapeAt < Type05SearchTuning.EscapeGapSeconds || lastTime <= record.LearnedSample)
            {
                return false;
            }

            record.EscapeAt = now;
            record.LearnedSample = lastTime;

            int count = Math.Min(world.Covers(last, Type05SearchTuning.EscapeCoverRadius, _covers), _covers.Length);
            int best = -1;
            float bestDistance = Type05SearchTuning.EscapeCoverReach;
            for (int i = 0; i < count; i++)
            {
                if (!Type05SearchPlan.IsCoverProp(_covers[i]))
                {
                    continue;
                }

                float distance = BoundsDistance(_covers[i], last);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = i;
                }
            }

            if (best < 0)
            {
                return false;
            }

            float dx = (last.X - first.X) / moved;
            float dz = (last.Z - first.Z) / moved;
            int key = _covers[best].Key;
            int habit = record.HabitIndex(key);
            if (habit < 0)
            {
                if (record.HabitCount == Type05SearchTuning.HabitLimit)
                {
                    int oldest = 0;
                    for (int i = 1; i < record.HabitCount; i++)
                    {
                        if (record.HabitTime[i] < record.HabitTime[oldest])
                        {
                            oldest = i;
                        }
                    }

                    habit = oldest;
                }
                else
                {
                    habit = record.HabitCount++;
                }

                record.HabitKey[habit] = key;
                record.HabitEscapes[habit] = 0;
            }

            record.HabitEscapes[habit] = Math.Min(Type05SearchTuning.HabitEscapeCap, record.HabitEscapes[habit] + 1);
            record.HabitX[habit] = dx;
            record.HabitZ[habit] = dz;
            record.HabitTime[habit] = now;
            return true;
        }

        /// <summary>
        /// Writes at most two flank leads for the sight history's holder: the nearest prop within 7.62 m of origin
        /// where the holder escaped at least twice less than 300 s ago, at its best corners at the origin's height, padded
        /// HullHalfWidth plus PropPad past its bounds, each focused on the prop. Returns how many it wrote.
        /// </summary>
        public int Flanks(IType05SearchWorld world, Type05Point origin, Type05Point robot, double now, Type05Lead[] into)
        {
            if (_historySlot < 0)
            {
                return 0;
            }

            Record record = Find(_historySlot, _historyClient);
            if (record == null || record.HabitCount == 0)
            {
                return 0;
            }

            int count = Math.Min(world.Covers(origin, Type05SearchTuning.FlankRadius, _covers), _covers.Length);
            int prop = -1;
            int habit = -1;
            for (int i = 0; i < count; i++)
            {
                Type05Cover cover = _covers[i];
                if (!Type05SearchPlan.IsCoverProp(cover) || Type05Point.Distance(origin, cover.Centre) >= Type05SearchTuning.FlankRadius)
                {
                    continue;
                }

                int index = record.HabitIndex(cover.Key);
                if (index >= 0 && record.HabitEscapes[index] >= Type05SearchTuning.FlankMinEscapes
                    && now - record.HabitTime[index] < Type05SearchTuning.FlankHabitSeconds)
                {
                    prop = i;
                    habit = index;
                    break;
                }
            }

            if (prop < 0)
            {
                return 0;
            }

            Type05Cover chosen = _covers[prop];
            float padX = chosen.HalfX + Type05SearchTuning.HullHalfWidth + Type05SearchTuning.PropPad;
            float padZ = chosen.HalfZ + Type05SearchTuning.HullHalfWidth + Type05SearchTuning.PropPad;
            float approachX = chosen.Centre.X - robot.X;
            float approachZ = chosen.Centre.Z - robot.Z;
            float approachLength = MathF.Sqrt(approachX * approachX + approachZ * approachZ);
            if (approachLength > 0f)
            {
                approachX /= approachLength;
                approachZ /= approachLength;
            }

            int corner = 0;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    float offsetX = sx * padX;
                    float offsetZ = sz * padZ;
                    float length = MathF.Sqrt(offsetX * offsetX + offsetZ * offsetZ);
                    float cornerX = length > 0f ? offsetX / length : 0f;
                    float cornerZ = length > 0f ? offsetZ / length : 0f;
                    _corners[corner] = new Type05Point(chosen.Centre.X + offsetX, origin.Y, chosen.Centre.Z + offsetZ);
                    _cornerScores[corner] = cornerX * record.HabitX[habit] + cornerZ * record.HabitZ[habit]
                        - Type05SearchTuning.FlankApproachWeight * (cornerX * approachX + cornerZ * approachZ);
                    _cornerTaken[corner] = false;
                    corner++;
                }
            }

            int written = 0;
            int wanted = Math.Min(Type05SearchTuning.FlankLeads, into.Length);
            Type05Point focus = new Type05Point(chosen.Centre.X, origin.Y + Type05SearchTuning.PropFocusHeight, chosen.Centre.Z);
            while (written < wanted)
            {
                int best = -1;
                for (int i = 0; i < _corners.Length; i++)
                {
                    if (!_cornerTaken[i] && (best < 0 || _cornerScores[i] > _cornerScores[best]))
                    {
                        best = i;
                    }
                }

                _cornerTaken[best] = true;
                into[written++] = new Type05Lead
                {
                    Kind = Type05LeadKind.Flank,
                    Point = _corners[best],
                    HasFocus = true,
                    Focus = focus,
                };
            }

            return written;
        }

        private Record Find(int slot, ulong clientId)
        {
            if ((uint)slot >= (uint)_records.Length)
            {
                return null;
            }

            Record record = _records[slot];
            return record.Used && record.Client == clientId ? record : null;
        }

        private static bool Recent(Record record, double now) =>
            record != null && record.Attacks > 0 && now - record.DamagedAt < Type05SearchTuning.AttackerSeconds;

        private void ClearHistory()
        {
            _historySlot = Type05State.NoTarget;
            _historyClient = 0UL;
            _historyCount = 0;
        }

        // The distance from a point to the prop's bounds; 0 inside them.
        private static float BoundsDistance(Type05Cover cover, Type05Point point)
        {
            float dx = MathF.Max(0f, MathF.Abs(point.X - cover.Centre.X) - cover.HalfX);
            float dy = MathF.Max(0f, MathF.Abs(point.Y - cover.Centre.Y) - cover.HalfY);
            float dz = MathF.Max(0f, MathF.Abs(point.Z - cover.Centre.Z) - cover.HalfZ);
            return MathF.Sqrt(dx * dx + dy * dy + dz * dz);
        }
    }
}
