using System;

namespace Y4NGZType05
{
    /// <summary>What an offered clue did to the investigation.</summary>
    internal enum Type05ClueOffer
    {
        /// <summary>A quieter noise while investigating; nothing changed.</summary>
        Ignored,

        /// <summary>The robot began to investigate.</summary>
        Started,

        /// <summary>The robot was already investigating and took the new clue.</summary>
        Replaced,
    }

    /// <summary>What an investigating robot does this step.</summary>
    internal enum Type05InvestigateAction
    {
        /// <summary>Stands still and looks at the clue.</summary>
        Hold,

        /// <summary>Walks to the clue.</summary>
        Walk,

        /// <summary>Has arrived or cannot; the investigation ended and it searches at the clue.</summary>
        Search,
    }

    /// <summary>One robot's investigation. A default state is not investigating.</summary>
    internal struct Type05InvestigateState
    {
        public bool Active;
        public Type05Point Clue;

        /// <summary>The loudness of the last accepted noise; read only while Active.</summary>
        public float Loudness;

        public double StopUntil;
        public bool HasTurnTarget;
        public Type05Point TurnTarget;
    }

    /// <summary>
    /// Clue arbitration and the investigate steps. The caller offers a clue only when the robot may investigate: not
    /// hunting, verifying, attacking or waking.
    /// </summary>
    internal static class Type05Investigate
    {
        /// <summary>
        /// Offers a heard clue. Ignored when investigating and the noise is quieter than the accepted one; otherwise
        /// taken (an equal noise replaces). A new investigation stops for a second; a replacement does not restart the stop.
        /// </summary>
        public static Type05ClueOffer OfferNoise(ref Type05InvestigateState state, Type05Point clue, float loudness, double now)
        {
            if (state.Active && loudness < state.Loudness)
            {
                return Type05ClueOffer.Ignored;
            }

            state.Loudness = loudness;
            state.Clue = clue;
            if (state.Active)
            {
                return Type05ClueOffer.Replaced;
            }

            Begin(ref state, now);
            return Type05ClueOffer.Started;
        }

        /// <summary>
        /// Offers a glimpse clue: it always takes the clue, stops the robot until at least 1.2 s from now (also while it
        /// walks) and sets a turn target; the accepted loudness is unchanged.
        /// </summary>
        public static Type05ClueOffer OfferGlimpse(ref Type05InvestigateState state, Type05Point clue, double now)
        {
            bool wasActive = state.Active;
            state.Clue = clue;
            if (!wasActive)
            {
                Begin(ref state, now);
            }

            state.StopUntil = Math.Max(state.StopUntil, now + Type05SensesTuning.GlimpseStopSeconds);
            state.HasTurnTarget = true;
            state.TurnTarget = clue;
            return wasActive ? Type05ClueOffer.Replaced : Type05ClueOffer.Started;
        }

        /// <summary>
        /// The step of an investigating robot. During the stop it holds, and turnBody says its body turns to the turn
        /// target (farther than 30 u in the plane and more than 15 degrees off the forward). After it the turn target is
        /// dropped; within 1 m of the clue, or when the route ended or found none, the investigation ends in a search at
        /// the clue, else the robot walks to it.
        /// </summary>
        public static Type05InvestigateAction Step(ref Type05InvestigateState state, Type05Point robotFeet, float forwardX, float forwardZ,
            double now, bool routeEnded, out bool turnBody)
        {
            turnBody = false;
            if (now < state.StopUntil)
            {
                turnBody = state.HasTurnTarget
                    && Type05Point.PlanarDistance(robotFeet, state.TurnTarget) > Type05BodyTuning.Metres(Type05SensesTuning.TurnMinDistanceUnits)
                    && Type05Point.PlanarAngle(forwardX, forwardZ, state.TurnTarget.X - robotFeet.X, state.TurnTarget.Z - robotFeet.Z) > Type05SensesTuning.TurnMinAngle;
                return Type05InvestigateAction.Hold;
            }

            state.HasTurnTarget = false;
            if (routeEnded || Type05Point.Distance(robotFeet, state.Clue) <= Type05SensesTuning.ArrivalReach)
            {
                state.Active = false;
                return Type05InvestigateAction.Search;
            }

            return Type05InvestigateAction.Walk;
        }

        /// <summary>The robot leaves the investigation (sight, hunt). The accepted loudness stays until the next one begins.</summary>
        public static void End(ref Type05InvestigateState state)
        {
            state.Active = false;
            state.HasTurnTarget = false;
        }

        private static void Begin(ref Type05InvestigateState state, double now)
        {
            state.Active = true;
            state.StopUntil = now + Type05SensesTuning.InvestigateStopSeconds;
        }
    }
}
