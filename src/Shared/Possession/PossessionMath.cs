using System;

namespace Y4NGZMonsters.Shared.Possession
{
    /// <summary>A server-clock cooldown. The default value is ready.</summary>
    internal struct PossessionCooldown
    {
        private float _readyAt;

        internal bool IsReady(float now) => !(now < _readyAt);

        internal float Remaining(float now) => IsReady(now) ? 0f : _readyAt - now;

        internal void Start(float now, float seconds) => _readyAt = now + Math.Max(0f, seconds);

        internal void Clear() => _readyAt = 0f;
    }

    /// <summary>
    /// One HUD tip, "action : [key]" or its "(Hold)" form, rebuilt only when the key label changes, so the
    /// tips Afterlife asks for every frame allocate nothing while the bindings stay the same.
    /// </summary>
    internal sealed class PossessionHudLine
    {
        private readonly string _action;
        private readonly bool _hold;
        private string _key;
        private string _line;

        internal PossessionHudLine(string action, bool hold = false)
        {
            _action = action;
            _hold = hold;
        }

        internal string For(string key)
        {
            if (_line == null || !string.Equals(key, _key, StringComparison.Ordinal))
            {
                _key = key;
                _line = _hold ? PossessionMath.HudHoldLine(_action, key) : PossessionMath.HudLine(_action, key);
            }

            return _line;
        }
    }

    /// <summary>
    /// The Unity-free arithmetic every possession driver shares: the wanted move direction, victim choice,
    /// the non-lethal damage cap and the HUD line format Afterlife uses for its own monsters.
    /// </summary>
    internal static class PossessionMath
    {
        /// <summary>Move input below this length counts as no input.</summary>
        internal const float MoveDeadZoneSqr = 0.002f;

        /// <summary>
        /// The world XZ direction of camera-relative input: (<paramref name="moveX"/>, <paramref name="moveY"/>)
        /// turned by <paramref name="lookYawDegrees"/> about up, the way Unity's Quaternion.Euler(0, yaw, 0)
        /// turns a vector. False, with a zero direction, inside the dead zone or for non-finite input.
        /// </summary>
        internal static bool TryWorldMoveDirection(float moveX, float moveY, float lookYawDegrees, out float dirX, out float dirZ)
        {
            dirX = 0f;
            dirZ = 0f;
            if (!float.IsFinite(moveX) || !float.IsFinite(moveY) || !float.IsFinite(lookYawDegrees))
                return false;

            float lengthSqr = moveX * moveX + moveY * moveY;
            if (lengthSqr <= MoveDeadZoneSqr)
                return false;

            double yaw = lookYawDegrees * (Math.PI / 180.0);
            double sin = Math.Sin(yaw);
            double cos = Math.Cos(yaw);
            double x = moveX * cos + moveY * sin;
            double z = -moveX * sin + moveY * cos;
            double length = Math.Sqrt(x * x + z * z);
            if (length < 1e-4)
                return false;

            dirX = (float)(x / length);
            dirZ = (float)(z / length);
            return true;
        }

        /// <summary>
        /// Whether a target <paramref name="toX"/>,<paramref name="toZ"/> away lies within
        /// <paramref name="halfAngleDegrees"/> of the facing; a zero-length offset (standing on it) is inside.
        /// </summary>
        internal static bool InFrontArc(float forwardX, float forwardZ, float toX, float toZ, float halfAngleDegrees)
        {
            double forwardLength = Math.Sqrt((double)forwardX * forwardX + (double)forwardZ * forwardZ);
            double toLength = Math.Sqrt((double)toX * toX + (double)toZ * toZ);
            if (toLength < 1e-4)
                return true;
            if (forwardLength < 1e-4)
                return false;

            double cos = (forwardX * toX + forwardZ * toZ) / (forwardLength * toLength);
            return cos >= Math.Cos(halfAngleDegrees * (Math.PI / 180.0)) - 1e-6;
        }

        /// <summary>
        /// The index of the nearest eligible candidate within <paramref name="range"/>; -1 when none is.
        /// A non-finite distance never qualifies.
        /// </summary>
        internal static int PickNearest(bool[] eligible, float[] distances, int count, float range)
        {
            int best = -1;
            float bestDistance = float.PositiveInfinity;
            int limit = Math.Min(count, Math.Min(eligible?.Length ?? 0, distances?.Length ?? 0));
            for (int i = 0; i < limit; i++)
            {
                float distance = distances[i];
                if (!eligible[i] || !float.IsFinite(distance) || distance > range || distance >= bestDistance)
                    continue;

                best = i;
                bestDistance = distance;
            }

            return best;
        }

        /// <summary>
        /// The damage a possessed creature deals: all of it when lethal possession is allowed, otherwise
        /// capped to leave the victim on 1 HP. 0 means skip the hit.
        /// </summary>
        internal static int CapDamage(int damage, int victimHealth, bool allowLethal)
        {
            if (damage <= 0)
                return 0;
            if (allowLethal)
                return damage;
            return Math.Max(0, Math.Min(damage, victimHealth - 1));
        }

        internal static string HudLine(string action, string key) => action + " : [" + key + "]";

        internal static string HudHoldLine(string action, string key) => action + " : [" + key + "] (Hold)";

        /// <summary>Writes <paramref name="line"/> at <paramref name="count"/> when the buffer has room, marking it unaffordable when asked.</summary>
        internal static void AppendHudLine(string[] buffer, ref int count, ref int unaffordableMask, string line, bool unaffordable)
        {
            if (buffer == null || count >= buffer.Length || count >= 31)
                return;

            buffer[count] = line;
            if (unaffordable)
                unaffordableMask |= 1 << count;
            count++;
        }
    }
}
