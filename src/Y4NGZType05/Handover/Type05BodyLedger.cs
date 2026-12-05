using System;

namespace Y4NGZType05
{
    /// <summary>One body's record: what it shows, its reactor, when a shut-down body reboots and whether it is gone.</summary>
    internal struct Type05BodyRecord
    {
        public Type05BodyState Shown;

        // The reactor's integrity in the units of Type05State.ReactorHealth; the body's own while the mind is elsewhere.
        public float Reactor;

        // The server time a Shutdown body may be taken again; NegativeInfinity when it has none.
        public double RecoverAt;

        // The body's prop was removed from the level.
        public bool Removed;
    }

    /// <summary>
    /// The host's ledger of every dormant body, allocated once. It holds each body's record, the body the mind stands
    /// in and the number of transfers committed. The pose of every record, retired or not, is where the body stands for
    /// every distance rule.
    /// </summary>
    internal sealed class Type05BodyLedger
    {
        private readonly Type05BodyRecord[] _records = new Type05BodyRecord[Type05DormantTuning.MaxBodies];

        /// <summary>The number of bodies; 0 before Begin.</summary>
        public int Count { get; private set; }

        /// <summary>The body the mind stands in; -1 before Begin.</summary>
        public int Current { get; private set; } = -1;

        /// <summary>The transfers committed since Begin.</summary>
        public int Generation { get; private set; }

        /// <summary>Begin ran with a valid body count and current body.</summary>
        public bool Ready => Count > 0 && Current >= 0;

        /// <summary>The record of a body; the index must be below Count.</summary>
        public ref readonly Type05BodyRecord Record(int index) => ref _records[index];

        /// <summary>
        /// Starts the ledger: every body asleep with the given pools, the current one Active, no transfer yet. A count
        /// outside 1 to the body maximum or a current body outside the count leaves the ledger not Ready.
        /// </summary>
        public void Begin(int count, int current, float plate, float reactor)
        {
            Array.Clear(_records, 0, _records.Length);
            Generation = 0;
            if (count < 1 || count > _records.Length || current < 0 || current >= count)
            {
                Count = 0;
                Current = -1;
                return;
            }

            Count = count;
            Current = current;
            for (int i = 0; i < count; i++)
            {
                Type05BodyState shown = Type05BodyState.Initial;
                shown.Plate = plate;
                _records[i] = new Type05BodyRecord { Shown = shown, Reactor = reactor, RecoverAt = double.NegativeInfinity, Removed = false };
            }

            _records[current].Shown.Mode = Type05BodyMode.Active;
        }

        /// <summary>
        /// Stores where a body stands without marking it moved: HasPose stays as it is, since it says the pose differs
        /// from where the prop spawned and only a retired record the caller builds sets it. False for an index out of range.
        /// </summary>
        public bool SetPose(int index, Type05Point position, float yaw)
        {
            if ((uint)index >= (uint)Count)
                return false;

            ref Type05BodyState shown = ref _records[index].Shown;
            shown.X = position.X;
            shown.Y = position.Y;
            shown.Z = position.Z;
            shown.Yaw = yaw;
            return true;
        }

        /// <summary>Stores a body's coat level; false for an index out of range.</summary>
        public bool SetBlood(int index, byte level)
        {
            if ((uint)index >= (uint)Count)
                return false;

            _records[index].Shown.BloodLevel = level;
            return true;
        }

        /// <summary>
        /// Another body the mind may take: not removed, not the current one and Sleep, Resting or a Shutdown body whose
        /// reboot time has come (inclusive).
        /// </summary>
        public bool Eligible(int index, double now)
        {
            if ((uint)index >= (uint)Count || index == Current)
                return false;

            Type05BodyRecord record = _records[index];
            if (record.Removed)
                return false;

            switch (record.Shown.Mode)
            {
                case Type05BodyMode.Sleep:
                case Type05BodyMode.Resting:
                    return true;
                case Type05BodyMode.Shutdown:
                    return now >= record.RecoverAt;
                default:
                    return false;
            }
        }

        /// <summary>The body is still in the level and not destroyed: it can be, or become, a home for the mind.</summary>
        public bool Survives(int index) =>
            (uint)index < (uint)Count && !_records[index].Removed && _records[index].Shown.Mode != Type05BodyMode.Destroyed;

        /// <summary>Some body other than this one survives.</summary>
        public bool AnySurvivorBesides(int index)
        {
            for (int i = 0; i < Count; i++)
            {
                if (i != index && Survives(i))
                    return true;
            }

            return false;
        }

        /// <summary>Marks a body's prop removed; false for an index out of range or a body already removed.</summary>
        public bool MarkRemoved(int index)
        {
            if ((uint)index >= (uint)Count || _records[index].Removed)
                return false;

            _records[index].Removed = true;
            return true;
        }

        /// <summary>
        /// Moves the mind into body <paramref name="to"/>; see the overload with allowCooling, which this calls with it off.
        /// </summary>
        public bool Commit(int to, in Type05BodyRecord retired, float reactorFull, double now, out Type05BodyRecord taken) =>
            Commit(to, retired, reactorFull, now, false, out taken);

        /// <summary>
        /// Moves the mind into body <paramref name="to"/>. False, with nothing changed, unless the ledger is Ready, the
        /// body is in range, is not the current one and is Eligible at now; with allowCooling a Shutdown body still
        /// before its reboot time is taken too. Otherwise the current slot takes the retired record, the transfer count
        /// rises by one and both records carry it as their generation. A Shutdown body that has rebooted is repaired
        /// (reactor reactorFull, plate 0, no reboot time); a body taken while still cooling has both pools 0 and keeps
        /// its reboot time for the caller; any other body keeps its own pools. The taken body is Active; taken is its
        /// record after the change.
        /// </summary>
        public bool Commit(int to, in Type05BodyRecord retired, float reactorFull, double now, bool allowCooling, out Type05BodyRecord taken)
        {
            taken = default;
            if (!Ready || (uint)to >= (uint)Count || to == Current)
                return false;

            Type05BodyRecord destination = _records[to];
            bool cooling = destination.Shown.Mode == Type05BodyMode.Shutdown && now < destination.RecoverAt;
            if (!(Eligible(to, now) || (allowCooling && cooling && !destination.Removed)))
                return false;

            int generation = Generation + 1;
            _records[Current] = retired;
            _records[Current].Shown.Generation = generation;

            if (cooling)
            {
                destination.Reactor = 0f;
                destination.Shown.Plate = 0f;
            }
            else if (destination.Shown.Mode == Type05BodyMode.Shutdown)
            {
                destination.Reactor = reactorFull;
                destination.Shown.Plate = 0f;
                destination.RecoverAt = double.NegativeInfinity;
            }

            destination.Shown.Mode = Type05BodyMode.Active;
            destination.Shown.Generation = generation;
            _records[to] = destination;
            Generation = generation;
            Current = to;
            taken = destination;
            return true;
        }
    }
}
