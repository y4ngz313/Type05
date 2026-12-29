using System;
using System.Reflection;

namespace Y4NGZType05
{
    /// <summary>
    /// How much of a player's footsteps reaches the robot when they wear quiet shoes from Better Armory. The number is Better
    /// Armory's own, in the host's settings; it scales the footstep's loudness in the hearing table.
    /// </summary>
    internal static class Type05StepShare
    {
        private const string ApiType = "BetterArmory.ArmoryApparelApi";
        private const string Question = "StepNoiseShare";

        /// <summary>The first version of the API that answers the question.</summary>
        internal const int ApiVersion = 3;

        /// <summary>The question, by player slot, or null for an assembly that has no such API or an older one.</summary>
        internal static Func<int, float> Bind(Assembly armory)
        {
            Type api = armory.GetType(ApiType);
            if (!(api?.GetField("Version")?.GetRawConstantValue() is int version) || version < ApiVersion)
                return null;

            MethodInfo question = api.GetMethod(Question, new[] { typeof(int) });
            return question == null ? null : (Func<int, float>)Delegate.CreateDelegate(typeof(Func<int, float>), question);
        }

        /// <summary>The loudness of a step at this share: shoes only quieten, and an answer that is no number changes nothing.</summary>
        internal static float Loudness(float loudness, float share) =>
            float.IsNaN(share) ? loudness : loudness * Math.Clamp(share, 0f, 1f);
    }
}
