using System;

namespace Y4NGZType05
{
    /// <summary>
    /// The damage rules: how a hit splits between the chest plate and the reactor, where a hit lands, which flinch clip it
    /// plays and when one may start, the stumble's speed, the reboot and corpse deadlines and the spark bursts. Distances
    /// are metres and times seconds; it reads no clock.
    /// </summary>
    internal static class Type05DamageRules
    {
        /// <summary>
        /// A hit of force on the pools. On the chest it wears the plate down first and only the rest reaches the reactor;
        /// with the plate gone it reaches the reactor in full. Anywhere else the plate stays and the armour share reaches
        /// the reactor. A force of 0 or less changes nothing, and neither pool drops below 0.
        /// </summary>
        public static void ApplyHit(float plate, float reactor, float force, bool chest, float armour, out float plateAfter, out float reactorAfter)
        {
            float damage = Math.Max(0f, force);
            float applied;
            plateAfter = plate;
            if (!chest)
            {
                applied = damage * armour;
            }
            else if (plate > 0f)
            {
                plateAfter = Math.Max(0f, plate - damage);
                applied = Math.Max(0f, damage - plate);
            }
            else
            {
                applied = damage;
            }

            reactorAfter = Math.Max(0f, reactor - applied);
        }

        /// <summary>The whole health vanilla's enemyHP shows for a fractional reactor: its ceiling.</summary>
        public static int ShownHealth(float reactor) => (int)Math.Ceiling(reactor);

        /// <summary>The point on the ray from origin along direction (normalized by the caller), never behind origin, nearest point.</summary>
        public static Type05Point ClosestOnRay(Type05Point origin, Type05Point direction, Type05Point point)
        {
            float t = Math.Max(0f, (point.X - origin.X) * direction.X + (point.Y - origin.Y) * direction.Y + (point.Z - origin.Z) * direction.Z);
            return new Type05Point(origin.X + direction.X * t, origin.Y + direction.Y * t, origin.Z + direction.Z * t);
        }

        /// <summary>How far the ray from origin along direction (normalized by the caller) passes from point.</summary>
        public static float RayMiss(Type05Point origin, Type05Point direction, Type05Point point) =>
            Type05Point.Distance(ClosestOnRay(origin, direction, point), point);

        /// <summary>A hit ray that misses the core (RayMiss) by strictly less than CoreRadius hits the chest.</summary>
        public static bool IsChest(float coreMiss) => coreMiss < Type05DamageTuning.CoreRadius;

        /// <summary>
        /// The flinch clip of a hit, false for none. A hit on the exposed core plays none. A hit on the plate stumbles:
        /// moving, through the three stumble walks in turn (movingCycle counts 1, 2, 3) or, without variants, one of the
        /// last two at random; standing, the standing stumble. Any other hit by where it lands: farther than RemoteDistance
        /// from the body centre the body centre, near the head the head, low the leg, on the centre line the body centre,
        /// else the robot's own left (negative local x) or right.
        /// </summary>
        public static bool SelectHurt(bool armourImpact, bool exposedCore, float planarSpeed, bool movementVariants, ref int movingCycle,
            Random random, float distanceToCenter, float distanceToHead, float localUp, float height, float localRight, out Type05Clip clip)
        {
            clip = Type05Clip.HitBodyCenter;
            if (exposedCore)
                return false;

            if (armourImpact)
            {
                if (!(planarSpeed > Type05DamageTuning.MovingSpeed))
                {
                    clip = Type05Clip.HitStumbleIdle;
                }
                else if (movementVariants)
                {
                    movingCycle = movingCycle % 3 + 1;
                    clip = movingCycle == 1 ? Type05Clip.HitStumbleWalk : movingCycle == 2 ? Type05Clip.HitStumbleWalk1 : Type05Clip.HitStumbleWalk2;
                }
                else
                {
                    clip = random.Next(2) == 0 ? Type05Clip.HitStumbleWalk1 : Type05Clip.HitStumbleWalk2;
                }

                return true;
            }

            if (distanceToCenter > Type05DamageTuning.RemoteDistance)
                clip = Type05Clip.HitBodyCenter;
            else if (distanceToHead < Type05DamageTuning.HeadRadius)
                clip = Type05Clip.HitHead;
            else if (localUp < Type05DamageTuning.LegHeightShare * height)
                clip = Type05Clip.HitLeg;
            else if (Math.Abs(localRight) < Type05DamageTuning.CenterHalfWidth)
                clip = Type05Clip.HitBodyCenter;
            else
                clip = localRight < 0f ? Type05Clip.HitBodyLeft : Type05Clip.HitBodyRight;
            return true;
        }

