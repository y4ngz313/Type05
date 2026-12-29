using System;

namespace Y4NGZMonsters.Shared.Animation
{
    /// <summary>Where a two-bone limb ends up for one goal.</summary>
    internal readonly struct TwoBoneResult
    {
        internal readonly Vec3 Middle, End;
        /// <summary>How far the end stops from its goal, in metres; the bones never stretch.</summary>
        internal readonly float Miss;

        internal TwoBoneResult(Vec3 middle, Vec3 end, float miss)
        {
            Middle = middle;
            End = end;
            Miss = miss;
        }
    }

    /// <summary>
    /// Bends a two-bone limb (shoulder, elbow, wrist) so its end meets a goal, with the middle joint on the side a
    /// pole direction points to. A closed function of its inputs, so nothing builds up from frame to frame.
    /// </summary>
    internal static class TwoBoneReach
    {
        /// <param name="maxShare">The most of the limb's full length it may use, under 1 so it never locks straight.</param>
        internal static TwoBoneResult Solve(Vec3 start, Vec3 goal, Vec3 pole, float upper, float lower, float maxShare)
        {
            Vec3 toGoal = goal - start;
            float distance = toGoal.Length;
            Vec3 along = distance > 1e-6f ? toGoal * (1f / distance) : pole.Unit;
            float reach = Math.Clamp(distance, MathF.Abs(upper - lower) * 1.02f, (upper + lower) * maxShare);

            float foot = (upper * upper - lower * lower + reach * reach) / (2f * reach);
            float height = MathF.Sqrt(MathF.Max(upper * upper - foot * foot, 0f));
            Vec3 side = pole.Across(along).Unit;
            // A pole along the limb names no side: any one across it keeps the bone lengths.
            if (side.Length < 0.5f)
                side = (MathF.Abs(along.Z) < 0.9f ? new Vec3(0f, 0f, 1f) : new Vec3(1f, 0f, 0f)).Across(along).Unit;

            return new TwoBoneResult(start + along * foot + side * height, start + along * reach, MathF.Abs(distance - reach));
        }
    }
}
