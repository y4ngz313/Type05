using System;

namespace Y4NGZType05
{
    /// <summary>Which scan the state shows: none, the verify's, or a search inspect's.</summary>
    internal enum Type05ScanMode : byte
    {
        None = 0,
        Verify = 1,
        Search = 2,
    }

    /// <summary>One scan: its mode, its start on the server clock and its movie. The same movie with another mode or start is another scan.</summary>
    internal readonly struct Type05ScanKey : IEquatable<Type05ScanKey>
    {
        public readonly Type05ScanMode Mode;
        public readonly double Start;
        public readonly byte Movie;

        public Type05ScanKey(Type05ScanMode mode, double start, byte movie)
        {
            Mode = mode;
            Start = start;
            Movie = movie;
        }

        public bool Equals(Type05ScanKey other) => Mode == other.Mode && Start.Equals(other.Start) && Movie == other.Movie;

        public override bool Equals(object obj) => obj is Type05ScanKey other && Equals(other);

        public override int GetHashCode() => ((int)Mode * 397 ^ Movie) * 397 ^ Start.GetHashCode();
    }

    /// <summary>
    /// The scan projection's rules: the host's movie and cue, the light's numbers from the addon for each mode, and the
    /// gate every machine and every decoder callback reads from the state and the server clock. The verify's scan shows
    /// from its verify start for ScanSeconds; a search inspect's from its search scan start for SearchScanSeconds, the
    /// movie's length. Each shows at movie time now minus start, never stretched or looped.
    /// </summary>
    internal static class Type05ScanPlan
    {
        /// <summary>The two scan movies, 90 frames at 30000/1001 fps (entities/npc_routine_type05/init.lua:82-87).</summary>
        public const int MovieCount = 2;
        public const int MovieFrames = 90;
        public const double FramesPerSecond = 30000.0 / 1001.0;

        /// <summary>One source frame: the most a shown frame may be off the clock's frame.</summary>
        public const double FrameSeconds = 1001.0 / 30000.0;

        /// <summary>A search inspect's scan shows for the movie's 90 frames, 3.003 s (entities/npc_routine_type05/init.lua:82-88).</summary>
        public const double SearchScanSeconds = MovieFrames * FrameSeconds;

        /// <summary>The verify's light reach: hunt_scan.far, 393.7 u (routine_type05/projector_data.lua:1).</summary>
        public static readonly float RangeMetres = Type05BodyTuning.Metres(393.7007874015748f);

        /// <summary>A search inspect's light reach: search.far, 472.44 u (projector_data.pretty.lua:8-12).</summary>
        public static readonly float SearchRangeMetres = Type05BodyTuning.Metres(472.4409448818898f);

        /// <summary>The shadows' near plane: the projector's near clip, 12 u (routine_type05/client_projector.lua:129).</summary>
        public static readonly float ShadowNearPlaneMetres = Type05BodyTuning.Metres(12f);

        /// <summary>The full angle of the verify's square picture: hunt_scan.fov (routine_type05/projector_data.lua:1).</summary>
        public const float SpotAngle = 120f;

        /// <summary>The full angle of a search inspect's square picture: search.fov (projector_data.pretty.lua:8-12).</summary>
        public const float SearchSpotAngle = 90f;

        /// <summary>The verify's light colour: hunt_scan.color (routine_type05/projector_data.lua:1).</summary>
        public const byte Red = 255;
        public const byte Green = 0;
        public const byte Blue = 91;

        /// <summary>A search inspect's light colour: search.color (projector_data.pretty.lua:8-12).</summary>
        public const byte SearchRed = 255;
        public const byte SearchGreen = 138;
        public const byte SearchBlue = 189;

        /// <summary>
        /// HDRP lumens per unit of the addon's brightness: a port calibration, since the addon's brightness has no
        /// photometric equivalent (routine_type05/projector_data.lua:1).
        /// </summary>
        public const float LumensPerBrightness = 1000f;

