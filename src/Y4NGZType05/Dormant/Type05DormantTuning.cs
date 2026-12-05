namespace Y4NGZType05
{
    /// <summary>Defaults and bounds of the dormant start: how many bodies stand and how long a wake waits.</summary>
    internal static class Type05DormantTuning
    {
        public const int DefaultBodiesLowRisk = 2;
        public const int DefaultBodiesMediumRisk = 3;
        public const int DefaultBodiesHighRisk = 4;
        public const int MinBodies = 1;
        public const int MaxBodies = 8;

        public const float DefaultWakeDelayMinMinutes = 2f;
        public const float DefaultWakeDelayMaxMinutes = 4f;
        public const float WakeDelayFloorMinutes = 0f;
        public const float WakeDelayCeilingMinutes = 10f;
    }
}
