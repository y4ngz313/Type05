using System;

namespace Y4NGZType05
{
    /// <summary>Which range setting a noise is heard by.</summary>
    internal enum Type05RangeKind
    {
        /// <summary>HearingRange x loudness.</summary>
        Sound,

        /// <summary>VoiceHearingRange.</summary>
        Voice,

        /// <summary>GunfireHearingRange.</summary>
        Gunfire,
    }

    /// <summary>What a hit the robot takes tells it.</summary>
    internal enum Type05HitEvidence : byte
    {
        /// <summary>Nothing: the hit empties the reactor.</summary>
        None,

        /// <summary>The attacker is visible: no clue, the sight gauge carries on.</summary>
        Seen,

        /// <summary>One sound clue, never a sight.</summary>
        Heard,
    }

    /// <summary>The hearing rules. A noise is a loudness number, a range kind and whether it is an extra noise; the rules know no noise by name.</summary>
    internal static class Type05Hearing
    {
        /// <summary>The unreduced range of a noise: VoiceHearingRange, GunfireHearingRange or HearingRange x loudness.</summary>
        public static float Range(float loudness, Type05RangeKind kind, in Type05SensesSettings settings)
        {
            switch (kind)
            {
                case Type05RangeKind.Voice:
                    return settings.VoiceHearingRange;
                case Type05RangeKind.Gunfire:
                    return settings.GunfireHearingRange;
                default:
                    return settings.HearingRange * loudness;
            }
        }

        /// <summary>
        /// Whether the robot hears the noise at distance (metres from its feet to the sound). Not heard: loudness 0 or
        /// less, an extra noise with ExtraNoises off, voice with VoiceHearingRange 0. Heard when the distance is under
        /// the range, and, behind a wall, under the range times the wall factor.
        /// </summary>
        public static bool CanHear(float loudness, Type05RangeKind kind, bool extra, float distance, bool wallBlocked, in Type05SensesSettings settings)
        {
            if (loudness <= 0f || (extra && !settings.ExtraNoises) || (kind == Type05RangeKind.Voice && settings.VoiceHearingRange <= 0f))
            {
                return false;
            }

            float range = Range(loudness, kind, settings);
            float wall = kind == Type05RangeKind.Gunfire ? Type05SensesTuning.GunfireWallFactor : Type05SensesTuning.WallFactor;
            return distance < range && (!wallBlocked || distance < range * wall);
        }

        /// <summary>What a hit tells the robot: None when it empties the reactor, Seen when the attacker is visible, else Heard.</summary>
        public static Type05HitEvidence HitEvidence(bool depletes, bool attackerVisible) =>
            depletes ? Type05HitEvidence.None : attackerVisible ? Type05HitEvidence.Seen : Type05HitEvidence.Heard;

        /// <summary>
        /// Where a hit the robot does not see is heard: HitClueMetres from the robot's feet against the hitter's flat aim
        /// (aimX, aimZ), on the side the hit comes from; the feet for no aim (0, 0) or a non-finite one. Never the
        /// hitter's position.
        /// </summary>
        public static Type05Point HitClue(Type05Point robotFeet, float aimX, float aimZ)
        {
            float length = MathF.Sqrt(aimX * aimX + aimZ * aimZ);
            if (!(length > 0f) || !float.IsFinite(length))
            {
                return robotFeet;
            }

            float scale = Type05SearchTuning.HitClueMetres / length;
            return new Type05Point(robotFeet.X - aimX * scale, robotFeet.Y, robotFeet.Z - aimZ * scale);
        }

        /// <summary>
        /// Where a player's voice is heard from: the speaker's feet, never his camera at the mouth. Both points are
        /// given so a producer cannot pass the wrong one unnoticed. The clue, the distance, the wall test, the
        /// heard-place error, the NavMesh query and the director's anchor all follow from the returned point, and a
        /// clue must stand where the player stands, within the NavMesh snaps, so the robot can walk to it.
        /// </summary>
        public static Type05Point VoicePosition(Type05Point speakerFeet, Type05Point speakerCamera) => speakerFeet;

