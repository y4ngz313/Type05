using System;

namespace Y4NGZType05
{
    /// <summary>The point the head looks at, easing from where it looked to a new target over LookTrackSeconds.</summary>
    internal struct Type05LookTrack
    {
        public Type05Point From;
        public Type05Point To;
        public double Start;
        public bool HasTarget;

        /// <summary>Restarts the ease from current to target at now when target lies more than LookRetargetUnits from To, or on the first target.</summary>
        public void Retarget(Type05Point target, Type05Point current, double now)
        {
            if (HasTarget && Type05Point.Distance(target, To) <= Type05BodyTuning.Metres(Type05BodyTuning.LookRetargetUnits))
            {
                return;
            }

            From = current;
            To = target;
            Start = now;
            HasTarget = true;
        }

        /// <summary>The eased point at now.</summary>
        public readonly Type05Point Point(double now)
        {
            float progress = (float)Math.Clamp((now - Start) / Type05BodyTuning.LookTrackSeconds, 0.0, 1.0);
            return Type05Point.Lerp(From, To, progress);
        }
    }

    /// <summary>Where and how hard the head turns on top of the clip. Degrees.</summary>
    internal static class Type05HeadLook
    {
        /// <summary>The look weight one frame later: towards 1 while enabled and towards 0 otherwise, over LookWeightSeconds for the full range.</summary>
        public static float StepWeight(float weight, bool enabled, float dt)
        {
            float step = dt / Type05BodyTuning.LookWeightSeconds;
            return enabled ? Math.Min(1f, weight + step) : Math.Max(0f, weight - step);
        }

        /// <summary>The head turn towards a target angleDeg away: at most LookCorrectionCap, scaled by the weight.</summary>
        public static float CorrectionAngle(float angleDeg, float weight) => Math.Min(Type05BodyTuning.LookCorrectionCap, angleDeg) * weight;

        /// <summary>A target yawDeg round from the body's forward is looked at up to LookMaxYaw either way.</summary>
        public static bool TargetAllowed(float yawDeg) => Math.Abs(yawDeg) <= Type05BodyTuning.LookMaxYaw;

        /// <summary>The head looks only during idle and the walk clips other than the chase starts.</summary>
        public static bool ClipAllowsLook(Type05Clip clip) =>
            clip == Type05Clip.Idle || (Type05ClipPlan.IsWalk(clip) && !Type05ClipPlan.IsChaseStart(clip));

        /// <summary>The flat directions from the eye to the written and the wanted target differ by more than LookWriteAngle.</summary>
        public static bool WriteStale(Type05Point eye, Type05Point written, Type05Point wanted)
        {
            float angle = Type05Point.PlanarAngle(written.X - eye.X, written.Z - eye.Z, wanted.X - eye.X, wanted.Z - eye.Z);
            return angle > Type05BodyTuning.LookWriteAngle;
        }
    }
}
