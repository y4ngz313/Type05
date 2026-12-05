using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>Both feet at one moment of a walk cycle, in the robot's root frame, metres, Y up.</summary>
    internal readonly struct Type05FootSample
    {
        public readonly Type05Point Left;
        public readonly Type05Point Right;

        public Type05FootSample(Type05Point left, Type05Point right)
        {
            Left = left;
            Right = right;
        }
    }

    /// <summary>The walk clip's clock: a phase in cycles, 0 to 1, that follows the distance the robot covers.</summary>
    internal static class Type05WalkPhase
    {
        /// <summary>
        /// The cycles one frame covers, unwrapped, after covering distance planar metres and turning turnedDeg in dt
        /// seconds: one cycle per stride, or, turning at TurnStepFloorRate or faster, one cycle per
        /// TurnStepDegreesPerCycle capped at TurnStepCycleScale x dt / clipLength, whichever steps further.
        /// </summary>
        public static float Step(float distance, float stride, float turnedDeg, float dt, float clipLength)
        {
            float step = stride > 0f ? distance / stride : 0f;
            float turned = Math.Abs(turnedDeg);
            if (dt > 0f && turned / dt >= Type05BodyTuning.TurnStepFloorRate)
            {
                float turnStep = Math.Min(turned / Type05BodyTuning.TurnStepDegreesPerCycle, Type05BodyTuning.TurnStepCycleScale * dt / clipLength);
                step = Math.Max(step, turnStep);
            }

            return step;
        }

        /// <summary>The phase after step more cycles: wrapped into [0, 1) for a looping clip, held in [0, 1] for one that plays once.</summary>
        public static float Advance(float phase, float step, bool loops) => loops ? Wrap(phase + step) : Clamp(phase + step);

        /// <summary>
        /// The support foot's planar travel over one cycle: samples spread evenly over the cycle, the last equal to the
        /// first; for each step the lower foot at its start carries the robot. 0 for fewer than 2 samples.
        /// </summary>
        public static float MeasureStride(IReadOnlyList<Type05FootSample> samples)
        {
            float sumX = 0f;
            float sumZ = 0f;
            for (int i = 0; i + 1 < samples.Count; i++)
            {
                bool left = samples[i].Left.Y <= samples[i].Right.Y;
                Type05Point from = left ? samples[i].Left : samples[i].Right;
                Type05Point to = left ? samples[i + 1].Left : samples[i + 1].Right;
                sumX += to.X - from.X;
                sumZ += to.Z - from.Z;
            }

            return MathF.Sqrt(sumX * sumX + sumZ * sumZ);
        }

        /// <summary>The phase an anchor at anchorTime predicts at now: wrapped for a looping clip, held in [0, 1] for one that plays once.</summary>
        public static float Predict(float anchorPhase, double anchorTime, float rate, double now, bool loops)
        {
            double phase = anchorPhase + rate * (now - anchorTime);
            return loops ? Wrap((float)(phase % 1.0)) : Clamp((float)phase);
        }

        /// <summary>How far phase a leads phase b, in cycles, -0.5 to below 0.5.</summary>
        public static float Error(float a, float b)
        {
            float error = a - b;
            return error - MathF.Floor(error + 0.5f);
        }

        /// <summary>The local phase is more than WalkAnchorTolerance cycles off the predicted one.</summary>
        public static bool AnchorStale(float local, float predicted)
        {
            return Math.Abs(Error(local, predicted)) > Type05BodyTuning.WalkAnchorTolerance;
        }

        private static float Wrap(float phase)
        {
            float wrapped = phase - MathF.Floor(phase);
            return wrapped < 1f ? wrapped : 0f;
        }

        private static float Clamp(float phase) => Math.Clamp(phase, 0f, 1f);
    }
}