        /// <summary>HDRP volumetric fog scatter dimmers for verify and search scan spotlights.</summary>
        public const float VerifyVolumetricDimmer = 0.85f;
        public const float SearchVolumetricDimmer = 0.65f;

        /// <summary>Short-range unshadowed emitter point light at the scanner lens so the scanner glows as a light source.</summary>
        public const float VerifySourceLumens = 350f;
        public const float SearchSourceLumens = 260f;
        public const float SourceLightRangeMetres = 2.2f;

        /// <summary>Lens flare billboard diameter in metres and volumetric beam frustum sizing.</summary>
        public const float VerifyFlareScale = 0.36f;
        public const float SearchFlareScale = 0.28f;
        public const float MinBeamLengthMetres = 0.45f;
        public const float BeamHalfSpanFactor = 0.72f;

        /// <summary>Half-width of the volumetric scan beam mesh at distance lengthMetres for spotAngleDegrees.</summary>
        public static float BeamHalfSpan(float lengthMetres, float spotAngleDegrees)
        {
            if (!float.IsFinite(lengthMetres) || !float.IsFinite(spotAngleDegrees) || lengthMetres <= 0f || spotAngleDegrees <= 0f)
                return 0f;

            float halfRadians = Math.Clamp(spotAngleDegrees, 1f, 160f) * 0.5f * (MathF.PI / 180f);
            return lengthMetres * MathF.Tan(halfRadians) * BeamHalfSpanFactor;
        }

        /// <summary>The scan sample lines go out as movie time crosses SampleFirst, then every SampleStep, SampleCount times.</summary>
        public const int SampleCount = 3;
        public const double SampleFirst = 0.5;
        public const double SampleStep = 1.0;

        // Movie n plays cue n (entities/npc_routine_type05/init.lua:87).
        private static readonly string[] CueNames = { "T5_Scan_1", "T5_Scan_2" };

        // The projector's start notify of inspect_01, inspect_02 and inspect_03 in clip seconds (animation_data.pretty.lua:159-192).
        private static readonly float[] SearchStarts = { 0.5774399f, 0.338732f, 0.4921236f };

        /// <summary>The host's movie for a new scan: 1 or 2, uniformly.</summary>
        public static byte PickMovie(Random random) => (byte)(1 + random.Next(MovieCount));

        /// <summary>The scan sound of a movie.</summary>
        public static string CueName(byte movie) => CueNames[movie - 1];

        /// <summary>When an inspect clip's scan starts, in clip seconds: its projector start notify.</summary>
        public static float SearchStartOffset(Type05Clip clip) => SearchStarts[clip - Type05Clip.Inspect1];

        /// <summary>
        /// The scan the state's sense holds: Verify while verifying, Search while searching in the Inspecting phase with a
        /// search scan start above 0, else None.
        /// </summary>
        public static Type05ScanMode Mode(in Type05State state)
        {
            if (state.SensePhase == Type05SensePhase.Verifying)
                return Type05ScanMode.Verify;
            return state.SensePhase == Type05SensePhase.Searching && state.Phase == Type05Phase.Inspecting && state.SearchScanStartTime > 0.0
                ? Type05ScanMode.Search
                : Type05ScanMode.None;
        }

        /// <summary>The state's scan: its mode, the start that mode reads and the movie; the default key for None.</summary>
        public static Type05ScanKey Key(in Type05State state)
        {
            switch (Mode(state))
            {
                case Type05ScanMode.Verify:
                    return new Type05ScanKey(Type05ScanMode.Verify, state.VerifyStartTime, state.ScanMovie);
                case Type05ScanMode.Search:
                    return new Type05ScanKey(Type05ScanMode.Search, state.SearchScanStartTime, state.ScanMovie);
                default:
                    return default;
            }
        }

