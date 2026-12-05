namespace Y4NGZType05
{
    /// <summary>Scan node presentation for a Type-05 robot or dormant body.</summary>
    internal readonly struct Type05ScanNodeStatus
    {
        public readonly string SubText;
        public readonly int NodeType;
        public readonly bool Scannable;

        public Type05ScanNodeStatus(string subText, int nodeType, bool scannable)
        {
            SubText = subText;
            NodeType = nodeType;
            Scannable = scannable;
        }
    }

    /// <summary>
    /// Maps a Type-05 robot's phase/sense or a dormant body's mode to its HUD scan node description, color type
    /// (0 = blue info, 1 = red threat) and scannability.
    /// </summary>
    internal static class Type05ScanNodeRules
    {
        public const int NodeTypeInfo = 0;
        public const int NodeTypeDanger = 1;

        public const string StatusInactive = "STATUS: INACTIVE";
        public const string StatusOffline = "STATUS: OFFLINE";
        public const string StatusActive = "STATUS: ACTIVE";
        public const string StatusHunting = "STATUS: HUNTING";

        public static Type05ScanNodeStatus ForRobot(Type05Phase phase, Type05SensePhase sense)
        {
            switch (phase)
            {
                case Type05Phase.Dormant:
                    return new Type05ScanNodeStatus(StatusInactive, NodeTypeInfo, true);
                case Type05Phase.Shutdown:
                    return new Type05ScanNodeStatus(StatusOffline, NodeTypeInfo, true);
                case Type05Phase.Dying:
                case Type05Phase.Dead:
                    return new Type05ScanNodeStatus(StatusOffline, NodeTypeInfo, false);
                case Type05Phase.Attacking:
                    return new Type05ScanNodeStatus(StatusHunting, NodeTypeDanger, true);
                default:
                    return sense == Type05SensePhase.Hunting
                        ? new Type05ScanNodeStatus(StatusHunting, NodeTypeDanger, true)
                        : new Type05ScanNodeStatus(StatusActive, NodeTypeDanger, true);
            }
        }

        public static Type05ScanNodeStatus ForBody(Type05BodyMode mode, bool shown)
        {
            if (!shown)
                return new Type05ScanNodeStatus(StatusInactive, NodeTypeInfo, false);

            switch (mode)
            {
                case Type05BodyMode.Sleep:
                case Type05BodyMode.Resting:
                    return new Type05ScanNodeStatus(StatusInactive, NodeTypeInfo, true);
                case Type05BodyMode.Shutdown:
                    return new Type05ScanNodeStatus(StatusOffline, NodeTypeInfo, true);
                default:
                    return new Type05ScanNodeStatus(StatusOffline, NodeTypeInfo, false);
            }
        }
    }
}
