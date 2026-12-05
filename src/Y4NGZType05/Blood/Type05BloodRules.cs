using System;

namespace Y4NGZType05
{
    /// <summary>The body parts that take a blood coat; each has its own sheet. None is a part with no coat.</summary>
    internal enum Type05BloodPart : byte
    {
        None = 0,
        Armour = 1,
        Head = 2,
        GripHand = 3,
        RightLegArmour = 4,
        Innards = 5,
        RightLegInnards = 6,
    }

    /// <summary>
    /// The rules of the blood: the credit per kill, the coat and kill time the snapshot carries and when a change of them
    /// is a new credit, when the drip runs, the drip and coat clocks, where a footprint may land, which frame and strength
    /// it takes, and which material takes which sheet. Metres and seconds; none allocates.
    /// </summary>
    internal static class Type05BloodRules
    {
        private const string SheetFolder = "Assets/Y4NGZ/Type05/Source/Blood/";

        private static readonly string[] PartNames =
        {
            null, "armour", "head", "griphand", "rightlegarmour", "innards", "rightleginnards",
        };

        // Indexed by (part - 1) * MaxLevel + (level - 1).
        private static readonly string[] Sheets = BuildSheets();

        /// <summary>
        /// A kill with this serial adds one coat level, up to MaxLevel, only when the serial is newer than the last
        /// credited one. At the cap it still credits and next stays MaxLevel. A refused serial leaves next = level.
        /// </summary>
        public static bool TryCredit(byte level, int serial, int lastCreditedSerial, out byte next)
        {
            if (serial <= lastCreditedSerial)
            {
                next = level;
                return false;
            }

            next = (byte)Math.Min(level + 1, Type05BloodTuning.MaxLevel);
            return true;
        }

        /// <summary>The snapshot after a credited kill: the body's coat at level and its kill time at now.</summary>
        public static Type05State WithCredit(Type05State state, byte level, double now)
        {
            state.BloodLevel = level;
            state.BloodKillAt = now;
            return state;
        }

        /// <summary>
        /// The snapshot once the mind takes a body: that body's coat level and no kill time, so the drip and the print
        /// budget of a kill made in another body, or earlier in this one, never carry over.
        /// </summary>
        public static Type05State WithBody(Type05State state, byte level)
        {
            state.BloodLevel = level;
            state.BloodKillAt = 0.0;
            return state;
        }

        /// <summary>
        /// A change between two snapshots is a new credited kill: not the spawn's apply, the same body, and a kill time
        /// above 0 that differs from the previous one. At the cap the level stays put but the kill time still moves.
        /// </summary>
        public static bool IsNewCredit(in Type05State previous, in Type05State current, bool spawn) =>
            !spawn && previous.BodyIndex == current.BodyIndex && current.BloodKillAt > 0.0
            && !current.BloodKillAt.Equals(previous.BloodKillAt);

        /// <summary>A new credited kill that raised the coat level, which fades the new coat in.</summary>
        public static bool CoatRose(in Type05State previous, in Type05State current, bool spawn) =>
            IsNewCredit(previous, current, spawn) && current.BloodLevel > previous.BloodLevel;

        /// <summary>The phases in which the robot drips and prints: every one but Dormant, Shutdown, Dying and Dead.</summary>
        public static bool IsAwakePhase(Type05Phase phase) =>
            phase != Type05Phase.Dormant && phase != Type05Phase.Shutdown && phase != Type05Phase.Dying && phase != Type05Phase.Dead;

        /// <summary>The drip runs from the credited kill (killAt above 0) for DripSeconds, the end exclusive, while the robot is awake.</summary>
        public static bool DripLive(double killAt, double now, bool awake)
        {
            double age = now - killAt;
            return awake && killAt > 0.0 && age >= 0.0 && age < Type05BloodTuning.DripSeconds;
        }

        /// <summary>The time to the next drop at age seconds into the drip: DripIntervalStart at 0 rising evenly to DripIntervalEnd at DripSeconds, clamped.</summary>
        public static float DripInterval(double age)
        {
            float share = (float)Math.Clamp(age / Type05BloodTuning.DripSeconds, 0.0, 1.0);
            return Type05BloodTuning.DripIntervalStart * (1f - share) + Type05BloodTuning.DripIntervalEnd * share;
        }

        /// <summary>How far the new coat level has faded in at now: 0 up to start, 1 from CoatFadeSeconds on.</summary>
        public static float CoatFade(double start, double now) =>
            (float)Math.Clamp((now - start) / Type05BloodTuning.CoatFadeSeconds, 0.0, 1.0);