        /// <summary>How long a scan of the mode shows: ScanSeconds for a verify, SearchScanSeconds for a search inspect.</summary>
        public static double Seconds(Type05ScanMode mode) => mode == Type05ScanMode.Search ? SearchScanSeconds : Type05SensesTuning.ScanSeconds;

        /// <summary>The mode as the scan log lines print it.</summary>
        public static string ModeName(Type05ScanMode mode) => mode == Type05ScanMode.Verify ? "verify" : mode == Type05ScanMode.Search ? "search" : "none";

        /// <summary>
        /// The scan's movie time now, now minus its start: true only while the robot is spawned, the state holds a scan
        /// (Mode) with a movie, a finite brightness above 0 and a finite look point, and the movie time lies in
        /// [0, Seconds(mode)). A verify's grace after it is dark.
        /// </summary>
        public static bool MovieTime(in Type05State state, bool spawned, double now, out double movieTime)
        {
            Type05ScanKey scan = Key(state);
            movieTime = now - scan.Start;
            return Holds(state, spawned, scan.Mode) && movieTime >= 0.0 && movieTime < Seconds(scan.Mode);
        }

        /// <summary>A scan the state holds whose start this machine's server clock has not reached yet.</summary>
        public static bool Ahead(in Type05State state, bool spawned, double now)
        {
            Type05ScanKey scan = Key(state);
            return Holds(state, spawned, scan.Mode) && now < scan.Start;
        }

        /// <summary>The state holds the scan.</summary>
        public static bool SameScan(in Type05State state, in Type05ScanKey scan) => Key(state).Equals(scan);

        /// <summary>A step for the scan may go on: the state still holds that scan and it shows now.</summary>
        public static bool Proceeds(in Type05State state, bool spawned, double now, in Type05ScanKey scan, out double movieTime)
        {
            return MovieTime(state, spawned, now, out movieTime) && SameScan(state, scan);
        }

        /// <summary>
        /// Why the scan stops now: "replaced" by a newer scan that still shows or is ahead; while the state still holds
        /// it, "grace" once a verify's movie time reached ScanSeconds and "window" once a search inspect's reached
        /// SearchScanSeconds; else "state-ended".
        /// </summary>
        public static string EndReason(in Type05State state, bool spawned, double now, in Type05ScanKey scan)
        {
            if (!SameScan(state, scan))
            {
                Type05ScanKey current = Key(state);
                return Holds(state, spawned, current.Mode) && now - current.Start < Seconds(current.Mode) ? "replaced" : "state-ended";
            }

            if (!spawned || now - scan.Start < Seconds(scan.Mode))
                return "state-ended";
            return scan.Mode == Type05ScanMode.Verify ? "grace" : "window";
        }

        /// <summary>The source frame at a movie time.</summary>
        public static long Frame(double movieTime) => (long)Math.Floor(movieTime * FramesPerSecond);

        /// <summary>A decoded frame is in step when it is within one frame of the clock's frame.</summary>
        public static bool InStep(long shownFrame, double movieTime) => shownFrame >= 0 && Math.Abs(shownFrame - Frame(movieTime)) <= 1;

        /// <summary>How many sample times movie time has reached, 0 to SampleCount.</summary>
        public static int SamplesDue(double movieTime)
        {
            if (!(movieTime >= SampleFirst))
                return 0;
            return (int)Math.Min(SampleCount, Math.Floor((movieTime - SampleFirst) / SampleStep) + 1.0);
        }

        // Everything the scan of the mode needs but the clock.
        private static bool Holds(in Type05State state, bool spawned, Type05ScanMode mode)
        {
            return spawned
                && mode != Type05ScanMode.None
                && state.ScanMovie >= 1 && state.ScanMovie <= MovieCount
                && float.IsFinite(state.ScanBrightness) && state.ScanBrightness > 0f
                && state.HasLookTarget
                && Type05SightObservation.Finite(new Type05Point(state.LookX, state.LookY, state.LookZ));
        }
    }
}