        /// <summary>
        /// The place the robot takes a sound to be, before the NavMesh: the true place when SoundClues is off or the
        /// error is under 8 u; else off by err = clamp01(distance / range) x min(120 u, 0.15 x distance) in a random
        /// direction in the plane. Draws one random number only when it offsets. range is the noise's unreduced range.
        /// </summary>
        public static Type05Point RawHeardPosition(Type05Point listenerFeet, Type05Point source, float range, in Type05SensesSettings settings,
            Random random, out bool offset)
        {
            offset = false;
            if (!settings.SoundClues)
            {
                return source;
            }

            float distance = Type05Point.Distance(listenerFeet, source);
            float ratio = Math.Clamp(distance / Math.Max(Type05BodyTuning.Metres(Type05SensesTuning.ClueRangeFloorUnits), range), 0f, 1f);
            float error = ratio * Math.Min(Type05BodyTuning.Metres(Type05SensesTuning.ClueErrorMaxUnits), Type05SensesTuning.ClueErrorShare * distance);
            if (error < Type05BodyTuning.Metres(Type05SensesTuning.ClueErrorMinUnits))
            {
                return source;
            }

            float angle = (float)(random.NextDouble() * 2.0 * Math.PI);
            offset = true;
            return new Type05Point(source.X + MathF.Cos(angle) * error, source.Y, source.Z + MathF.Sin(angle) * error);
        }

        /// <summary>
        /// The clue for a heard sound: the true place when it was not offset; the NavMesh point when one was found within
        /// 48 u of the true height; otherwise the true place, never the raw one. The query is the nearest NavMesh point
        /// within 96 u of the raw place.
        /// </summary>
        public static Type05Point ChooseClue(Type05Point truePosition, bool offset, bool navFound, Type05Point navPoint)
        {
            bool useNav = offset && navFound && Math.Abs(navPoint.Y - truePosition.Y) < Type05BodyTuning.Metres(Type05SensesTuning.ClueHeightUnits);
            return useNav ? navPoint : truePosition;
        }

        /// <summary>
        /// Whether a clue leaves the running search action as it is: only while it inspects or walks a routed walk,
        /// when the clue is already within the search arrival radius of the robot or current search point (preventing
        /// continuous voice/noise pulses from cancelling and restarting inspect clips at 2 Hz), or when the path query
        /// from the robot's feet finds no route. A distant routable clue replaces the search; any other state is
        /// replaced as well.
        /// </summary>
        public static bool KeepsRunningSearch(bool inspecting, bool routedWalk, IType05SearchWorld world, Type05Point robotFeet, Type05Point clue) =>
            (inspecting || routedWalk)
            && ((inspecting && Type05Point.Distance(robotFeet, clue) <= Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits))
                || !world.PathLength(robotFeet, clue, out _));

        /// <summary>
        /// Overload that also checks proximity to <paramref name="currentPoint"/> so repeated noises from the same spot
        /// while inspecting or walking/turning toward it refresh the search timer without restarting clips or turns.
        /// </summary>
        public static bool KeepsRunningSearch(bool inspecting, bool routedWalk, IType05SearchWorld world,
            Type05Point robotFeet, Type05Point currentPoint, Type05Point clue)
        {
            if (!inspecting && !routedWalk)
            {
                return false;
            }

            float arrival = Type05BodyTuning.Metres(Type05HuntTuning.SearchArrivalUnits);
            if (Type05Point.Distance(currentPoint, clue) <= arrival)
            {
                return true;
            }

            if (inspecting && Type05Point.Distance(robotFeet, clue) <= arrival)
            {
                return true;
            }

            return !world.PathLength(robotFeet, clue, out _);
        }
    }
}
