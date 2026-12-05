using System;

namespace Y4NGZType05
{
    /// <summary>The victim clips the vanilla player body plays while the robot holds, throws or executes it.</summary>
    internal enum Type05VictimClip : byte
    {
        None = 0,
        GrabStart = 1,
        GrabStartLow = 2,
        GrabEnd = 3,
        Kill = 4,
    }

    /// <summary>
    /// What a machine shows of a catch on the vanilla player body, from the robot's clock and the catch's stage: which victim
    /// clip, at what time, with what weight. Unity-free.
    /// </summary>
    internal static class Type05VictimPlan
    {
        // grab_start_01 and its baked copy for the low throw, grab_start_01_low, are the same source motion and last the same.
        public const float GrabStartSeconds = 2.1338385f;
        public const float KillSeconds = 4.5177727f;

        // grab_end_01 is the flight: the fall part of its source, 8 frames at 30.217392 fps ending on the bake's last
        // airborne frame, which it holds until the landing.
        public const float FlightSeconds = 0.23165467f;

        // The kill clip's time at the kill, the punch's contact: the shipped hold's own length, so t5_kill_01 plays at hold
        // time up to it.
        public const float KillSqueezeSeconds = 3.98627f;

        public const float EaseInSeconds = 0.3f;

        // The flight crossfades from the held clip over LaunchBlendSeconds from the launch; the overlay fades back to the
        // vanilla animator over LandFadeSeconds from this machine's landing.
        public const float LaunchBlendSeconds = 0.2f;
        public const float LandFadeSeconds = 0.2f;

        /// <summary>
        /// The kill clip's time at holdSeconds into an execution whose hold lasts holdLength: the hold maps onto the clip up to the
        /// punch's contact, then the clip plays at its own speed to its end.
        /// </summary>
        public static float ExecutionTime(float holdSeconds, float holdLength)
        {
            if (holdSeconds <= 0f)
            {
                return 0f;
            }

            if (holdLength > 0f && holdSeconds <= holdLength)
            {
                return holdSeconds / holdLength * KillSqueezeSeconds;
            }

            return Math.Min(KillSqueezeSeconds + (holdSeconds - Math.Max(holdLength, 0f)), KillSeconds);
        }

        /// <summary>The weight of a held clip holdSeconds after the pickup: it eases in from the live pose and stays at 1.</summary>
        public static float EaseIn(float holdSeconds)
        {
            float rest = 1f - Math.Clamp(holdSeconds / EaseInSeconds, 0f, 1f);
            return 1f - rest * rest;
        }

        /// <summary>The flight clip's share of the launch's crossfade sinceLaunch seconds after the launch: 0 at it, 1 from LaunchBlendSeconds on.</summary>
        public static float LaunchBlend(double sinceLaunch) => Math.Clamp((float)(sinceLaunch / LaunchBlendSeconds), 0f, 1f);

        /// <summary>The overlay's weight sinceLanding seconds after this machine's landing: 1 at it, 0 from LandFadeSeconds on.</summary>
        public static float LandFade(double sinceLanding) => 1f - Math.Clamp((float)(sinceLanding / LandFadeSeconds), 0f, 1f);

        /// <summary>The attack the robot plays while attacking, or None for a slap, another phase or another clip.</summary>
        internal static Type05CatchAction ActionOf(in Type05VictimInput input)
        {
            if (input.Phase != Type05Phase.Attacking)
            {
                return Type05CatchAction.None;
            }

            for (Type05CatchAction action = Type05CatchAction.Throw; action <= Type05CatchAction.Execute; action++)
            {
                if (Type05CatchRules.Holds(action) && (int)Type05CatchRules.Clip(action) == input.RobotClip)
                {
                    return action;
                }
            }

            return Type05CatchAction.None;
        }

        /// <summary>The timeline of the action the robot attacks with, or false when it attacks with none or the table lacks it.</summary>
        internal static bool TryLine(in Type05VictimInput input, Type05CatchTimeline[] timelines, out Type05CatchAction action, out Type05CatchTimeline line)
        {
            action = ActionOf(input);
            line = action != Type05CatchAction.None && timelines != null && (int)action < timelines.Length ? timelines[(int)action] : null;
            return line != null;
        }

