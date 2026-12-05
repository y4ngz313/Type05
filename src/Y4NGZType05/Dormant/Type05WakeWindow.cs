namespace Y4NGZType05
{
    /// <summary>The span after landing in which the earliest wake time is picked, in seconds.</summary>
    internal readonly struct Type05WakeWindow
    {
        public readonly double MinSeconds;
        public readonly double MaxSeconds;

        private Type05WakeWindow(double minSeconds, double maxSeconds)
        {
            MinSeconds = minSeconds;
            MaxSeconds = maxSeconds;
        }

        /// <summary>
        /// A non-finite or negative bound counts as 0; the pair is put in ascending order here, so a
        /// minimum above the maximum reads as the sorted pair.
        /// </summary>
        public static Type05WakeWindow FromMinutes(float first, float second)
        {
            double a = Sanitize(first);
            double b = Sanitize(second);
            return a <= b
                ? new Type05WakeWindow(a * 60.0, b * 60.0)
                : new Type05WakeWindow(b * 60.0, a * 60.0);
        }

        private static double Sanitize(float minutes)
        {
            return float.IsNaN(minutes) || float.IsInfinity(minutes) || minutes < 0f ? 0.0 : minutes;
        }
    }
}
