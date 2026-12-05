using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>A possible stop and the NavMesh path length to it; PathLength is NaN or negative when the path is not complete.</summary>
    internal readonly struct Type05StopCandidate
    {
        public readonly Type05Point Point;
        public readonly float PathLength;

        public Type05StopCandidate(Type05Point point, float pathLength)
        {
            Point = point;
            PathLength = pathLength;
        }
    }

    /// <summary>
    /// The host's work loop: 1 to 4 stops, each spaced from the robot and from the loop's other stops and as far
    /// as possible from the recent stops. It reads no clock and draws no number itself; the caller passes them in.
    /// </summary>
    internal sealed class Type05WorkLoop
    {
        private readonly List<Type05Point> _loopPoints = new List<Type05Point>();
        private readonly List<Type05Point> _trail = new List<Type05Point>();
        private readonly List<(Type05Point Point, double At)> _skipped = new List<(Type05Point, double)>();
        private int _target;
        private int _done;

        /// <summary>The stops this loop visits.</summary>
        public int Target => _target;

        /// <summary>The stops reached this loop.</summary>
        public int Done => _done;

        public bool Complete => _done >= _target;

        /// <summary>
        /// The wait before a new loop when Choose finds no stop: 0 once this loop reached a stop (it ends early),
        /// NoStopRetrySeconds while it has reached none.
        /// </summary>
        public float NoStopDelay => _done >= 1 ? 0f : Type05BodyTuning.NoStopRetrySeconds;

        /// <summary>Starts a loop at start with a uniform stop count; start joins the trail, which outlives loops.</summary>
        public void Begin(Type05Point start, Random random)
        {
            _target = random.Next(Type05BodyTuning.StopCountMin, Type05BodyTuning.StopCountMax + 1);
            _done = 0;
            _loopPoints.Clear();
            _loopPoints.Add(start);
            PushTrail(start);
        }

        /// <summary>Fills order with up to StopSamples distinct indices below count, in random order.</summary>
        public static void SampleOrder(int count, Random random, List<int> order)
        {
            order.Clear();
            for (int i = 0; i < count; i++)
            {
                order.Add(i);
            }

            int picks = Math.Min(count, Type05BodyTuning.StopSamples);
            for (int i = 0; i < picks; i++)
            {
                int j = i + random.Next(count - i);
                (order[i], order[j]) = (order[j], order[i]);
            }

            order.RemoveRange(picks, count - picks);
        }

        /// <summary>
        /// The index of the eligible candidate whose least distance to the trail is largest, halved for one behind
        /// the robot; the first on a tie; -1 when none is eligible. Eligible: a complete path no longer than
        /// StopSearchUnits, further than StopSpacingUnits from the robot, at least StopSpacingUnits from every stop
        /// of this loop, and not near a stop skipped less than SkipSeconds ago.
        /// </summary>
        public int Choose(IReadOnlyList<Type05StopCandidate> candidates, Type05Point robot, float forwardX, float forwardZ, double now)
        {
            float spacing = Type05BodyTuning.Metres(Type05BodyTuning.StopSpacingUnits);
            float search = Type05BodyTuning.Metres(Type05BodyTuning.StopSearchUnits);
            int best = -1;
            float bestScore = float.NegativeInfinity;
            for (int i = 0; i < candidates.Count; i++)
            {
                Type05StopCandidate candidate = candidates[i];
                if (!(candidate.PathLength >= 0f && candidate.PathLength <= search)
                    || Type05Point.Distance(candidate.Point, robot) <= spacing
                    || NearAny(_loopPoints, candidate.Point, spacing)
                    || IsSkipped(candidate.Point, now))
                {
                    continue;
                }

                float score = float.PositiveInfinity;
                for (int t = 0; t < _trail.Count; t++)
                {
                    score = Math.Min(score, Type05Point.Distance(candidate.Point, _trail[t]));
                }

                if (IsBehind(robot, forwardX, forwardZ, candidate.Point))
                {
                    score *= 0.5f;
                }

                if (score > bestScore)
                {
                    best = i;
                    bestScore = score;
                }
            }

            return best;
        }

        /// <summary>Counts a reached stop and adds it to the loop's stops and the trail.</summary>
        public void Reached(Type05Point stop)
        {
            _done++;
            _loopPoints.Add(stop);
            PushTrail(stop);
        }

        /// <summary>Refuses stop and points within SkipRadiusUnits of it for SkipSeconds from now.</summary>
        public void Skip(Type05Point stop, double now)
        {
            for (int i = _skipped.Count - 1; i >= 0; i--)
            {
                if (now - _skipped[i].At >= Type05BodyTuning.SkipSeconds)
                {
                    _skipped.RemoveAt(i);
                }
            }

            _skipped.Add((stop, now));
        }

        private void PushTrail(Type05Point point)
        {
            if (_trail.Count == Type05BodyTuning.TrailLength)
            {
                _trail.RemoveAt(0);
            }

            _trail.Add(point);
        }

        // The dot of the flat forward and the flat direction robot to point, both unit length, is below BackwardDot.
        private static bool IsBehind(Type05Point robot, float forwardX, float forwardZ, Type05Point point)
        {
            float dx = point.X - robot.X;
            float dz = point.Z - robot.Z;
            float lengths = MathF.Sqrt((dx * dx + dz * dz) * (forwardX * forwardX + forwardZ * forwardZ));
            return lengths > 0f && (forwardX * dx + forwardZ * dz) / lengths < Type05BodyTuning.BackwardDot;
        }

        private bool IsSkipped(Type05Point point, double now)
        {
            float radius = Type05BodyTuning.Metres(Type05BodyTuning.SkipRadiusUnits);
            for (int i = 0; i < _skipped.Count; i++)
            {
                if (now - _skipped[i].At < Type05BodyTuning.SkipSeconds && Type05Point.Distance(point, _skipped[i].Point) <= radius)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool NearAny(List<Type05Point> points, Type05Point point, float spacing)
        {
            for (int i = 0; i < points.Count; i++)
            {
                if (Type05Point.Distance(point, points[i]) < spacing)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
