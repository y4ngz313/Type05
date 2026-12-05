using System;
using UnityEngine;

namespace Y4NGZType05
{
    /// <summary>
    /// The four victim clips the vanilla player body plays, loaded from the bundle once and checked: each is present, not legacy
    /// and as long as the plan expects within half a frame. Ready stays false, and no victim clip plays this session, when any
    /// fails; the hold still pins the body.
    /// </summary>
    internal static class Type05VictimClips
    {
        private const string ClipDir = "assets/y4ngz/type05/victim/";

        /// <summary>The played clips are Type05VictimClip 1 to Count.</summary>
        internal const int Count = (int)Type05VictimClip.Kill;

        // Indexed by Type05VictimClip; None stays null.
        private static readonly AnimationClip[] Clips = new AnimationClip[Count + 1];

        internal static bool Ready { get; private set; }

        internal static void Load(AssetBundle bundle)
        {
            bool loaded = Load(bundle, Type05VictimClip.GrabStart, "grab_start_01", Type05VictimPlan.GrabStartSeconds);
            loaded &= Load(bundle, Type05VictimClip.GrabStartLow, "grab_start_01_low", Type05VictimPlan.GrabStartSeconds);
            loaded &= Load(bundle, Type05VictimClip.Kill, "t5_kill_01", Type05VictimPlan.KillSeconds);
            loaded &= Load(bundle, Type05VictimClip.GrabEnd, "grab_end_01", Type05VictimPlan.FlightSeconds);
            Ready = loaded;
        }

        internal static AnimationClip Get(Type05VictimClip clip) => Clips[(int)clip];

        private static bool Load(AssetBundle bundle, Type05VictimClip slot, string name, float seconds)
        {
            AnimationClip clip = bundle.LoadAsset<AnimationClip>(ClipDir + name + ".anim");
            string reason = clip == null ? "the bundle has no such clip"
                : clip.legacy ? "the clip is legacy"
                : !(clip.frameRate > 0f) ? "the clip has no frame rate"
                : Math.Abs(clip.length - seconds) > 0.5f / clip.frameRate
                    ? FormattableString.Invariant($"the clip lasts {clip.length:F4} s, not {seconds:F4} s within half a frame")
                : null;
            if (reason != null)
            {
                Plugin.Log.LogError($"[Type05] victim clip {name} not loaded, the victim body plays no clip this session: {reason}");
                return false;
            }

            Clips[(int)slot] = clip;
            return true;
        }
    }
}
