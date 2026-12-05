using System;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>Contextual DawnLib spawn policy for the Type-05: <see cref="SpawnWeightTable.Type05"/> by moon and interior.</summary>
    internal sealed class Type05SpawnWeights : ContextualSpawnWeights
    {
        internal Type05SpawnWeights(
            Func<float> multiplier,
            Func<string> moonOverrides,
            Action<string> logWarning)
            : base(SpawnWeightTable.Type05, "Type-05", multiplier, moonOverrides, logWarning)
        {
        }
    }
}