        /// <summary>A footprint may land on a floor ray's hit when it is flat enough (normal y at least FloorMinNormalY) and no water lies above it.</summary>
        public static bool FloorAccepts(bool hit, float normalY, bool water) =>
            hit && normalY >= Type05BloodTuning.FloorMinNormalY && !water;

        /// <summary>
        /// The same foot's last print, lastAge seconds old, is still alive and nearer to the new point than
        /// PrintSpacing, strictly. With no last print there is nothing to be close to.
        /// </summary>
        public static bool TooClose(bool hasLast, Type05Point last, float lastAge, Type05Point next)
        {
            if (!hasLast || lastAge >= Type05BloodTuning.PrintLifetime)
                return false;

            float dx = next.X - last.X;
            float dy = next.Y - last.Y;
            float dz = next.Z - last.Z;
            return dx * dx + dy * dy + dz * dz < Type05BloodTuning.PrintSpacing * Type05BloodTuning.PrintSpacing;
        }

        /// <summary>
        /// The next footprint frame from roll in [0, PrintFrames - 2]: roll itself, one higher when that would not
        /// pass last. The result is in [0, PrintFrames - 1] and never last. With last = -1 (no print yet) the result
        /// is roll, so the final frame is reachable only as a step past a previous frame.
        /// </summary>
        public static int NextFrame(int last, int roll) => roll >= last && last >= 0 ? roll + 1 : roll;

        /// <summary>
        /// A footprint's opacity: the budget left before the print, as a share of PrintsPerKill and raised to
        /// PrintStrengthExponent, times the footfall pressure, times the fade over the last PrintFadeSeconds of its
        /// life; 0 from PrintLifetime on.
        /// </summary>
        public static float PrintAlpha(int budgetBefore, float pressure, float age)
        {
            if (age >= Type05BloodTuning.PrintLifetime)
                return 0f;

            float strength = MathF.Pow(
                Math.Clamp((float)budgetBefore / Type05BloodTuning.PrintsPerKill, 0f, 1f), Type05BloodTuning.PrintStrengthExponent);
            float fade = Math.Clamp((Type05BloodTuning.PrintLifetime - age) / Type05BloodTuning.PrintFadeSeconds, 0f, 1f);
            return strength * pressure * fade;
        }

        /// <summary>The pool slot after slot; the ring wraps at PrintPoolSize.</summary>
        public static int NextSlot(int slot) => (slot + 1) % Type05BloodTuning.PrintPoolSize;

        /// <summary>
        /// The part a material name belongs to, whatever its " (Instance)" suffix. The right forearm shares the armour
        /// sheet; the right leg's parts are tested before the plain ones they contain. Cables, the brain and null are None.
        /// </summary>
        public static Type05BloodPart PartFor(string materialName)
        {
            if (materialName == null)
                return Type05BloodPart.None;

            if (Has(materialName, "Head_Default"))
                return Type05BloodPart.Head;

            if (Has(materialName, "RightForearm_Default"))
                return Type05BloodPart.Armour;

            if (Has(materialName, "GripHand_Default"))
                return Type05BloodPart.GripHand;

            if (Has(materialName, "RightLegArmour_Default"))
                return Type05BloodPart.RightLegArmour;

            if (Has(materialName, "RightLegInnards_Default"))
                return Type05BloodPart.RightLegInnards;

            if (Has(materialName, "Innards_Default"))
                return Type05BloodPart.Innards;

            return Has(materialName, "Armour_Default") ? Type05BloodPart.Armour : Type05BloodPart.None;
        }

        /// <summary>The asset path of a part's sheet at a level (1 to MaxLevel); null for None or any other level.</summary>
        public static string SheetPath(Type05BloodPart part, int level)
        {
            if (part == Type05BloodPart.None || (int)part >= PartNames.Length || level < 1 || level > Type05BloodTuning.MaxLevel)
                return null;

            return Sheets[((int)part - 1) * Type05BloodTuning.MaxLevel + level - 1];
        }

        private static bool Has(string name, string part) => name.IndexOf(part, StringComparison.Ordinal) >= 0;

        private static string[] BuildSheets()
        {
            string[] sheets = new string[(PartNames.Length - 1) * Type05BloodTuning.MaxLevel];
            for (int part = 1; part < PartNames.Length; part++)
            {
                for (int level = 1; level <= Type05BloodTuning.MaxLevel; level++)
                {
                    sheets[(part - 1) * Type05BloodTuning.MaxLevel + level - 1] = $"{SheetFolder}blood_{PartNames[part]}_{level}.png";
                }
            }

            return sheets;
        }
    }
}