        /// <summary>
        /// Why a hit plays no flinch, or null when it may: "disabled" with hurt animations off; outside Idle, Walking,
        /// Turning, Working, Inspecting and Welding "dormant", "wake", "active" (a flinch plays), "attacking" (a catch plays),
        /// "offline" (shut down) or "dead"; then "stun" while stunned and "cooldown" before nextHurt.
        /// </summary>
        public static string HurtBlocked(bool hurtAnimations, Type05Phase phase, bool stunned, double now, double nextHurt)
        {
            if (!hurtAnimations)
                return "disabled";

            switch (phase)
            {
                case Type05Phase.Idle:
                case Type05Phase.Walking:
                case Type05Phase.Turning:
                case Type05Phase.Working:
                case Type05Phase.Inspecting:
                case Type05Phase.Welding:
                    break;
                case Type05Phase.Dormant:
                    return "dormant";
                case Type05Phase.Waking:
                    return "wake";
                case Type05Phase.Hurt:
                    return "active";
                case Type05Phase.Attacking:
                    return "attacking";
                case Type05Phase.Shutdown:
                    return "offline";
                default:
                    return "dead";
            }

            if (stunned)
                return "stun";
            return now < nextHurt ? "cooldown" : null;
        }

        /// <summary>The earliest next flinch: the cooldown runs from the flinch clip's end.</summary>
        public static double NextHurt(double start, float clipLength) => start + clipLength + Type05DamageTuning.HurtCooldownSeconds;

        /// <summary>The three stumble walks.</summary>
        public static bool IsStumbleWalk(Type05Clip clip) => clip >= Type05Clip.HitStumbleWalk && clip <= Type05Clip.HitStumbleWalk2;

        /// <summary>A stumble walk of a moving robot carries on at StumbleSpeedShare of its speed; anything else stands.</summary>
        public static float StumbleSpeed(Type05Clip clip, float planarSpeed) =>
            IsStumbleWalk(clip) && planarSpeed > Type05DamageTuning.MovingSpeed ? planarSpeed * Type05DamageTuning.StumbleSpeedShare : 0f;

        /// <summary>The reboot's time: recovery seconds after the reactor ran out, the shutdown clip included.</summary>
        public static double RecoverAt(double depletion, float recovery) => depletion + recovery;

        /// <summary>The spark bursts, in clip seconds, of the shutdown clip while shut down and of each fall clip while dying; null otherwise, welding included.</summary>
        public static float[] SparkTimes(Type05Phase phase, Type05Clip clip)
        {
            if (phase == Type05Phase.Shutdown && clip == Type05Clip.Shutdown)
                return Type05DamageTuning.ShutdownSparks;
            if (phase != Type05Phase.Dying)
                return null;
            if (clip == Type05Clip.FallStart)
                return Type05DamageTuning.FallStartSparks;
            return clip == Type05Clip.FallEnd ? Type05DamageTuning.FallEndSparks : null;
        }

        /// <summary>The first burst at or after elapsed; times.Length when every burst is behind.</summary>
        public static int FirstSpark(float[] times, float elapsed)
        {
            int index = 0;
            while (index < times.Length && times[index] < elapsed)
                index++;
            return index;
        }

        /// <summary>When a dead body is removed: lifetime seconds after the kill, never for a lifetime of 0.</summary>
        public static double CorpseRemoveAt(double kill, float lifetime) => lifetime > 0f ? kill + lifetime : double.PositiveInfinity;

        /// <summary>The chest plate breaks on this change: the same body, not a spawn, went from a plate above 0 to none.</summary>
        public static bool PlateBreaks(float previousPlate, float currentPlate, int previousBody, int currentBody, bool spawn) =>
            !spawn && previousBody == currentBody && previousPlate > 0f && currentPlate <= 0f;

        /// <summary>A dormant, hurt, attacking, offline, dead or welding robot hears nothing; a reboot's wake hears like the first wake.</summary>
        public static bool Hears(Type05Phase phase) =>
            (phase >= Type05Phase.Waking && phase <= Type05Phase.Working) || phase == Type05Phase.Inspecting;
    }
}
