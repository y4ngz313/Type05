using System;
using System.Collections.Generic;
using UnityEngine;

namespace AfterHours
{
    internal static class Score
    {
        private static readonly Dictionary<string, AudioClip> clips = new();

#if ENSEMBLE
        private static AudioClip Clip(string name)
        {
            if (clips.TryGetValue(name, out var clip) && clip) return clip;
            return Plugin.Assets == null ? null : clips[name] = Plugin.Assets.LoadAsset<AudioClip>(name);
        }

        internal static void Chime(AudioSource source)
        {
            var clip = Clip("ah_switch");
            if (source && clip) source.PlayOneShot(clip, .45f);
        }

        // A clip on the source, so a late joiner hears the rest of it and a cancelled run can stop it.
        internal static void Alarm(AudioSource source, float elapsed)
        {
            var clip = Clip("ah_alarm");
            if (!source || !clip || elapsed >= clip.length - .1f) return;
            source.clip = clip;
            source.loop = false;
            source.volume = .62f;
            source.time = Mathf.Max(0, elapsed);
            source.Play();
        }
#else
        // Short in-world tells supplement the supplied clips. Generate once, never on the mixer thread.
        private static AudioClip Sound(string name)
        {
            if (clips.TryGetValue(name, out var clip) && clip) return clip;
            const int hz = 22050;
            float seconds = name == "scratch" ? 2f : name == "alarm" ? 1.6f : name == "chime" ? 1.2f : .5f;
            var samples = new float[(int)(hz * seconds)];
            var random = new System.Random(736);
            for (int i = 0; i < samples.Length; i++)
            {
                float t = i / (float)hz;
                float n = (float)random.NextDouble() * 2 - 1;
                float angle = t * Mathf.PI * 2;
                float click = Mathf.Exp(-t * 22) * (.38f * n + .5f * Mathf.Sin(angle * 109));
                samples[i] = name switch {
                    "scratch" => (.32f * n + .19f * Mathf.Sin(angle * (720 - 85*t))) * Mathf.Max(0, Mathf.Sin(10*t)),
                    "alarm" => .42f * Mathf.Sin(angle * 390) * Mathf.Max(0, Mathf.Sin(12*t)),
                    "chime" => .42f * Mathf.Sin(angle * (t < .35f ? 440 : t < .7f ? 554 : 659)) * Mathf.Exp(-3 * (t % .35f)),
                    "motor" => (.49f * Mathf.Sin(angle * (190 - 155*t)) + .21f * n) * (1-2*t),
                    "lock" => click + .29f * Mathf.Sin(angle * (405 + 430*t)),
                    "jumpscare" => .43f * n + .48f * Mathf.Sin(angle * (590 - 450*t)),
                    _ => click
                };
                samples[i] *= Mathf.Clamp01((seconds - t)*30);
            }
            clip = AudioClip.Create(name, samples.Length, 1, hz, false);
            clip.SetData(samples, 0);
            return clips[name] = clip;
        }

        internal static void Chime(AudioSource source) => source.PlayOneShot(Sound("chime"));
        internal static void Alarm(AudioSource source) => source.PlayOneShot(Sound("alarm"));
        internal static void Foot(AudioSource source, bool run) => source.PlayOneShot(Sound(run ? "run1" : "step3"), .6f);
        internal static void Cue(AudioSource source, Act state)
        {
            switch (state)
            {
                case Act.Impact:
                    source.PlayOneShot(Sound("pound"));
                    source.PlayOneShot(Sound("scratch"));
                    break;
                case Act.Strike: source.PlayOneShot(Sound("jumpscare"), .75f); break;
                case Act.Scan: case Act.Listen: case Act.Peek: source.PlayOneShot(Sound("step3")); break;
                case Act.Blinded: source.PlayOneShot(Sound("lock"), .7f); break;
                case Act.Windup: case Act.Reveal: case Act.Drop: case Act.Ready: source.PlayOneShot(Sound("lock")); break;
                case Act.Cue: case Act.Down: case Act.Glitch: case Act.Stall: case Act.Dead: source.PlayOneShot(Sound("motor")); break;
            }
        }
#endif
    }
}
