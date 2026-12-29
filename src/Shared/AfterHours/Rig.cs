using System.Collections.Generic;
using UnityEngine;

namespace AfterHours
{
    internal sealed class Rig
    {
        private static readonly Dictionary<string, Material> paint = new();
        private static readonly string[] Names = { "Freddy", "Bonnie", "Chica", "Foxy", "Mangle", "Fredbear", "Springtrap" };
        internal readonly Transform Root;
        private readonly Transform body;
        private readonly Animation actor;
#if ENSEMBLE
        private readonly ClassicMotion motion;
        private readonly ClassicAudio audio;
        internal readonly FoxyAttackPose Foxy;
        private float stopped;
        private bool parked;
        private bool stepReady;
        private bool lastRun;
        private double poseStart;
        private double started = double.NaN;
        private bool booting;
        private Color glow;
        private float lit = -1;
        internal ClassicPose Displayed => motion.Displayed;
        internal Vector3 BasePosition => body.position;
        internal Transform SparkBone(int slot) => motion.SparkBone(slot);
        internal void PounceSound(double start, float age, bool station) => audio.Pounce(start, age, station);
        internal void BiteSound() => audio.Bite();
        internal void Release()
        {
            audio.Release();
            motion.Release();
            foreach (var eye in eyes) if (eye) StageProps.Dispose(eye);
        }

        // The game ships only the HDRP keyword sets vanilla uses. Any other set silently picks
        // the nearest one it has. The old eyes asked for such a set and drew as flat white discs.
        private static Material Surface(string id, string key, Transform slot)
        {
            var mat = new Material(Shader.Find("HDRP/Lit")) { name = id };
            mat.SetTexture("_BaseColorMap", Plugin.Assets.LoadAsset<Texture2D>(key));
            var keywords = new List<string> { "_DISABLE_SSR_TRANSPARENT", "_NORMALMAP_TANGENT_SPACE" };
            foreach (Transform map in slot)
            {
                var parts = map.name.Split(':');
                mat.SetTexture(parts[0], Plugin.Assets.LoadAsset<Texture2D>(parts[1]));
                keywords.Add(parts[0] switch {
                    "_NormalMap" => "_NORMALMAP",
                    "_MaskMap" => "_MASKMAP",
                    _ => "_EMISSIVE_COLOR_MAP"
                });
            }
            mat.shaderKeywords = keywords.ToArray();
            return mat;
        }
#else
        private readonly NightmareMotion motion;
        private readonly AudioSource voice;
        private double started;
#endif
        private readonly Material[] eyes;
        private readonly int role;
        private Act previous;
        private int lastStep;
        private Vector3 lastPosition;
        private float distance;

