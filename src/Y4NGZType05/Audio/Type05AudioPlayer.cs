using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>
    /// The cue tables and the sound files from the bundle. Catalogue stays null, and every robot silent, when a table or the
    /// compile fails; a missing file leaves only its own sounds silent. No other sound ever stands in.
    /// </summary>
    internal static class Type05AudioAssets
    {
        private const string CuesTablePath = "Assets/Y4NGZ/Type05/Tables/cues.json";
        private const string EventsTablePath = "Assets/Y4NGZ/Type05/Tables/events.json";

        // The error names this many missing files, then only their count.
        private const int ListedMissingFiles = 10;

        internal static Type05CueCatalogue Catalogue { get; private set; }

        /// <summary>The sound files indexed by file id; null where the bundle lacks the file.</summary>
        internal static AudioClip[] Clips { get; private set; }

        internal static bool Load(AssetBundle bundle)
        {
            TextAsset cues = bundle.LoadAsset<TextAsset>(CuesTablePath);
            TextAsset events = bundle.LoadAsset<TextAsset>(EventsTablePath);
            if (cues == null || events == null)
                return Fail($"the bundle has no {(cues != null ? EventsTablePath : events != null ? CuesTablePath : CuesTablePath + " or " + EventsTablePath)}");

            Type05CueCatalogue catalogue;
            try
            {
                catalogue = Type05CueCatalogue.Compile(cues.text, events.text);
            }
            catch (Type05CueDataException e)
            {
                return Fail(e.Message);
            }

            Type05CatchTimeline[] timelines = Type05CatchTimeline.Compile(Type05CueTables.Read(cues.text, events.text), out string timelineError);
            if (timelines == null)
                Plugin.Log.LogError($"[Type05] catch timelines not compiled, the robot cannot catch: {timelineError}");
            Plugin.CatchTimelines = timelines;

            // One cue message carries at most a byte's count of leaves.
            for (int cue = 0; cue < catalogue.CueCount; cue++)
            {
                if (catalogue.MaxLeaves(cue) > byte.MaxValue)
                    return Fail($"cue '{catalogue.CueName(cue)}' can play {catalogue.MaxLeaves(cue)} sounds at once, more than the {byte.MaxValue} one cue message carries");
            }

            AudioClip[] clips = new AudioClip[catalogue.FileCount];
            StringBuilder missing = new StringBuilder();
            int missingCount = 0;
            for (int file = 0; file < clips.Length; file++)
            {
                clips[file] = bundle.LoadAsset<AudioClip>(catalogue.FileAssetPath(file));
                if (clips[file] == null && missingCount++ < ListedMissingFiles)
                    missing.Append(missingCount == 1 ? string.Empty : ", ").Append(catalogue.FileAssetPath(file));
            }

            if (missingCount > 0)
                Plugin.Log.LogWarning($"[Type05] audio catalogue: {missingCount} of {clips.Length} sound files are missing from the bundle, those sounds stay silent: {missing}{(missingCount > ListedMissingFiles ? ", ..." : string.Empty)}");

            Catalogue = catalogue;
            Clips = clips;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] audio catalogue: {catalogue.CueCount} cues, {clips.Length - missingCount} of {catalogue.FileCount} files resolved, {catalogue.SoundEventCount} sound events in {catalogue.ClipsWithSoundEvents} clips, checksum 0x{catalogue.Checksum:X8}"));
            return true;
        }

        private static bool Fail(string reason)
        {
            Plugin.Log.LogError($"[Type05] audio catalogue not loaded, the robot stays silent: {reason}");
            return false;
        }
    }

    /// <summary>
    /// One robot's cue playback on this machine: each leaf the host sent starts at its due time on a pooled AudioSource of
    /// its own, under the sound anchor, and every frame takes its volume from the cue's distance layers and envelopes and
    /// its pitch from the envelopes. The sources roll off flat, so Unity adds no distance attenuation of its own.
    /// </summary>
    internal sealed class Type05AudioPlayer
    {
        private const float MinPitch = 0.05f;
        private const float MaxPitch = 4f;

        // Unity's AudioSource priority runs 0 (most important) to 256 (least); the default is 128. The pool sits below
        // the game's own sounds so that, when real voices run out, Unity virtualizes the robot's sounds first.
        private const int PooledSourcePriority = 192;

        // The pilot proof logs the listener's loudest output this many seconds after a cue's start.
        private const double ProofSampleDelay = 0.25;
        private const int ProofSampleLength = 1024;

        private static readonly AnimationCurve FlatRolloff = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 1f));
        private static readonly bool ProofEnabled = Environment.GetEnvironmentVariable("Y4NGZ_PILOT") == "1";

        private struct ProofSample
        {
            public ulong EventId;
            public int Cue;
            public double Start;
            public double SampleAt;
            public float MaxRms;
        }

        private readonly Transform _anchor;
        private readonly Type05CueCatalogue _catalogue;
        private readonly AudioClip[] _clips;
        private readonly float _maxDistance;
        private readonly Type05CueSchedule _schedule;
        private readonly List<AudioSource> _sources;

        // The schedule record each source plays, indexed like _sources; -1 while the source is free.
        private readonly List<int> _sourceLeaf;
        private readonly List<int> _stops = new List<int>();
        private readonly List<int> _starts = new List<int>();

        // Pilot proof only; null otherwise.
        private readonly List<ProofSample> _proof;
        private readonly float[] _proofBuffer;
        private readonly StringBuilder _proofLine;

        public Type05AudioPlayer(Transform anchor, Type05CueCatalogue catalogue, AudioClip[] clips, int poolSize, float maxDistance)
        {
            _anchor = anchor;
            _catalogue = catalogue;
            _clips = clips;
            _maxDistance = maxDistance;
            _schedule = new Type05CueSchedule(catalogue, poolSize);
            _sources = new List<AudioSource>(poolSize);
            _sourceLeaf = new List<int>(poolSize);
            for (int i = 0; i < poolSize; i++)
                AddSource();
            if (!ProofEnabled)
                return;

            _proof = new List<ProofSample>();
            _proofBuffer = new float[ProofSampleLength];
            _proofLine = new StringBuilder();
        }

        /// <summary>Every source has gone through CreatureAudioSetup; sources added later are routed when they are made.</summary>
        public bool Routed { get; private set; }

        /// <summary>The local listener (the spectate camera while dead); infinitely far, so silent, when there is none.</summary>
        public static Vector3 ListenerPosition()
        {
            StartOfRound round = StartOfRound.Instance;
            if (round == null)
                return Vector3.positiveInfinity;
            if (round.audioListener != null)
                return round.audioListener.transform.position;
            return round.activeCamera != null ? round.activeCamera.transform.position : Vector3.positiveInfinity;
        }

        public float ListenerDistance() => Vector3.Distance(_anchor.position, ListenerPosition());

        /// <summary>No leaf waits for its time or plays; a leaf that ended counts until the next Tick frees it.</summary>
        public bool Idle
        {
            get
            {
                for (int i = 0; i < _schedule.Capacity; i++)
                {
                    if (_schedule.Record(i).State != Type05LeafState.Free)
                        return false;
                }

                return true;
            }
        }

        /// <summary>Routes every pool source and the two given ones; false while the SoundManager is missing, so the caller retries.</summary>
        public bool Route(AudioSource extraA, AudioSource extraB)
        {
            bool routed = CreatureAudioSetup.ConfigureSpatial(extraA) & CreatureAudioSetup.ConfigureSpatial(extraB);
            for (int i = 0; i < _sources.Count; i++)
                routed &= CreatureAudioSetup.ConfigureSpatial(_sources[i]);
            Routed = routed;
            return routed;
        }

        /// <summary>Takes a cue the host resolved; a group cue first stops the older leaves of its group. False with the reason when refused.</summary>
        public bool Accept(ulong eventId, int cue, double cueStart, float volume, float pitch, Type05CueGroup group,
            Type05CueLeafChoice[] leaves, int count, out string reject)
        {
            _stops.Clear();
            bool accepted = _schedule.Accept(eventId, cue, cueStart, volume, pitch, group, leaves, count, _stops, out reject);
            StopReported();
            if (accepted && _proof != null)
                _proof.Add(new ProofSample { EventId = eventId, Cue = cue, Start = cueStart, SampleAt = cueStart + ProofSampleDelay });
            return accepted;
        }

        /// <summary>Stops every older leaf of the group, pending or playing.</summary>
        public void StopGroup(ulong eventId, Type05CueGroup group)
        {
            _stops.Clear();
            _schedule.StopGroup(eventId, group, _stops, out _);
            StopReported();
        }

        /// <summary>
        /// Every frame: frees the sources whose leaf ended and sets the rest from the listener's distance, then starts the
        /// leaves now due, each on a free source; a due leaf whose file the bundle lacks is freed without one.
        /// </summary>
        public void Tick(double now, Vector3 listener)
        {
            float distance = Vector3.Distance(_anchor.position, listener);
            for (int slot = 0; slot < _sources.Count; slot++)
            {
                int leaf = _sourceLeaf[slot];
                if (leaf < 0)
                    continue;

                if (_sources[slot].isPlaying)
                {
                    Apply(_sources[slot], leaf, now, distance);
                    continue;
                }

                _schedule.Release(leaf);
                _sourceLeaf[slot] = -1;
            }

            _starts.Clear();
            _schedule.Due(now, _starts, out _);
            for (int i = 0; i < _starts.Count; i++)
            {
                int leaf = _starts[i];
                AudioClip clip = _clips[_schedule.Record(leaf).File];
                if (clip == null)
                {
                    _schedule.Release(leaf);
                    continue;
                }

                int slot = FreeSource();
                AudioSource source = _sources[slot];
                source.clip = clip;
                float seek = _schedule.Seek(leaf, now);
                if (seek > 0f)
                    source.time = seek;
                Apply(source, leaf, now, distance);
                source.Play();
                _schedule.MarkPlaying(leaf, slot);
                _sourceLeaf[slot] = leaf;
            }

            if (_proof != null && _proof.Count > 0)
                SampleProof(now, distance);
        }

        /// <summary>Forgets every cue: stopped counts the leaves that were playing, cancelled the ones still waiting.</summary>
        public void StopAll(out int stopped, out int cancelled)
        {
            _stops.Clear();
            _schedule.Reset(_stops, out cancelled);
            stopped = _stops.Count;
            StopReported();
            if (_proof != null)
                _proof.Clear();
        }

        private void Apply(AudioSource source, int leaf, double now, float distance)
        {
            ref readonly Type05LeafRecord record = ref _schedule.Record(leaf);
            _catalogue.Envelope(record.Cue, record.Path, (float)(now - record.CueStart), out float envelopeVolume, out float envelopePitch);
            source.volume = Mathf.Clamp01(record.Volume * record.CallerVolume * _catalogue.LayerGain(record.Cue, record.Path, distance) * envelopeVolume);
            source.pitch = Mathf.Clamp(record.Pitch * record.CallerPitch * envelopePitch, MinPitch, MaxPitch);
        }

        private void StopReported()
        {
            for (int i = 0; i < _stops.Count; i++)
            {
                AudioSource source = _sources[_stops[i]];
                if (source != null)
                    source.Stop();
                _sourceLeaf[_stops[i]] = -1;
            }
        }

        // The first free source, or one more when every source plays; the pool keeps its largest size.
        private int FreeSource()
        {
            for (int slot = 0; slot < _sourceLeaf.Count; slot++)
            {
                if (_sourceLeaf[slot] < 0)
                    return slot;
            }

            int added = AddSource();
            Plugin.Log.LogInfo($"[Type05] audio sources grown to {_sources.Count}");
            return added;
        }

        // Each source has a GameObject of its own, as OccludeAudio and its filters work per GameObject.
        private int AddSource()
        {
            GameObject holder = new GameObject("Type05Voice" + _sources.Count);
            holder.transform.SetParent(_anchor, false);
            AudioSource source = holder.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = false;
            source.priority = PooledSourcePriority;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Custom;
            source.SetCustomCurve(AudioSourceCurveType.CustomRolloff, FlatRolloff);
            source.maxDistance = _maxDistance;
            if (Routed)
                CreatureAudioSetup.ConfigureSpatial(source);
            _sources.Add(source);
            _sourceLeaf.Add(-1);
            return _sources.Count - 1;
        }

        // Pilot proof: the loudest listener output since each cue's start, logged with the cue's playing leaves
        // ProofSampleDelay after it.
        private void SampleProof(double now, float distance)
        {
            AudioListener.GetOutputData(_proofBuffer, 0);
            float sum = 0f;
            for (int i = 0; i < _proofBuffer.Length; i++)
                sum += _proofBuffer[i] * _proofBuffer[i];
            float rms = Mathf.Sqrt(sum / _proofBuffer.Length);
            for (int i = _proof.Count - 1; i >= 0; i--)
            {
                ProofSample sample = _proof[i];
                if (now >= sample.Start && rms > sample.MaxRms)
                {
                    sample.MaxRms = rms;
                    _proof[i] = sample;
                }

                if (now < sample.SampleAt)
                    continue;

                LogProof(sample, distance);
                _proof[i] = _proof[_proof.Count - 1];
                _proof.RemoveAt(_proof.Count - 1);
            }
        }

        private void LogProof(in ProofSample sample, float distance)
        {
            StringBuilder line = _proofLine.Clear().Append(FormattableString.Invariant(
                $"[Type05] cue-listener event={sample.EventId} cue={_catalogue.CueName(sample.Cue)} dist={distance:F1} rms={sample.MaxRms:F4} leaves:"));
            string separator = " ";
            for (int slot = 0; slot < _sources.Count; slot++)
            {
                int leaf = _sourceLeaf[slot];
                if (leaf < 0 || _schedule.Record(leaf).EventId != sample.EventId)
                    continue;

                ref readonly Type05LeafRecord record = ref _schedule.Record(leaf);
                AudioSource source = _sources[slot];
                AudioLowPassFilter lowPass = source.GetComponent<AudioLowPassFilter>();
                string cutoff = lowPass != null ? FormattableString.Invariant($"{lowPass.cutoffFrequency:F0}") : "none";
                string mixer = source.outputAudioMixerGroup != null ? source.outputAudioMixerGroup.name : "none";
                line.Append(separator).Append(FormattableString.Invariant(
                    $"{_catalogue.FileName(record.File)} vol={source.volume:F3} layer={_catalogue.LayerGain(record.Cue, record.Path, distance):F3} lowpass={cutoff} occlude={source.GetComponent<OccludeAudio>() != null} mixer={mixer}"));
                separator = "; ";
            }

            Plugin.Log.LogInfo(line.ToString());
        }
    }
}
