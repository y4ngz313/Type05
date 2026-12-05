using UnityEngine;
using UnityEngine.Audio;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Routes creature AudioSources the way vanilla enemies are routed: through the
    /// game's diagetic mixer (so the master/SFX sliders and deafen effects apply), with
    /// wall occlusion, and with cues relayed over walkie-talkies. Configure every world
    /// source once at Start; <see cref="ConfigureSpatial"/> returns false until the
    /// SoundManager exists, so keep retrying from Update until it returns true.
    /// </summary>
    internal static class CreatureAudioSetup
    {
        private const string DiegeticGroupName = "Master";

        private static AudioMixerGroup _diegeticGroup;

        /// <summary>
        /// Sends <paramref name="source"/> to the diagetic mixer, disables doppler and,
        /// when <paramref name="occlude"/> is set, adds a vanilla <c>OccludeAudio</c>.
        /// Keeps the source's own spatialBlend, rolloff and distances. Returns false only
        /// while the SoundManager does not exist yet; a null source returns true.
        /// </summary>
        internal static bool ConfigureSpatial(AudioSource source, bool occlude = true)
        {
            if (source == null)
                return true;

            if (!TryResolveDiegeticGroup(out AudioMixerGroup group))
                return false;

            if (group != null)
                source.outputAudioMixerGroup = group;
            source.dopplerLevel = 0f;

            if (occlude && source.GetComponent<OccludeAudio>() == null)
            {
                // Only a fresh component gets useReverb: OccludeAudio creates its reverb
                // filter in Start, so enabling it on one that already started would throw
                // every Update.
                OccludeAudio occlusion = source.gameObject.AddComponent<OccludeAudio>();
                occlusion.useReverb = true;
                occlusion.overridingLowPass = false;
            }

            return true;
        }

        /// <summary>
        /// Plays <paramref name="clip"/> as a one-shot on <paramref name="source"/> and relays
        /// it to walkie-talkies in range, as vanilla <c>RoundManager.PlayRandomClip</c> does.
        /// </summary>
        internal static void TransmitOneShot(AudioSource source, AudioClip clip, float volume = 1f)
        {
            if (source == null || clip == null)
                return;

            source.PlayOneShot(clip, volume);
            WalkieTalkie.TransmitOneShotAudio(source, clip, volume);
        }

        // False only while the SoundManager is missing. A mixer without the expected
        // group resolves to a null group (source keeps its routing) so callers stop retrying.
        private static bool TryResolveDiegeticGroup(out AudioMixerGroup group)
        {
            if (_diegeticGroup != null)
            {
                group = _diegeticGroup;
                return true;
            }

            group = null;
            SoundManager sound = SoundManager.Instance;
            if (sound == null || sound.diageticMixer == null)
                return false;

            AudioMixerGroup[] groups = sound.diageticMixer.FindMatchingGroups(DiegeticGroupName);
            if (groups != null && groups.Length > 0)
                _diegeticGroup = groups[0];

            group = _diegeticGroup;
            return true;
        }
    }
}
