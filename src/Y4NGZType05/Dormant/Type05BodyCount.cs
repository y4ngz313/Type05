using System;

namespace Y4NGZType05
{
    internal enum Type05RiskBand : byte
    {
        Low = 0,
        Medium = 1,
        High = 2,
    }

    /// <summary>How many dormant bodies a round stands, by the moon's risk label.</summary>
    internal static class Type05BodyCount
    {
        /// <summary>
        /// D and C are Low, B and A are Medium, a label made only of S (S, SS, S+, S++) is High; anything else,
        /// including an empty label, is Medium. Case, surrounding whitespace and trailing + or - do not matter.
        /// </summary>
        public static Type05RiskBand Band(string riskLabel)
        {
            int start = 0;
            int end = riskLabel == null ? 0 : riskLabel.Length;
            while (start < end && char.IsWhiteSpace(riskLabel[start]))
            {
                start++;
            }

            while (end > start && char.IsWhiteSpace(riskLabel[end - 1]))
            {
                end--;
            }

            while (end > start && (riskLabel[end - 1] == '+' || riskLabel[end - 1] == '-'))
            {
                end--;
            }

            while (end > start && char.IsWhiteSpace(riskLabel[end - 1]))
            {
                end--;
            }

            int length = end - start;
            if (length == 0)
            {
                return Type05RiskBand.Medium;
            }

            if (length == 1)
            {
                switch (char.ToUpperInvariant(riskLabel[start]))
                {
                    case 'D':
                    case 'C':
                        return Type05RiskBand.Low;
                    case 'B':
                    case 'A':
                        return Type05RiskBand.Medium;
                }
            }

            for (int i = start; i < end; i++)
            {
                if (char.ToUpperInvariant(riskLabel[i]) != 'S')
                {
                    return Type05RiskBand.Medium;
                }
            }

            return Type05RiskBand.High;
        }

        /// <summary>0 when the creature is off or its spawn weight is 0 or below; otherwise the configured count for the band.</summary>
        public static int For(string riskLabel, bool enabled, int spawnWeight, int lowCount, int mediumCount, int highCount)
        {
            if (!enabled || spawnWeight <= 0)
            {
                return 0;
            }

            int count;
            switch (Band(riskLabel))
            {
                case Type05RiskBand.Low:
                    count = lowCount;
                    break;
                case Type05RiskBand.High:
                    count = highCount;
                    break;
                default:
                    count = mediumCount;
                    break;
            }

            return Math.Max(0, count);
        }

        /// <summary>
        /// Resolves the effective moon spawn weight from the runtime level.Enemies list:
        /// returns 0 when Type-05 is absent or its highest matching rarity is 0 or below;
        /// otherwise returns dawnWeight when positive, else the runtime rarity.
        /// </summary>
        public static int LevelWeight(bool foundInLevel, int maxMatchedRarity, int dawnWeight)
        {
            if (!foundInLevel || maxMatchedRarity <= 0)
            {
                return 0;
            }

            return dawnWeight > 0 ? dawnWeight : maxMatchedRarity;
        }
    }
}