        /// <summary>
        /// The time and weight of a victim clip from the robot's clock, or false when the robot is not attacking with the action
        /// that plays that clip or its timeline lacks the clip's events. Times are clamped to the clip; the flight's weight is 1.
        /// </summary>
        internal static bool TryTime(Type05VictimClip clip, in Type05VictimInput input, Type05CatchTimeline[] timelines, out float time, out float weight)
        {
            time = 0f;
            weight = 1f;
            if (!TryLine(input, timelines, out Type05CatchAction action, out Type05CatchTimeline line))
            {
                return false;
            }

            float pickup = line.TimeOf(Type05CatchEffect.Pickup);
            float launch = line.TimeOf(Type05CatchEffect.Launch);
            float kill = line.TimeOf(Type05CatchEffect.Kill);
            float hold = (float)(input.Elapsed - pickup);
            switch (clip)
            {
                case Type05VictimClip.GrabStart when action == Type05CatchAction.Throw && pickup >= 0f:
                case Type05VictimClip.GrabStartLow when action == Type05CatchAction.LowThrow && pickup >= 0f:
                    time = Math.Clamp(hold, 0f, GrabStartSeconds);
                    weight = EaseIn(hold);
                    return true;
                case Type05VictimClip.Kill when action == Type05CatchAction.Execute && pickup >= 0f && kill >= 0f:
                    time = ExecutionTime(hold, kill - pickup);
                    weight = EaseIn(hold);
                    return true;
                case Type05VictimClip.GrabEnd when Type05CatchRules.Throws(action) && launch >= 0f:
                    time = Math.Clamp((float)(input.Elapsed - launch), 0f, FlightSeconds);
                    return true;
                default:
                    return false;
            }
        }
    }

    /// <summary>
    /// What one machine knows of one robot's catch for the presentation. Valid: the hold says the slot's player is the catch's
    /// client, alive and controlled, and on the victim's own machine that its own hold of this serial is live or landed it;
    /// it does not include Dying. Dying: the posed player has died and vanilla's dead body has not copied the live pose yet.
    /// LandedElapsed: when the thrown victim landed, as this machine knows it, on the same clock as Elapsed; negative before
    /// the landing. Elapsed is the robot's clock minus its clip's start.
    /// </summary>
    internal struct Type05VictimInput
    {
        public Type05Phase Phase;
        public int RobotClip;
        public double Elapsed;
        public int Serial;
        public Type05CatchStage Stage;
        public bool Valid;
        public bool Dying;
        public double LandedElapsed;
    }

    /// <summary>
    /// The presentation of one robot's catch on this machine. Serial is the catch posed now (0 for none) and Closed the highest
    /// serial whose presentation ended, which is never posed again; the caller sees a begin or an end as a change of Serial
    /// across Step or Close. A presentation begins only on a held clip. A throw's flight goes on from it: the flight clip
    /// crossfades in from the held clip frozen at the launch, holds its last frame, and fades out from this machine's
    /// landing; it ends with no fade when the stage leaves Thrown, the robot stops attacking with the throw or the launch
    /// cap passes.
    /// </summary>
    internal struct Type05VictimPlay
    {
        public int Serial;
        public int Closed;
        public Type05VictimClip Clip;
        public float Time;

        /// <summary>The held clip the flight crossfades from, frozen at FromTime, or None.</summary>
        public Type05VictimClip From;
        public float FromTime;

        /// <summary>Clip's share of the mix; From takes the rest. 1 without a From.</summary>
        public float Blend;

        /// <summary>The overlay's weight over the vanilla animator.</summary>
        public float Weight;

        /// <summary>True while a held clip plays in the robot's live socket frame.</summary>
        public bool Socket;

        /// <summary>
        /// How far the body takes the socket frame: the live socket's while Socket, the socket offset found at the last held
        /// frame while the flight crossfades, 0 otherwise.
        /// </summary>
        public float SocketWeight;

