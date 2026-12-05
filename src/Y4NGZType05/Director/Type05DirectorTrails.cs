using System;

namespace Y4NGZType05
{
    internal sealed partial class Type05DirectorMind
    {
        private readonly Type05Point[] _trailPoints = new Type05Point[Type05DirectorTuning.TrailCapacity];
        private readonly double[] _trailCreated = new double[Type05DirectorTuning.TrailCapacity];
        private readonly double[] _trailDue = new double[Type05DirectorTuning.TrailCapacity];
        private readonly ulong[] _trailOwner = new ulong[Type05DirectorTuning.TrailCapacity];
        private int _trailCount;
        private int _orphaned;

        /// <summary>The number of stored trails, at most 4.</summary>
        public int TrailCount => _trailCount;

        /// <summary>How many trails the last Track call left without an owner.</summary>
        public int OrphanedTrails => _orphaned;

        /// <summary>The trail's point.</summary>
        public Type05Point TrailPoint(int index) => _trailPoints[index];

        /// <summary>When the trail was recorded.</summary>
        public double TrailCreated(int index) => _trailCreated[index];

        /// <summary>When the trail may be revisited.</summary>
        public double TrailDue(int index) => _trailDue[index];

        /// <summary>The client the trail's search was for; NoOwner for none.</summary>
        public ulong TrailOwner(int index) => _trailOwner[index];

        /// <summary>
        /// Stores a trail due 60 to 120 s later (fraction 0 to 1). False for a non-finite point or one strictly under
        /// 5.08 m from a stored trail. A fifth trail evicts the oldest. Expired trails do not count against a duplicate
        /// until ExpireTrails removes them.
        /// </summary>
        public bool RecordTrail(Type05Point point, ulong owner, double now, double fraction, out bool evicted)
        {
            evicted = false;
            if (!Type05DirectorRules.Finite(point))
            {
                return false;
            }

            for (int i = 0; i < _trailCount; i++)
            {
                if (Type05Point.Distance(_trailPoints[i], point) < Type05DirectorTuning.TrailDuplicateMetres)
                {
                    return false;
                }
            }

            if (_trailCount == Type05DirectorTuning.TrailCapacity)
            {
                RemoveTrail(0);
                evicted = true;
            }

            _trailPoints[_trailCount] = point;
            _trailCreated[_trailCount] = now;
            _trailDue[_trailCount] = now + Type05DirectorTuning.TrailDueMinSeconds
                + Type05DirectorTuning.TrailDueSpanSeconds * Math.Clamp(fraction, 0.0, 1.0);
            _trailOwner[_trailCount] = owner;
            _trailCount++;
            return true;
        }

        /// <summary>Removes every trail older than 300 s (strictly); returns how many went.</summary>
        public int ExpireTrails(double now)
        {
            int removed = 0;
            for (int i = 0; i < _trailCount;)
            {
                if (now - _trailCreated[i] > Type05DirectorTuning.TrailExpirySeconds)
                {
                    RemoveTrail(i);
                    removed++;
                }
                else
                {
                    i++;
                }
            }

            return removed;
        }

        /// <summary>
        /// The first trail, in insertion order, that is due and whose owner (when it has a live record) is not calm, or
        /// -1. Due trails of a calm owner are skipped and counted in deferred.
        /// </summary>
        public int DueTrail(double now, out int deferred)
        {
            deferred = 0;
            for (int i = 0; i < _trailCount; i++)
            {
                if (now < _trailDue[i])
                {
                    continue;
                }

                int owner = _trailOwner[i] == NoOwner ? -1 : SlotOf(_trailOwner[i]);
                if (owner >= 0 && Calm(owner))
                {
                    deferred++;
                    continue;
                }

                return i;
            }

            return -1;
        }

        /// <summary>The revisit was admitted: the trail is removed.</summary>
        public void TrailAccepted(int index) => RemoveTrail(index);

        /// <summary>The revisit could not start: the trail waits 20 s more.</summary>
        public void TrailFailed(int index, double now) => _trailDue[index] = now + Type05DirectorTuning.TrailRetrySeconds;

        private void RemoveTrail(int index)
        {
            for (int i = index + 1; i < _trailCount; i++)
            {
                _trailPoints[i - 1] = _trailPoints[i];
                _trailCreated[i - 1] = _trailCreated[i];
                _trailDue[i - 1] = _trailDue[i];
                _trailOwner[i - 1] = _trailOwner[i];
            }

            _trailCount--;
        }

        private void OrphanTrails(ulong client)
        {
            for (int i = 0; i < _trailCount; i++)
            {
                if (_trailOwner[i] == client)
                {
                    _trailOwner[i] = NoOwner;
                    _orphaned++;
                }
            }
        }
    }
}