        internal Rig(Transform root, int role)
        {
            Root = root;
            this.role = role;
            body = root.Find("Body");
            actor = body.Find(Names[role]).GetComponent<Animation>();
#if ENSEMBLE
            body.localScale = Vector3.one * ShowSet.Scale(role);
            motion = new ClassicMotion(role, actor);
            if (role == 3) Foxy = new FoxyAttackPose(body, actor.GetComponent<SkinnedMeshRenderer>().bones);
            audio = new ClassicAudio(root, role);
#else
            motion = new NightmareMotion(role, body, actor);
#endif
            var lenses = new List<Material>();
            foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var materials = new Material[skin.sharedMesh.subMeshCount];
                foreach (Transform child in skin.transform)
                {
                    if (!child.name.StartsWith("Slot")) continue;
                    var parts = child.name.Split('_');
                    int index = int.Parse(parts[0].Substring(4));
                    string key = parts[1] + "_" + parts[2];
#if ENSEMBLE
                    string id = key;
                    foreach (Transform map in child) id += " " + map.name;
                    bool eye = parts[3] == "Eye";
                    Material mat;
                    if (eye)
                    {
                        // Each performer lights its own eyes, so this one is never shared.
                        mat = Surface(id, key, child);
                        mat.SetColor("_BaseColor", new Color(.62f, .62f, .6f));
                        mat.SetFloat("_Smoothness", .4f);
                    }
                    else if (!paint.TryGetValue(id, out mat) || !mat)
                        paint[id] = mat = Surface(id, key, child);
#else
                    bool eye = child.name.ToLowerInvariant().Contains("eye");
                    if (!paint.TryGetValue(key, out var mat) || !mat)
                    {
                        var map = Plugin.Assets.LoadAsset<Texture2D>(key);
                        mat = new Material(Shader.Find("HDRP/Lit")) { name = key };
                        mat.SetTexture("_BaseColorMap", map);
                        mat.SetFloat("_Smoothness", eye ? .72f : .28f);
                        if (eye)
                        {
                            mat.EnableKeyword("_EMISSIVE_COLOR_MAP");
                            mat.SetTexture("_EmissiveColorMap", map);
                        }
                        paint[key] = mat;
                    }
#endif
                    if (eye) lenses.Add(mat);
                    materials[index] = mat;
                }
                skin.sharedMaterials = materials;
            }
            eyes = lenses.ToArray();
#if !ENSEMBLE
            voice = root.gameObject.AddComponent<AudioSource>();
            voice.playOnAwake = false;
            voice.spatialBlend = 1;
            voice.rolloffMode = AudioRolloffMode.Linear;
            voice.maxDistance = 19;
#endif
            lastPosition = root.position;
        }

#if ENSEMBLE
        internal void Pose(Act state, double start, double now, ClassicPose held = default,
            float phase = float.NaN, bool discontinuous = false, bool? parkedOverride = null,
            GazeKind gaze = GazeKind.None, Vector3 gazePoint = default, float restartScan = 0)
#else
        internal void Pose(Act state, double start, double now, float roof = 0, float amount = 0)
#endif
        {
            float t = Mathf.Max(0, (float)(now - start));
#if ENSEMBLE
            bool music = Rules.OpeningMusic(role, state, t);
            bool run = ClassicPlayback.Running(state);
            bool hasPhase = !float.IsNaN(phase) && !float.IsInfinity(phase);
            bool first = double.IsNaN(started);
            // Latched on the first pose, so a late arrival and later curtain calls never replay it.
            bool boots = ClassicPlayback.Booting(role, state, t);
            if (first) booting = boots;
            else if (!boots) booting = false;
#else
            bool music = false;
            bool run = Rules.Running(state);
#endif
            bool shut = state == Act.Down || state == Act.Dead || state == Act.Dormant;
            bool glitch = Rules.Stunned(state) || state == Act.Stall;
            bool wind = state == Act.Alert || state == Act.Chase || state == Act.Windup || state == Act.Reveal || state == Act.Drop;
            if (previous != state || started != start)
            {
#if ENSEMBLE
                if (!hasPhase)
                {
                    // Fallback when driven without authoritative phase (dormant rigs or external callers).
                    bool pausedWalk = (previous == Act.StepOff && state == Act.Held) ||
                        (previous == Act.Held && state == Act.StepOff);
                    if (!pausedWalk && (first || !ClassicPlayback.Moving(previous) || !ClassicPlayback.Moving(state) ||
                        run != ClassicPlayback.Running(previous)))
                    {
                        distance = 0;
                        lastStep = ClassicPlayback.Footfall(role, run, 0);
                    }
                }
                if (first) lastPosition = Root.position;
                stopped = 0;
                parked = false;
                poseStart = start;
#endif
                started = start;
                previous = state;
#if ENSEMBLE
                var alert = new Color(2.2f, .05f, .013f);
                float song = .08f, awake = .45f;
                // The opening plays under full stage light, so the eyes stay low from the first second to the last.
                bool low = role < 3 && state == Act.Play;
                glow = shut || glitch || state == Act.Held ? Color.black :
                    wind ? alert : Color.white * (low ? song : awake);
                lit = -1;
#else
                var alert = new Color(7, .15f, .04f);
                float song = .23f, awake = 2;
                foreach (var eye in eyes)
                    eye.SetColor("_EmissiveColor", shut || glitch || state == Act.Held ? Color.black :
                        wind ? alert : Color.white * (music ? song : awake));
#endif
                body.gameObject.SetActive(state != Act.Hidden);
#if !ENSEMBLE
                voice.Stop();
                voice.loop = false;
                voice.maxDistance = state == Act.Impact ? 42 : 19;
                if (t < .5f && state != Act.Impact)
                {
                    voice.volume = 1;
                    Score.Cue(voice, state);
                }
#endif
            }

#if ENSEMBLE
            float restart = ClassicPlayback.RestartAge(role, state, t);
            bool lookingBack = state == Act.Held && gaze == GazeKind.Lens;
            float level = restart >= 0 ? ClassicPlayback.BootGlow(restart) :
                lookingBack ? 1f : state == Act.Held ? 0f : booting ? ClassicPlayback.BootGlow(t) : 1f;
            if (level != lit)
            {
                lit = level;
                Color shade = restart >= 0 || lookingBack ? Color.white * .45f : glow;
                foreach (var eye in eyes) eye.SetColor("_EmissiveColor", shade * level);
            }
            audio.Sync(state, start, now, music);
            Vector3 delta = Root.position - lastPosition;
            lastPosition = Root.position;
            bool travels = ClassicPlayback.Moving(state);
            float prevDistance = distance;
            float moved = 0f;
            if (hasPhase)
            {
                distance = Mathf.Max(0f, phase);
                if (travels && !discontinuous && !first)
                    moved = Mathf.Max(0f, distance - prevDistance);
            }
            else if (travels)
            {
                delta.y = 0;
                moved = delta.magnitude;
                if (!discontinuous && !first && moved < 2f) distance += moved;
            }
            if (state != Act.Warning)
            {
                stopped = 0;
                parked = false;
                poseStart = start;
            }
            else if (parkedOverride.HasValue)
            {
                bool nextParked = parkedOverride.Value;
                if (nextParked != parked)
                {
                    parked = nextParked;
                    poseStart = first ? start : now;
                }
            }
            else
            {
                stopped = moved < .001f ? stopped + Time.deltaTime : 0;
                if (stopped >= .18f)
                {
                    if (!parked)
                    {
                        parked = true;
                        poseStart = now;
                    }
                }
                else if (parked)
                {
                    parked = false;
                    poseStart = now;
                }
            }
            if (travels)
            {
                int step = ClassicPlayback.Footfall(role, run, distance);
                bool seed = first || discontinuous || !stepReady || lastRun != run || distance < prevDistance - 1e-4f;
                if (!seed && step > lastStep && !parked && distance > prevDistance + 1e-4f)
                    audio.Foot(run);
                lastStep = step;
                lastRun = run;
                stepReady = true;
            }
            else
            {
                stepReady = false;
            }
            if (role < 3 && Hall.Live)
            {
                var p = Hall.Live.transform.InverseTransformPoint(Root.position);
                body.localPosition = Vector3.up * Hall.Live.Geometry.Rise(p.x, p.y, p.z);
            }
            // A short route can reach the porch before the alarm has played out.
            // Keep the host decision on its clock and let Foxy wait on planted feet.
            if (parked) motion.Sample(Act.Ready, poseStart, now, distance);
            else motion.Sample(state, poseStart, now, distance, held, Hall.Live ? Hall.Live.transform : null,
                gaze, gazePoint, restartScan);
            audio.Drive(state, motion.Displayed.Clip, motion.JointSpeed);
#else
            float moved = Vector3.Distance(lastPosition, Root.position);
            lastPosition = Root.position;
            if (moved < 2) distance += moved;
            int step = Mathf.FloorToInt(distance / (run ? 1.15f : .72f));
            if (lastStep != step && state != Act.Hidden) Score.Foot(voice, run);
            lastStep = step;
            motion.Sample(state, t, distance, roof, amount);
#endif
        }
    }
}
