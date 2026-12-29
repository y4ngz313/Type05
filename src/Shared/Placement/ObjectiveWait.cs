using System;
using System.Reflection;
using UnityEngine;
using Y4NGZCompany.Facility.Interior.Placement;

namespace Y4NGZMonsters.Shared
{
    internal enum PlacementTurn { Ready, Waiting, Expired }

    // One wait per placement job. The normal path on older Core never yields.
    internal struct ObjectiveWait
    {
        private static readonly Func<bool> Pending = Bind(typeof(FixtureReservationRegistry));
        private double _deadline;
        private bool _landed;

        internal static Func<bool> Bind(Type registry)
        {
            MethodInfo getter = registry.GetProperty("OptionalPlacementPending", BindingFlags.Public | BindingFlags.Static)?.GetMethod;
            return getter?.ReturnType == typeof(bool)
                ? (Func<bool>)Delegate.CreateDelegate(typeof(Func<bool>), getter, false)
                : null;
        }

        internal PlacementTurn Poll()
        {
            StartOfRound ship = StartOfRound.Instance;
            return Step(Pending != null && Pending(), ship != null && ship.shipHasLanded, Time.realtimeSinceStartupAsDouble);
        }

        internal PlacementTurn Step(bool pending, bool landed, double now)
        {
            if (_deadline == 0d)
                _deadline = now + 90d;
            if (landed && !_landed)
            {
                _landed = true;
                _deadline = Math.Min(_deadline, now + 30d);
            }
            if (now >= _deadline)
                return PlacementTurn.Expired;
            return pending ? PlacementTurn.Waiting : PlacementTurn.Ready;
        }
    }
}
