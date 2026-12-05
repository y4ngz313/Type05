using System;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZType05
{
    /// <summary>
    /// One cue as the host resolved it: event id, cue, seed, start in server time, caller volume and pitch, group, foot
    /// side, then the leaf count and each leaf's path, file, delay, volume and pitch. Field order is the wire format. A
    /// reader fills one shared leaf buffer, which the receiving handler copies into its schedule at once.
    /// </summary>
    internal struct Type05CuePacket : INetworkSerializable
    {
        private static readonly Type05CueLeafChoice[] Received = new Type05CueLeafChoice[byte.MaxValue];

        public ulong EventId;
        public ushort Cue;
        public ushort Seed;
        public double StartedAt;
        public float Volume;
        public float Pitch;
        public byte Group;
        public byte Side;
        public byte Count;
        public Type05CueLeafChoice[] Leaves;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref EventId);
            serializer.SerializeValue(ref Cue);
            serializer.SerializeValue(ref Seed);
            serializer.SerializeValue(ref StartedAt);
            serializer.SerializeValue(ref Volume);
            serializer.SerializeValue(ref Pitch);
            serializer.SerializeValue(ref Group);
            serializer.SerializeValue(ref Side);
            serializer.SerializeValue(ref Count);
            if (serializer.IsReader)
                Leaves = Received;
            for (int i = 0; i < Count; i++)
            {
                serializer.SerializeValue(ref Leaves[i].Path);
                serializer.SerializeValue(ref Leaves[i].File);
                serializer.SerializeValue(ref Leaves[i].Delay);
                serializer.SerializeValue(ref Leaves[i].Volume);
                serializer.SerializeValue(ref Leaves[i].Pitch);
            }
        }
    }

    public sealed partial class Type05AI
    {
        // A standing glance plays the looking cue at the addon's personality volume.
        private const string LookingCue = "RT_sfx_t5_looking";
        private const float PersonalityLookVolume = 0.45f;

        // The noise enemies hear from each footstep.
        private const float StepNoiseRange = 12f;
        private const float StepNoiseLoudness = 0.6f;

        // Mixed into the host's audio seed, so its draws never repeat the motion Random's.
        private const int AudioSeedSalt = 0x7A05A0D1;

        // The cues the robot fires; its voice pool starts with the most leaves they play at once.
        private static readonly string[] MainCues =
        {
            "SFX_Type5_AgressiveWake",
            "RT_sfx_t5_ChatterRandom",
            Type05CueCatalogue.FootstepCueName,
            "RT_sfx_t5_Thinking",
            LookingCue,
            "BlowTorch_Cut",
            DoorStrikeCue,
        };

        private static readonly StringBuilder CueLine = new StringBuilder();

        private readonly Type05ClipAudioCursor _audioCursor = new Type05ClipAudioCursor();

        // Every machine, from spawn to despawn, while the catalogue loaded.
        private Type05CueCatalogue _audioCatalogue;
        private Type05AudioPlayer _audio;

        // Host only, with the clip cursor above.
        private Type05CueHost _cueHost;
        private List<Type05CueLeafChoice> _sendLeaves;
        private Type05CueLeafChoice[] _sendBuffer;
        private List<Type05ClipCrossing> _crossings;

        /// <summary>
        /// Host: plays a cue on every machine from now. False when the robot plays no cues (not the spawned host, or no
        /// catalogue), the cue is unknown, or its play gap has not passed.
        /// </summary>
        internal bool PlayCueHost(string cueName, float volume = 1f, float pitch = 1f,
            Type05CueGroup group = Type05CueGroup.None, Type05FootSide side = Type05FootSide.None)
        {
            if (!IsServer || !IsSpawned || _cueHost == null)
                return false;

            if (!_audioCatalogue.TryFindCue(cueName, out int cue))
            {
                Plugin.Log.LogError($"[Type05] cue '{cueName}' is not in the cue table.");
                return false;
            }

            return SendCue(cue, ServerNow, volume, pitch, group, side) != 0;
        }

        /// <summary>Host: stops every machine's older leaves of the group, pending or playing.</summary>
        internal void StopCueGroupHost(Type05CueGroup group)
        {
            if (!IsServer || !IsSpawned || _cueHost == null)
                return;

            ulong eventId = _cueHost.NextEventId();
            Plugin.Log.LogInfo($"[Type05] cue-stop robot={NetworkObjectId} event={eventId} group={group}");
            StopCueGroupClientRpc(eventId, (byte)group);
        }

        // Every machine, the host included, plays cues only from here.
        [ClientRpc]
        private void PlayCueClientRpc(Type05CuePacket packet)
        {
            if (_audio == null)
                return;

            int cue = packet.Cue;
            if (!_audio.Accept(packet.EventId, cue, packet.StartedAt, packet.Volume, packet.Pitch, (Type05CueGroup)packet.Group,
                    packet.Leaves, packet.Count, out string reject))
            {
                Plugin.Log.LogWarning(FormattableString.Invariant(
                    $"[Type05] cue-reject peer={NetworkManager.LocalClientId} robot={NetworkObjectId} event={packet.EventId} cue={cue}: {reject}"));
                return;
            }

            if (cue == _audioCatalogue.FootstepCue)
                OnBloodStep(packet.Side);

            if (VerboseLog)
            {
                float distance = _audio.ListenerDistance();
                StringBuilder line = CueLine.Clear().Append(FormattableString.Invariant(
                    $"[Type05] cue-play peer={NetworkManager.LocalClientId} robot={NetworkObjectId} event={packet.EventId} cue={_audioCatalogue.CueName(cue)} seed={packet.Seed} dist={distance:F1} leaves:"));
                string separator = " ";
                for (int i = 0; i < packet.Count; i++)
                {
                    Type05CueLeafChoice leaf = packet.Leaves[i];
                    line.Append(separator).Append(FormattableString.Invariant(
                        $"{_audioCatalogue.FileName(leaf.File)} layer={_audioCatalogue.LayerGain(cue, leaf.Path, distance):F3}"));
                    separator = "; ";
                }

                Plugin.Log.LogInfo(line.ToString());
            }
        }

        [ClientRpc]
        private void StopCueGroupClientRpc(ulong eventId, byte group)
        {
            if (_audio != null)
                _audio.StopGroup(eventId, (Type05CueGroup)group);
        }

        // Every machine makes its player; the host also gets the cue resolver with an audio Random of its own and begins
        // the clip cursor fresh, so a waking robot's time-zero cue fires from its first UpdateAudio. A client never has
        // a cursor and never replays a cue sent before it spawned the robot.
        private void OnNetworkSpawnAudio()
        {
            Type05CueCatalogue catalogue = Type05AudioAssets.Catalogue;
            if (catalogue == null)
                return;

            int poolSize = 0;
            float maxDistance = 0f;
            foreach (string cueName in MainCues)
            {
                if (!catalogue.TryFindCue(cueName, out int cue))
                    continue;
                poolSize += catalogue.MaxLeaves(cue);
                maxDistance = Mathf.Max(maxDistance, catalogue.MaxDistance(cue));
            }

            _audioCatalogue = catalogue;
            _audio = new Type05AudioPlayer(creatureVoice.transform, catalogue, Type05AudioAssets.Clips, poolSize, maxDistance);
            if (!IsServer)
                return;

            int seed = StartOfRound.Instance != null ? StartOfRound.Instance.randomMapSeed : 0;
            _cueHost = new Type05CueHost(catalogue, new System.Random(unchecked(seed * 397 ^ (int)NetworkObjectId ^ AudioSeedSalt)));
            _sendLeaves = new List<Type05CueLeafChoice>(byte.MaxValue);
            _sendBuffer = new Type05CueLeafChoice[byte.MaxValue];
            _crossings = new List<Type05ClipCrossing>();
            BeginAudioCursor(Type05ClipKey.Of(State));
        }

        // The only reset: a round's end despawns every robot.
        private void OnNetworkDespawnAudio()
        {
            if (_audio == null)
                return;

            _audio.StopAll(out int stopped, out int cancelled);
            if (_cueHost != null)
                _cueHost.Reset();
            _audioCursor.Clear();
            Plugin.Log.LogInfo($"[Type05] audio-reset robot={NetworkObjectId} stopped={stopped} cancelled={cancelled}");
            _audio = null;
            _audioCatalogue = null;
            _cueHost = null;
            _sendLeaves = null;
            _sendBuffer = null;
            _crossings = null;
        }

        // Every machine, after the pose: routes the sources once the SoundManager exists; the host plays the events the
        // clip clock crossed (a walk leg's advance with the walk phase instead); then the leaves play.
        private void UpdateAudio()
        {
            if (_audio == null)
                return;

            if (!_audio.Routed)
                _audio.Route(creatureSFX, creatureVoice);
            double now = ServerNow;
            if (_cueHost != null && _audioCursor.Active && _audioCursor.Key.Phase != Type05Phase.Walking)
            {
                double clipTime = now - _audioCursor.Key.Start;
                AdvanceAudioCursor(clipTime, (float)clipTime);
            }

            _audio.Tick(now, Type05AudioPlayer.ListenerPosition());
        }

        // Host, before a state write: a new clip first plays the outgoing clip's events up to the new clip's start (a
        // clip that holds its last frame stops at its length; a walk leg plays nothing more), then begins the incoming
        // clip's cursor. A look or anchor rewrite keeps the clip.
        private void AudioStateWrite(in Type05State previous, in Type05State next)
        {
            if (_cueHost == null)
                return;

            Type05ClipKey key = Type05ClipKey.Of(next);
            if (key == Type05ClipKey.Of(previous))
                return;

            if (_audioCursor.Active && _audioCursor.Key.Phase != Type05Phase.Walking)
            {
                double clipTime = next.ClipStartTime - _audioCursor.Key.Start;
                AdvanceAudioCursor(clipTime, (float)clipTime);
            }

            BeginAudioCursor(key);
        }

        // Host: the clip's cursor at its start. A walk leg's begins from the presentation at the leg's first phase; the
        // dormant phase has none.
        private void BeginAudioCursor(in Type05ClipKey key)
        {
            if (key.Phase == Type05Phase.Walking)
                _audioCursor.Clear();
            else
                _audioCursor.Begin(key, _audioCatalogue.EventsFor(key.Clip), Plugin.ClipLengths[(int)key.Clip], Type05ClipAudio.Loops(key.Phase), 0.0);
        }

        // Host, from the presentation's new walk leg: the walk clip's events from the leg's phase.
        private void BeginWalkAudio(in Type05State state, float phase)
        {
            if (_cueHost == null)
                return;

            float length = Plugin.ClipLengths[state.Clip];
            _audioCursor.Begin(Type05ClipKey.Of(state), _audioCatalogue.EventsFor((Type05Clip)state.Clip), length, Type05ClipAudio.Loops(state.Phase), phase * length);
        }

        // Host, each later frame of the leg: the cycles the robot's own movement stepped.
        private void AdvanceWalkAudio(float step)
        {
            if (_cueHost == null || !_audioCursor.Active || _audioCursor.Key.Phase != Type05Phase.Walking)
                return;

            AdvanceAudioCursor(_audioCursor.Progress + step * Plugin.ClipLengths[(int)_audioCursor.Key.Clip], _walkPhase);
        }

        // Host: advances the cursor to progress to and sends each crossed event's cue, from ServerNow on a walk leg and
        // from the event's own time on any other clip. While CatchSoundsWait the cursor stays put, so a hold clip's events
        // before its pickup go out once the victim is picked up (their receivers start them late, into their files) and
        // never when the abort clears the cursor. A footstep also makes its noise, sent or not; shownPhase is the walk
        // phase or clip time its log line shows.
        private void AdvanceAudioCursor(double to, float shownPhase)
        {
            if (CatchSoundsWait)
                return;

            _crossings.Clear();
            _audioCursor.Advance(to, _crossings);
            Type05ClipKey key = _audioCursor.Key;
            for (int i = 0; i < _crossings.Count; i++)
            {
                Type05ClipCrossing crossing = _crossings[i];
                Type05ClipSoundEvent sound = _audioCursor.Event(crossing.Event);
                double start = key.Phase == Type05Phase.Walking ? ServerNow : key.Start + crossing.Progress;
                ulong eventId = SendCue(sound.Cue, start, sound.Volume, sound.Pitch, Type05CueGroup.None, sound.Side);
                if (sound.Cue == _audioCatalogue.FootstepCue)
                    PlayStepNoise(eventId, key.Clip, crossing.Cycle, sound, shownPhase);
            }
        }

        // Host: the attack clip's cursor belongs to a hold catch that has not picked its victim up.
        private bool CatchSoundsWait =>
            _catchLive && Type05CatchRules.SoundsWait(_catchStage, _catchAction) && _audioCursor.Key.Phase == Type05Phase.Attacking;

        private void PlayStepNoise(ulong eventId, Type05Clip clip, int cycle, in Type05ClipSoundEvent sound, float shownPhase)
        {
            Vector3 position = transform.position;
            if (RoundManager.Instance != null)
                RoundManager.Instance.PlayAudibleNoise(position, StepNoiseRange, StepNoiseLoudness, 0, false, 0);
            if (VerboseLog)
            {
                char side = sound.Side == Type05FootSide.Left ? 'L' : sound.Side == Type05FootSide.Right ? 'R' : '-';
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] PlayAudibleNoise event={eventId} clip={Type05ClipPlan.StateName(clip)} cycle={cycle} t={sound.Time:F3} phase={shownPhase:F3} side={side} pos=({position.x:F2}, {position.y:F2}, {position.z:F2}) range={StepNoiseRange} loudness={StepNoiseLoudness} noiseID=0"));
            }
        }

        // Host: gates and resolves the cue now (ServerNow) and sends it to every machine to start at startedAt; returns its
        // event id, or 0 when the cue's play gap had not passed.
        private ulong SendCue(int cue, double startedAt, float volume, float pitch, Type05CueGroup group, Type05FootSide side)
        {
            double now = ServerNow;
            if (!_cueHost.TryResolve(cue, now, _sendLeaves, out ushort seed))
            {
                if (VerboseLog)
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] cue-gap robot={NetworkObjectId} cue={_audioCatalogue.CueName(cue)} at {now:F3}"));
                return 0;
            }

            ulong eventId = _cueHost.NextEventId();
            _sendLeaves.CopyTo(_sendBuffer);
            if (VerboseLog)
            {
                StringBuilder line = CueLine.Clear().Append(FormattableString.Invariant(
                    $"[Type05] cue-send robot={NetworkObjectId} event={eventId} cue={_audioCatalogue.CueName(cue)} seed={seed} start={startedAt:F3} vol={volume:F3} pitch={pitch:F3} group={group} side={side} leaves={_sendLeaves.Count}:"));
                string separator = " ";
                for (int i = 0; i < _sendLeaves.Count; i++)
                {
                    Type05CueLeafChoice leaf = _sendLeaves[i];
                    line.Append(separator).Append(FormattableString.Invariant(
                        $"{_audioCatalogue.FileName(leaf.File)}@{leaf.Delay:F3} v{leaf.Volume:F3} p{leaf.Pitch:F3}"));
                    separator = "; ";
                }

                Plugin.Log.LogInfo(line.ToString());
            }
            PlayCueClientRpc(new Type05CuePacket
            {
                EventId = eventId,
                Cue = (ushort)cue,
                Seed = seed,
                StartedAt = startedAt,
                Volume = volume,
                Pitch = pitch,
                Group = (byte)group,
                Side = (byte)side,
                Count = (byte)_sendLeaves.Count,
                Leaves = _sendBuffer,
            });
            return eventId;
        }
    }
}
