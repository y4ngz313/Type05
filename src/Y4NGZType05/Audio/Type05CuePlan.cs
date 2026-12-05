using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>One sound a played cue starts: the compiled path it follows, its file, and its delay (s), volume and pitch.</summary>
    internal struct Type05CueLeafChoice
    {
        public ushort Path;
        public ushort File;
        public float Delay;
        public float Volume;
        public float Pitch;
    }

    /// <summary>
    /// The compiled cue and event tables: every cue's graph expanded into leaf paths with their distance filters and
    /// envelopes, the sound files, and each clip's sound events. Immutable once compiled.
    /// </summary>
    internal sealed class Type05CueCatalogue
    {
        public const string FootstepCueName = "Type5_TestFootstep";

        private const string AudioFolder = "Assets/Y4NGZ/Type05/Source/Audio/";
        private const int MaxDepth = 32;
        private static readonly Type05ClipSoundEvent[] NoEvents = new Type05ClipSoundEvent[0];

        private struct EnvelopeStage
        {
            public float Start;
            public Type05Curve Volume;
            public Type05Curve Pitch;
        }

        // One occurrence of a raw node in the expanded cue tree; a null child is silence.
        private sealed class Occurrence
        {
            public Type05RawNode Node;
            public Occurrence[] Children;
            public int Path = -1;
            public int RandomIndex = -1;
            public int MaxLeaves;
        }

        private sealed class PathModel
        {
            public ushort File;
            public Type05CrossFade[] Filters;
            public EnvelopeStage[] Stages;
        }

        private sealed class CueModel
        {
            public string Name;
            public double Volume;
            public float MaxMetres;
            public float[] Row;
            public double Gap;
            public Occurrence Root;
            public Type05RawNode[] RandomNodes;
            public PathModel[] Paths;
        }

        private sealed class CueBuild
        {
            public Type05RawCue Raw;
            public Dictionary<int, int> RandomIndexById;
            public HashSet<int> OnStack = new HashSet<int>();
            public List<Type05CrossFade> Filters = new List<Type05CrossFade>();
            public List<EnvelopeStage> Stages = new List<EnvelopeStage>();
            public List<PathModel> Paths = new List<PathModel>();
        }

        private readonly CueModel[] _cues;
        private readonly Dictionary<string, int> _cueIndex = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly float[] _stopsMetres;
        private readonly List<string> _fileNames = new List<string>();
        private readonly List<string> _fileAssets = new List<string>();
        private readonly List<float> _fileDurations = new List<float>();
        private readonly List<bool> _fileVictimVoice = new List<bool>();
        private readonly Dictionary<string, int> _fileIndex = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Type05ClipSoundEvent[]> _eventsByName = new Dictionary<string, Type05ClipSoundEvent[]>(StringComparer.Ordinal);
        private readonly Type05ClipSoundEvent[][] _eventsByClip = new Type05ClipSoundEvent[Type05ClipPlan.ClipCount][];

        private Type05CueCatalogue(Type05RawTables raw, uint checksum)
        {
            Checksum = checksum;
            _stopsMetres = new float[raw.DistanceStops.Length];
            for (int i = 0; i < _stopsMetres.Length; i++)
            {
                _stopsMetres[i] = Type05AudioRules.UnitsToMetres(raw.DistanceStops[i]);
            }

            _cues = new CueModel[raw.Cues.Count];
            for (int i = 0; i < _cues.Length; i++)
            {
                if (_cueIndex.ContainsKey(raw.Cues[i].Name))
                {
                    throw new Type05CueDataException($"cue '{raw.Cues[i].Name}' appears twice.");
                }

                _cueIndex.Add(raw.Cues[i].Name, i);
                _cues[i] = BuildCue(raw.Cues[i]);
            }

            FootstepCue = _cueIndex.TryGetValue(FootstepCueName, out int footstep) ? footstep : -1;
            foreach (KeyValuePair<string, List<Type05RawSoundEvent>> clip in raw.Clips)
            {
                Type05ClipSoundEvent[] events = BuildEvents(clip.Key, clip.Value);
                _eventsByName.Add(clip.Key, events);
                SoundEventCount += events.Length;
                if (events.Length > 0)
                {
                    ClipsWithSoundEvents++;
                }
            }

            for (int i = 0; i < _eventsByClip.Length; i++)
            {
                _eventsByClip[i] = EventsFor(Type05ClipPlan.StateName((Type05Clip)i));
            }
        }

        public static Type05CueCatalogue Compile(string cuesJson, string eventsJson)
        {
            return new Type05CueCatalogue(Type05CueTables.Read(cuesJson, eventsJson), Fnv1a(eventsJson, Fnv1a(cuesJson, 2166136261u)));
        }

        public int CueCount => _cues.Length;

        /// <summary>The footstep cue, or -1 when the table has none.</summary>
        public int FootstepCue { get; }

        public int FileCount => _fileNames.Count;

        public int SoundEventCount { get; }

        public int ClipsWithSoundEvents { get; }

        /// <summary>FNV-1a 32 over both texts' UTF-16 bytes, to compare machines.</summary>
        public uint Checksum { get; }

        public string CueName(int cue) => _cues[cue].Name;

        public bool TryFindCue(string name, out int cue) => _cueIndex.TryGetValue(name, out cue);

        /// <summary>The file's basename without its extension.</summary>
        public string FileName(int file) => _fileNames[file];

        public string FileAssetPath(int file) => _fileAssets[file];

        public float FileDuration(int file) => _fileDurations[file];

        /// <summary>The file is the victim's voice (Type05AudioRules.VictimVoice): a resolved cue never plays it.</summary>
        public bool VictimVoice(int file) => _fileVictimVoice[file];

        /// <summary>The clip's sound events sorted by time; a shared empty array when it has none.</summary>
        public Type05ClipSoundEvent[] EventsFor(Type05Clip clip) => _eventsByClip[(int)clip];

        public Type05ClipSoundEvent[] EventsFor(string clipName) =>
            _eventsByName.TryGetValue(clipName, out Type05ClipSoundEvent[] events) ? events : NoEvents;

        /// <summary>The most leaves one play of the cue can produce.</summary>
        public int MaxLeaves(int cue) => _cues[cue].Root.MaxLeaves;

        /// <summary>Metres.</summary>
        public float MaxDistance(int cue) => _cues[cue].MaxMetres;

        /// <summary>The leaf's path exists in the cue and plays the leaf's file.</summary>
        public bool IsLeafOf(int cue, in Type05CueLeafChoice leaf)
        {
            if (cue < 0 || cue >= _cues.Length)
            {
                return false;
            }

            PathModel[] paths = _cues[cue].Paths;
            return leaf.Path < paths.Length && paths[leaf.Path].File == leaf.File;
        }

        /// <summary>The path's cross-fade filters times the distance gain, 0 beyond the cue's maximum distance.</summary>
        public float LayerGain(int cue, int path, float metres)
        {
            CueModel model = _cues[cue];
            if (metres > model.MaxMetres)
            {
                return 0f;
            }

            Type05CrossFade[] filters = model.Paths[path].Filters;
            float gain = 1f;
            for (int i = 0; i < filters.Length; i++)
            {
                gain *= filters[i].Gain(metres);
            }

            return gain * Type05AudioRules.DistanceGain(_stopsMetres, model.Row, metres, model.MaxMetres, filters.Length > 0);
        }

        /// <summary>The product of the path's envelope curves cueElapsed seconds after the cue started; 1 each without a curve.</summary>
        public void Envelope(int cue, int path, float cueElapsed, out float volume, out float pitch)
        {
            EnvelopeStage[] stages = _cues[cue].Paths[path].Stages;
            volume = 1f;
            pitch = 1f;
            for (int i = 0; i < stages.Length; i++)
            {
                float t = cueElapsed - stages[i].Start;
                volume *= stages[i].Volume.Evaluate(t, 1f);
                pitch *= stages[i].Pitch.Evaluate(t, 1f);
            }
        }

        /// <summary>Seconds between plays; 0 for a cue without a gap.</summary>
        internal double GapSeconds(int cue) => _cues[cue].Gap;

        /// <summary>The cue's Random nodes in ascending node id.</summary>
        internal int RandomCount(int cue) => _cues[cue].RandomNodes.Length;

        internal int RandomChildCount(int cue, int random) => _cues[cue].RandomNodes[random].Children.Length;

        /// <summary>The weight of a Random node's child, 0 when the child is silence or its weight is not above 0.</summary>
        internal double RandomWeight(int cue, int random, int child)
        {
            Type05RawNode node = _cues[cue].RandomNodes[random];
            return node.Children[child] >= 0 && node.Values[child] > 0.0 ? node.Values[child] : 0.0;
        }

        /// <summary>
        /// The leaves of one play from the host's Random picks (child index per Random node, -1 for none) and seed, appended to
        /// leaves: delays, volumes and pitches come from the Lehmer stream in depth-first order.
        /// </summary>
        internal void Decode(int cue, int[] picks, ushort seed, List<Type05CueLeafChoice> leaves)
        {
            CueModel model = _cues[cue];
            var stream = new Type05Lehmer(seed);
            DecodeNode(model, model.Root, 0.0, model.Volume, 1.0, picks, ref stream, leaves);
        }

        private static void DecodeNode(
            CueModel model, Occurrence occurrence, double delay, double volume, double pitch, int[] picks, ref Type05Lehmer stream, List<Type05CueLeafChoice> leaves)
        {
            Type05RawNode node = occurrence.Node;
            switch (node.Kind)
            {
                case Type05NodeKind.WavePlayer:
                    leaves.Add(new Type05CueLeafChoice
                    {
                        Path = (ushort)occurrence.Path,
                        File = model.Paths[occurrence.Path].File,
                        Delay = (float)delay,
                        Volume = (float)volume,
                        Pitch = (float)pitch,
                    });
                    return;
                case Type05NodeKind.Delay:
                    delay += stream.Next(node.Min, node.Max);
                    break;
                case Type05NodeKind.Modulator:
                    volume *= stream.Next(node.Min, node.Max);
                    pitch *= stream.Next(node.PitchMin, node.PitchMax);
                    break;
                case Type05NodeKind.Enveloper:
                    volume *= stream.Next(1.0, 1.0);
                    pitch *= stream.Next(1.0, 1.0);
                    break;
                case Type05NodeKind.Random:
                    int pick = picks[occurrence.RandomIndex];
                    if (pick >= 0 && occurrence.Children[pick] != null)
                    {
                        DecodeNode(model, occurrence.Children[pick], delay, volume, pitch, picks, ref stream, leaves);
                    }

                    return;
            }

            for (int i = 0; i < occurrence.Children.Length; i++)
            {
                if (occurrence.Children[i] != null)
                {
                    double childVolume = node.Kind == Type05NodeKind.Mixer ? volume * node.Values[i] : volume;
                    DecodeNode(model, occurrence.Children[i], delay, childVolume, pitch, picks, ref stream, leaves);
                }
            }
        }

        private CueModel BuildCue(Type05RawCue raw)
        {
            string where = $"cue '{raw.Name}'";
            var randomNodes = new List<Type05RawNode>();
            var randomIndexById = new Dictionary<int, int>();
            foreach (Type05RawNode node in raw.Nodes.Values)
            {
                foreach (int child in node.Children)
                {
                    if (child >= 0 && !raw.Nodes.ContainsKey(child))
                    {
                        throw new Type05CueDataException($"{where} node {node.Id}: child {child} is not a node of the cue.");
                    }
                }

                if (node.Kind == Type05NodeKind.Random)
                {
                    randomIndexById.Add(node.Id, randomNodes.Count);
                    randomNodes.Add(node);
                }
            }

            if (!raw.Nodes.ContainsKey(raw.Root))
            {
                throw new Type05CueDataException($"{where}: the root {raw.Root} is not a node of the cue.");
            }

            var build = new CueBuild { Raw = raw, RandomIndexById = randomIndexById };
            var model = new CueModel
            {
                Name = raw.Name,
                Volume = raw.Volume,
                MaxMetres = Type05AudioRules.UnitsToMetres(raw.MaxDistance),
                Row = raw.DistanceGains,
                Gap = raw.Name == Type05AudioRules.GappedCueName ? Type05AudioRules.GapSeconds : 0.0,
                RandomNodes = randomNodes.ToArray(),
            };
            model.Root = Expand(build, raw.Root, 0, 0.0, false);
            model.Paths = build.Paths.ToArray();
            return model;
        }

        // Expands node id and everything below it: path ids are handed out depth first over every child, Random included.
        private Occurrence Expand(CueBuild build, int id, int depth, double delay, bool ranged)
        {
            if (depth > MaxDepth)
            {
                throw new Type05CueDataException($"cue '{build.Raw.Name}' node {id}: the graph is deeper than {MaxDepth} nodes.");
            }

            if (!build.OnStack.Add(id))
            {
                throw new Type05CueDataException($"cue '{build.Raw.Name}' node {id}: the graph loops back to this node.");
            }

            Type05RawNode node = build.Raw.Nodes[id];
            var occurrence = new Occurrence { Node = node, Children = new Occurrence[node.Children.Length] };
            switch (node.Kind)
            {
                case Type05NodeKind.WavePlayer:
                    if (build.Paths.Count > ushort.MaxValue)
                    {
                        throw new Type05CueDataException($"cue '{build.Raw.Name}' has more than {ushort.MaxValue} leaf paths.");
                    }

                    occurrence.Path = build.Paths.Count;
                    occurrence.MaxLeaves = 1;
                    build.Paths.Add(new PathModel { File = RegisterFile(node), Filters = build.Filters.ToArray(), Stages = build.Stages.ToArray() });
                    build.OnStack.Remove(id);
                    return occurrence;
                case Type05NodeKind.Delay:
                    delay += node.Min;
                    ranged |= node.Min != node.Max;
                    break;
                case Type05NodeKind.Enveloper:
                    if (ranged)
                    {
                        throw new Type05CueDataException($"cue '{build.Raw.Name}' node {id}: an Enveloper below a Delay with DelayMin != DelayMax has no fixed start.");
                    }

                    build.Stages.Add(new EnvelopeStage { Start = (float)delay, Volume = node.VolumeCurve, Pitch = node.PitchCurve });
                    break;
                case Type05NodeKind.Random:
                    occurrence.RandomIndex = build.RandomIndexById[id];
                    break;
            }

            for (int i = 0; i < node.Children.Length; i++)
            {
                if (node.Children[i] < 0)
                {
                    continue;
                }

                bool fades = node.Kind == Type05NodeKind.DistanceCrossFade;
                if (fades)
                {
                    build.Filters.Add(node.Fades[i]);
                }

                occurrence.Children[i] = Expand(build, node.Children[i], depth + 1, delay, ranged);
                if (fades)
                {
                    build.Filters.RemoveAt(build.Filters.Count - 1);
                }

                int leaves = occurrence.Children[i].MaxLeaves;
                occurrence.MaxLeaves = node.Kind == Type05NodeKind.Random ? Math.Max(occurrence.MaxLeaves, leaves) : occurrence.MaxLeaves + leaves;
            }

            if (node.Kind == Type05NodeKind.Enveloper)
            {
                build.Stages.RemoveAt(build.Stages.Count - 1);
            }

            build.OnStack.Remove(id);
            return occurrence;
        }

        private ushort RegisterFile(Type05RawNode node)
        {
            int slash = Math.Max(node.File.LastIndexOf('/'), node.File.LastIndexOf('\\'));
            string baseName = node.File.Substring(slash + 1);
            if (_fileIndex.TryGetValue(baseName, out int existing))
            {
                return (ushort)existing;
            }

            if (_fileNames.Count > ushort.MaxValue)
            {
                throw new Type05CueDataException($"the cues name more than {ushort.MaxValue} sound files.");
            }

            int dot = baseName.LastIndexOf('.');
            string name = dot > 0 ? baseName.Substring(0, dot) : baseName;
            _fileIndex.Add(baseName, _fileNames.Count);
            _fileNames.Add(name);
            _fileAssets.Add(AudioFolder + baseName);
            _fileDurations.Add(node.Duration);
            _fileVictimVoice.Add(Type05AudioRules.VictimVoice(name));
            return (ushort)(_fileNames.Count - 1);
        }

        private Type05ClipSoundEvent[] BuildEvents(string clip, List<Type05RawSoundEvent> sounds)
        {
            if (sounds.Count == 0)
            {
                return NoEvents;
            }

            var events = new Type05ClipSoundEvent[sounds.Count];
            for (int i = 0; i < events.Length; i++)
            {
                Type05RawSoundEvent sound = sounds[i];
                if (!_cueIndex.TryGetValue(sound.Cue, out int cue))
                {
                    throw new Type05CueDataException($"events table clip '{clip}': unknown cue '{sound.Cue}'.");
                }

                var entry = new Type05ClipSoundEvent(sound.Time, cue, sound.Volume, sound.Pitch, sound.Side);
                int at = i;
                while (at > 0 && events[at - 1].Time > entry.Time)
                {
                    events[at] = events[at - 1];
                    at--;
                }

                events[at] = entry;
            }

            return events;
        }

        private static uint Fnv1a(string text, uint hash)
        {
            for (int i = 0; i < text.Length; i++)
            {
                hash = (hash ^ (byte)text[i]) * 16777619u;
                hash = (hash ^ (byte)(text[i] >> 8)) * 16777619u;
            }

            return hash;
        }
    }

    /// <summary>
    /// The host's side of playing a cue on one robot: the play gap, the shuffle bags of each Random node, the picks and
    /// seed, and the event id counter. It owns no clock; the caller passes the time in.
    /// </summary>
    internal sealed class Type05CueHost
    {
        private readonly Type05CueCatalogue _catalogue;
        private readonly Random _random;
        private readonly bool[][][] _used;
        private readonly double[] _nextAllowed;
        private readonly int[] _picks;
        private ulong _eventId;

        public Type05CueHost(Type05CueCatalogue catalogue, Random random)
        {
            _catalogue = catalogue;
            _random = random;
            _used = new bool[catalogue.CueCount][][];
            _nextAllowed = new double[catalogue.CueCount];
            int mostRandoms = 0;
            for (int cue = 0; cue < _used.Length; cue++)
            {
                int randoms = catalogue.RandomCount(cue);
                mostRandoms = Math.Max(mostRandoms, randoms);
                _used[cue] = new bool[randoms][];
                for (int node = 0; node < randoms; node++)
                {
                    _used[cue][node] = new bool[catalogue.RandomChildCount(cue, node)];
                }
            }

            _picks = new int[mostRandoms];
            Reset();
        }

        /// <summary>
        /// Plays the cue at now: false when its gap has not passed (nothing drawn); else leaves is cleared and filled
        /// from the picks of every Random node in ascending node id, then the seed's decode, less every leaf of the
        /// victim's voice; it may stay empty.
        /// </summary>
        public bool TryResolve(int cue, double now, List<Type05CueLeafChoice> leaves, out ushort seed)
        {
            leaves.Clear();
            seed = 0;
            double gap = _catalogue.GapSeconds(cue);
            if (gap > 0.0)
            {
                if (now < _nextAllowed[cue])
                {
                    return false;
                }

                _nextAllowed[cue] = now + gap;
            }

            int randoms = _catalogue.RandomCount(cue);
            for (int node = 0; node < randoms; node++)
            {
                _picks[node] = Pick(cue, node);
            }

            seed = (ushort)_random.Next(1, 65536);
            _catalogue.Decode(cue, _picks, seed, leaves);
            int kept = 0;
            for (int i = 0; i < leaves.Count; i++)
            {
                if (!_catalogue.VictimVoice(leaves[i].File))
                {
                    leaves[kept++] = leaves[i];
                }
            }

            leaves.RemoveRange(kept, leaves.Count - kept);
            return true;
        }

        /// <summary>1, 2, 3, ... per robot since the last Reset.</summary>
        public ulong NextEventId() => ++_eventId;

        /// <summary>Clears the shuffle bags, the play gaps and the event id counter.</summary>
        public void Reset()
        {
            for (int cue = 0; cue < _used.Length; cue++)
            {
                foreach (bool[] bag in _used[cue])
                {
                    Array.Clear(bag, 0, bag.Length);
                }
            }

            for (int cue = 0; cue < _nextAllowed.Length; cue++)
            {
                _nextAllowed[cue] = double.NegativeInfinity;
            }

            _eventId = 0;
        }

        // The weighted draw over the children not yet used; an exhausted bag refills first. -1 when no child is eligible.
        private int Pick(int cue, int node)
        {
            bool[] used = _used[cue][node];
            double total = Remaining(cue, node, used);
            if (total <= 0.0)
            {
                Array.Clear(used, 0, used.Length);
                total = Remaining(cue, node, used);
                if (total <= 0.0)
                {
                    return -1;
                }
            }

            double r = _random.NextDouble() * total;
            int pick = -1;
            double cumulative = 0.0;
            for (int i = 0; i < used.Length; i++)
            {
                double weight = used[i] ? 0.0 : _catalogue.RandomWeight(cue, node, i);
                if (weight <= 0.0)
                {
                    continue;
                }

                pick = i;
                cumulative += weight;
                if (cumulative >= r)
                {
                    break;
                }
            }

            used[pick] = true;
            return pick;
        }

        private double Remaining(int cue, int node, bool[] used)
        {
            double total = 0.0;
            for (int i = 0; i < used.Length; i++)
            {
                if (!used[i])
                {
                    total += _catalogue.RandomWeight(cue, node, i);
                }
            }

            return total;
        }
    }

    internal enum Type05LeafState : byte
    {
        Free = 0,
        Pending = 1,
        Playing = 2,
    }

    /// <summary>One leaf a receiver holds: waiting for its due time, or playing on a source slot.</summary>
    internal struct Type05LeafRecord
    {
        public ulong EventId;
        public int Cue;
        public Type05CueGroup Group;
        public ushort Path;
        public ushort File;
        public double CueStart;
        public double Due;
        public float Volume;
        public float Pitch;
        public float CallerVolume;
        public float CallerPitch;
        public Type05LeafState State;

        /// <summary>The player's source slot while Playing, else -1.</summary>
        public int Source;
    }

    /// <summary>
    /// A receiver's bookkeeping for one robot on one machine: the leaves of every accepted cue in a growable record array
    /// reused across cues. Source slots to stop are appended to the list the caller passes in, which it clears itself.
    /// </summary>
    internal sealed class Type05CueSchedule
    {
        private readonly Type05CueCatalogue _catalogue;
        private Type05LeafRecord[] _records;

        public Type05CueSchedule(Type05CueCatalogue catalogue, int initialCapacity)
        {
            _catalogue = catalogue;
            _records = new Type05LeafRecord[Math.Max(1, initialCapacity)];
        }

        /// <summary>The id of the last play or stop accepted; 0 before any.</summary>
        public ulong LastEventId { get; private set; }

        /// <summary>Record slots allocated; valid record indices run below it.</summary>
        public int Capacity => _records.Length;

        public ref readonly Type05LeafRecord Record(int index) => ref _records[index];

        /// <summary>
        /// Takes a resolved cue: false with a reason when its id is not above the last accepted one or it names a leaf the
        /// cue cannot produce. A group other than None first frees every older leaf of that group.
        /// </summary>
        public bool Accept(ulong eventId, int cue, double cueStart, float callerVolume, float callerPitch, Type05CueGroup group,
            Type05CueLeafChoice[] leaves, int count, List<int> stopSources, out string reject)
        {
            reject = null;
            if (eventId <= LastEventId)
            {
                reject = $"event id {eventId} is not above the last accepted {LastEventId}";
                return false;
            }

            if (cue < 0 || cue >= _catalogue.CueCount)
            {
                reject = $"cue {cue} does not exist";
                return false;
            }

            if (leaves == null || count < 0 || count > leaves.Length || count > _catalogue.MaxLeaves(cue))
            {
                reject = $"{count} leaves do not fit cue '{_catalogue.CueName(cue)}'";
                return false;
            }

            if (!IsFinite(cueStart) || !IsFinite(callerVolume) || !IsFinite(callerPitch))
            {
                reject = "the cue start, volume or pitch is not a finite number";
                return false;
            }

            for (int i = 0; i < count; i++)
            {
                Type05CueLeafChoice leaf = leaves[i];
                if (!_catalogue.IsLeafOf(cue, leaf))
                {
                    reject = $"leaf {i} (path {leaf.Path}, file {leaf.File}) is not a leaf of cue '{_catalogue.CueName(cue)}'";
                    return false;
                }

                if (!IsFinite(leaf.Delay) || leaf.Delay < 0f || !IsFinite(leaf.Volume) || !IsFinite(leaf.Pitch))
                {
                    reject = $"leaf {i} of cue '{_catalogue.CueName(cue)}' has a delay, volume or pitch that is not valid";
                    return false;
                }
            }

            LastEventId = eventId;
            FreeGroup(eventId, group, stopSources, out _);
            int slot = 0;
            for (int i = 0; i < count; i++)
            {
                while (slot < _records.Length && _records[slot].State != Type05LeafState.Free)
                {
                    slot++;
                }

                if (slot == _records.Length)
                {
                    Array.Resize(ref _records, _records.Length * 2);
                }

                _records[slot] = new Type05LeafRecord
                {
                    EventId = eventId,
                    Cue = cue,
                    Group = group,
                    Path = leaves[i].Path,
                    File = leaves[i].File,
                    CueStart = cueStart,
                    Due = cueStart + leaves[i].Delay,
                    Volume = leaves[i].Volume,
                    Pitch = leaves[i].Pitch,
                    CallerVolume = callerVolume,
                    CallerPitch = callerPitch,
                    State = Type05LeafState.Pending,
                    Source = -1,
                };
            }

            return true;
        }

        /// <summary>A stop with its own event id: false when the id is not above the last accepted one; else frees every older leaf of the group.</summary>
        public bool StopGroup(ulong eventId, Type05CueGroup group, List<int> stopSources, out int stopped)
        {
            stopped = 0;
            if (eventId <= LastEventId)
            {
                return false;
            }

            LastEventId = eventId;
            FreeGroup(eventId, group, stopSources, out stopped);
            return true;
        }

        /// <summary>
        /// Appends the indices of pending leaves whose time has come to starts; a leaf so late that its place in the file is
        /// at or past the file's end is dropped and counted instead.
        /// </summary>
        public void Due(double now, List<int> starts, out int dropped)
        {
            dropped = 0;
            for (int i = 0; i < _records.Length; i++)
            {
                if (_records[i].State != Type05LeafState.Pending || now < _records[i].Due)
                {
                    continue;
                }

                if (FilePosition(i, now) >= _catalogue.FileDuration(_records[i].File))
                {
                    _records[i].State = Type05LeafState.Free;
                    dropped++;
                }
                else
                {
                    starts.Add(i);
                }
            }
        }

        /// <summary>Seconds into the file the leaf starts at now: its place in the file, 0 when on time, early or past the file's end.</summary>
        public float Seek(int index, double now)
        {
            double position = FilePosition(index, now);
            return position > 0.0 && position < _catalogue.FileDuration(_records[index].File) ? (float)position : 0f;
        }

        public void MarkPlaying(int index, int source)
        {
            _records[index].State = Type05LeafState.Playing;
            _records[index].Source = source;
        }

        /// <summary>The leaf's playback ended: its record is free again.</summary>
        public void Release(int index)
        {
            _records[index].State = Type05LeafState.Free;
            _records[index].Source = -1;
        }

        /// <summary>Forgets everything: playing leaves' sources are appended to stopSources, pending leaves are counted as cancelled.</summary>
        public void Reset(List<int> stopSources, out int cancelled)
        {
            cancelled = 0;
            for (int i = 0; i < _records.Length; i++)
            {
                if (_records[i].State == Type05LeafState.Playing)
                {
                    stopSources.Add(_records[i].Source);
                }
                else if (_records[i].State == Type05LeafState.Pending)
                {
                    cancelled++;
                }

                _records[i].State = Type05LeafState.Free;
                _records[i].Source = -1;
            }

            LastEventId = 0;
        }

        private void FreeGroup(ulong eventId, Type05CueGroup group, List<int> stopSources, out int freed)
        {
            freed = 0;
            if (group == Type05CueGroup.None)
            {
                return;
            }

            for (int i = 0; i < _records.Length; i++)
            {
                if (_records[i].State == Type05LeafState.Free || _records[i].Group != group || _records[i].EventId >= eventId)
                {
                    continue;
                }

                if (_records[i].State == Type05LeafState.Playing)
                {
                    stopSources.Add(_records[i].Source);
                }

                _records[i].State = Type05LeafState.Free;
                _records[i].Source = -1;
                freed++;
            }
        }

        // How far into its file a leaf has played by now had it started at its due time: how late it is times its rate,
        // the leaf's pitch times the caller's, never below 0.1.
        private double FilePosition(int index, double now) =>
            (now - _records[index].Due) * Math.Max(0.1f, _records[index].Pitch * _records[index].CallerPitch);

        private static bool IsFinite(double value) => !double.IsNaN(value) && !double.IsInfinity(value);
    }
}
