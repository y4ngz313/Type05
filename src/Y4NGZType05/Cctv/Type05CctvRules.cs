using System.Globalization;

namespace Y4NGZType05
{
    /// <summary>Where a body's feed hangs: the body's own Head marker or the eye of the robot standing in its place.</summary>
    internal enum Type05CctvRoot : byte
    {
        BodyHead = 0,
        RobotEye = 1,
    }

    /// <summary>
    /// What one body's feed shows: the state word, its plate tone (one of LethalCCTV's tone strings), whether the signal
    /// is lost, and the slot of the player the target box frames, or Type05State.NoTarget for none.
    /// </summary>
    internal readonly struct Type05CctvView
    {
        public readonly string Word;
        public readonly string Tone;
        public readonly bool SignalLost;
        public readonly int TargetSlot;

        public Type05CctvView(string word, string tone, bool signalLost, int targetSlot)
        {
            Word = word;
            Tone = tone;
            SignalLost = signalLost;
            TargetSlot = targetSlot;
        }
    }

    /// <summary>
    /// The TYPE-05 CCTV feeds, decided alike on every machine from replicated state: one feed per dormant body, labelled
    /// T05 UNIT n with n the body index plus 1. A feed hangs at the robot's eye while a live robot names its body, else at
    /// the body's own Head. Its word, tone, signal and target follow the robot's phase and sense while the robot names
    /// the body, else the body's mode.
    /// </summary>
    internal static class Type05CctvRules
    {
        /// <summary>LethalCCTV's style name for the TYPE-05 machine-vision look.</summary>
        public const string Style = "type05";

        public const string ToneDim = "dim";
        public const string ToneWarning = "warning";
        public const string ToneAlert = "alert";

        public const string WordDormant = "DORMANT";
        public const string WordWaking = "WAKING";
        public const string WordHunting = "HUNTING";
        public const string WordShutdown = "SHUTDOWN";
        public const string WordActive = "ACTIVE";

        private const string LabelPrefix = "T05 UNIT ";

        private static readonly Type05CctvView Dormant = new Type05CctvView(WordDormant, ToneDim, false, Type05State.NoTarget);
        private static readonly Type05CctvView Waking = new Type05CctvView(WordWaking, ToneWarning, false, Type05State.NoTarget);
        private static readonly Type05CctvView Offline = new Type05CctvView(WordShutdown, ToneDim, true, Type05State.NoTarget);
        private static readonly Type05CctvView Active = new Type05CctvView(WordActive, ToneDim, false, Type05State.NoTarget);

        /// <summary>The feed label of body index: T05 UNIT and the index plus 1.</summary>
        public static string Label(int bodyIndex) => LabelPrefix + (bodyIndex + 1).ToString(CultureInfo.InvariantCulture);

        /// <summary>A live robot whose state names robotBodyIndex stands in body bodyIndex's place.</summary>
        public static bool Names(int bodyIndex, bool robotLive, int robotBodyIndex) =>
            robotLive && bodyIndex != Type05State.NoBody && robotBodyIndex == bodyIndex;

        /// <summary>The robot's eye while a live robot names the body, else the body's own Head.</summary>
        public static Type05CctvRoot RootFor(int bodyIndex, bool robotLive, int robotBodyIndex) =>
            Names(bodyIndex, robotLive, robotBodyIndex) ? Type05CctvRoot.RobotEye : Type05CctvRoot.BodyHead;

        /// <summary>
        /// The view of body bodyIndex in mode. Named by the live robot: DORMANT while it is dormant, WAKING in the warning
        /// tone while it wakes, SHUTDOWN with the signal lost while it is shut down, dying or dead, else HUNTING in the
        /// alert tone with its target slot while it hunts and ACTIVE otherwise. Any other body: SHUTDOWN with the signal
        /// lost when shut down or destroyed, else DORMANT.
        /// </summary>
        public static Type05CctvView ViewFor(int bodyIndex, bool robotLive, in Type05State robot, Type05BodyMode mode)
        {
            if (!Names(bodyIndex, robotLive, robot.BodyIndex))
                return mode == Type05BodyMode.Shutdown || mode == Type05BodyMode.Destroyed ? Offline : Dormant;

            switch (robot.Phase)
            {
                case Type05Phase.Dormant:
                    return Dormant;
                case Type05Phase.Waking:
                    return Waking;
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                case Type05Phase.Dead:
                    return Offline;
                default:
                    return robot.SensePhase == Type05SensePhase.Hunting
                        ? new Type05CctvView(WordHunting, ToneAlert, false, robot.TargetSlot)
                        : Active;
            }
        }

        /// <summary>The one line the bridge logs at its first resolve: whether it bound, LethalCCTV's version (- when not listed) and why.</summary>
        public static string LogLine(bool resolved, string version, string reason) =>
            $"[Type05] cctv bridge resolved {(resolved ? 1 : 0)} lethalcctv {(string.IsNullOrEmpty(version) ? "-" : version)} reason {reason ?? "ok"}";
    }
}