        /// <summary>Steps the presentation and returns whether the body is posed this frame.</summary>
        public bool Step(in Type05VictimInput input, Type05CatchTimeline[] timelines)
        {
            if (Serial != 0 && input.Serial != Serial)
            {
                End();
            }

            if (Serial != 0 && input.Dying)
            {
                if (Type05VictimPlan.TryTime(Clip, input, timelines, out float time, out _))
                {
                    Time = time;
                }

                return true;
            }

            if (Serial == 0)
            {
                if (!input.Valid || input.Stage != Type05CatchStage.Held || input.Serial <= Closed || !SampleHeld(input, timelines))
                {
                    return false;
                }

                Serial = input.Serial;
                return true;
            }

            if (input.Valid && (input.Stage == Type05CatchStage.Held ? SampleHeld(input, timelines)
                : input.Stage == Type05CatchStage.Thrown && SampleThrown(input, timelines)))
            {
                return true;
            }

            End();
            return false;
        }

        /// <summary>Ends the presentation of the posed catch and of every catch up to serial.</summary>
        public void Close(int serial)
        {
            Closed = Math.Max(Closed, serial);
            End();
        }

        private void End()
        {
            Closed = Math.Max(Closed, Serial);
            Serial = 0;
            Clip = Type05VictimClip.None;
            Time = 0f;
            From = Type05VictimClip.None;
            FromTime = 0f;
            Blend = 0f;
            Weight = 0f;
            Socket = false;
            SocketWeight = 0f;
        }

        private bool SampleHeld(in Type05VictimInput input, Type05CatchTimeline[] timelines)
        {
            Type05VictimClip clip = HeldClip(Type05VictimPlan.ActionOf(input));
            if (!Type05VictimPlan.TryTime(clip, input, timelines, out float time, out float weight))
            {
                return false;
            }

            Clip = clip;
            Time = time;
            From = Type05VictimClip.None;
            FromTime = 0f;
            Blend = 1f;
            Weight = weight;
            Socket = true;
            SocketWeight = weight;
            return true;
        }

        private bool SampleThrown(in Type05VictimInput input, Type05CatchTimeline[] timelines)
        {
            if (!Type05VictimPlan.TryLine(input, timelines, out Type05CatchAction action, out Type05CatchTimeline line) || !Type05CatchRules.Throws(action))
            {
                return false;
            }

            float pickup = line.TimeOf(Type05CatchEffect.Pickup);
            float launch = line.TimeOf(Type05CatchEffect.Launch);
            bool landed = input.LandedElapsed >= 0.0;
            if (pickup < 0f || launch < 0f || input.Elapsed > launch + Type05CatchTuning.LaunchCapSeconds
                || (landed && input.Elapsed > input.LandedElapsed + Type05VictimPlan.LandFadeSeconds))
            {
                return false;
            }

            double sinceLaunch = input.Elapsed - launch;
            float blend = Type05VictimPlan.LaunchBlend(sinceLaunch);
            bool crossfade = blend < 1f;
            Clip = Type05VictimClip.GrabEnd;
            Time = Math.Clamp((float)sinceLaunch, 0f, Type05VictimPlan.FlightSeconds);
            From = crossfade ? HeldClip(action) : Type05VictimClip.None;
            FromTime = crossfade ? Math.Clamp(launch - pickup, 0f, Type05VictimPlan.GrabStartSeconds) : 0f;
            Blend = blend;
            Weight = landed ? Type05VictimPlan.LandFade(input.Elapsed - input.LandedElapsed) : 1f;
            Socket = false;
            SocketWeight = (1f - blend) * Weight;
            return true;
        }

        private static Type05VictimClip HeldClip(Type05CatchAction action) =>
            action == Type05CatchAction.Execute ? Type05VictimClip.Kill
            : action == Type05CatchAction.LowThrow ? Type05VictimClip.GrabStartLow
            : Type05VictimClip.GrabStart;
    }
}
