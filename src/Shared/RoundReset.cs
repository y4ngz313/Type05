using System;
using System.Collections.Generic;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The moments at which a plugin clears the state it keeps outside its creatures. Vanilla
    /// runs every one of them on every machine, host and client alike.
    /// </summary>
    internal enum RoundPoint
    {
        /// <summary>
        /// <c>StartOfRound.Start</c> is about to run: a session begins. A player can quit to the
        /// menu in the middle of a round, which runs none of the round-end methods, and then join
        /// another lobby in the same process, so statics from the last session are still set and
        /// player slot ids now belong to other players.
        /// </summary>
        SessionStarting = 0,

        /// <summary><c>StartOfRound.Start</c> has run.</summary>
        SessionStarted = 1,

        /// <summary>
        /// <c>StartOfRound.ReviveDeadPlayers</c> is about to run. Vanilla calls it at the end of
        /// every round, after the round-end despawn, and again when the crew is fired; a mod may
        /// call it at any time. Use this point to give back what a creature owns of a player
        /// before vanilla respawns that player.
        /// </summary>
        PlayersReviving = 2,

        /// <summary>
        /// <c>StartOfRound.ReviveDeadPlayers</c> has run. It writes the look and move input flags
        /// false for each dead or controlled player it reaches, and it can return before the last
        /// one. A reset that forgets input-lock holders here first releases its own live holds:
        /// a holder forgotten while its flags are still set can never give them back.
        /// </summary>
        PlayersRevived = 3,

        /// <summary><c>StartOfRound.OnDestroy</c> is about to run: the session ends.</summary>
        SessionEnding = 4,
    }

    /// <summary>
    /// One plugin's round resets, by <see cref="RoundPoint"/>. The plugin registers each reset
    /// once at load; <c>RoundResetPatches</c> (src/Shared/Harmony) raises the points from
    /// vanilla's <c>StartOfRound</c>.
    /// <para>
    /// Every reset at a point runs, in the order registered, even when an earlier one throws:
    /// a failure is reported and counted, never passed on. An exception that left a Harmony
    /// patch would otherwise end vanilla's own round-end method early on that machine.
    /// </para>
    /// <para>
    /// Compiled into each plugin assembly (src/Directory.Build.props), so each plugin has its own
    /// registry and raises only its own resets. Pure C#, so the regression suite links it.
    /// </para>
    /// </summary>
    internal static class RoundReset
    {
        private const int PointCount = 5;

        private static readonly List<Entry>[] Entries = NewTable();
        private static Action<string> _reportFailure;

        private readonly struct Entry
        {
            internal readonly string Name;
            internal readonly Action Reset;

            internal Entry(string name, Action reset)
            {
                Name = name;
                Reset = reset;
            }
        }

        /// <summary>Where a failed reset is reported; null drops the report.</summary>
        internal static void ReportFailuresTo(Action<string> report) => _reportFailure = report;

        /// <summary>
        /// Adds <paramref name="reset"/> at <paramref name="point"/> under <paramref name="name"/>,
        /// which names it in a failure report. Registering the same name at the same point again
        /// replaces the earlier reset and keeps its place in the order.
        /// </summary>
        internal static void Register(RoundPoint point, string name, Action reset)
        {
            if (string.IsNullOrEmpty(name))
                throw new ArgumentException("A round reset needs a name.", nameof(name));
            if (reset == null)
                throw new ArgumentNullException(nameof(reset));

            List<Entry> entries = EntriesAt(point);
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Name == name)
                {
                    entries[i] = new Entry(name, reset);
                    return;
                }
            }

            entries.Add(new Entry(name, reset));
        }

        /// <summary>
        /// Adds <paramref name="reset"/> at <see cref="RoundPoint.PlayersRevived"/> and at
        /// <see cref="RoundPoint.SessionStarted"/>: the pair that covers the end of every round
        /// and a new session after a quit to the menu, which ends no round. A revive can also run
        /// in the middle of a round, so the reset must be safe while a creature is live.
        /// </summary>
        internal static void RegisterRoundAndSession(string name, Action reset)
        {
            Register(RoundPoint.PlayersRevived, name, reset);
            Register(RoundPoint.SessionStarted, name, reset);
        }

        /// <summary>How many resets are registered at <paramref name="point"/>.</summary>
        internal static int Count(RoundPoint point) => EntriesAt(point).Count;

        /// <summary>
        /// Runs every reset registered at <paramref name="point"/> and returns how many threw.
        /// </summary>
        internal static int Raise(RoundPoint point)
        {
            List<Entry> entries = EntriesAt(point);
            int failures = 0;

            // By index, and the count read each time: a reset may register another one.
            for (int i = 0; i < entries.Count; i++)
            {
                Entry entry = entries[i];
                try
                {
                    entry.Reset();
                }
                catch (Exception e)
                {
                    failures++;
                    Report($"Round reset '{entry.Name}' failed at {point}; the other resets still ran: {e}");
                }
            }

            return failures;
        }

        /// <summary>Forgets every registration and the failure report. For the regression suite.</summary>
        internal static void ClearRegistrations()
        {
            for (int i = 0; i < Entries.Length; i++)
                Entries[i].Clear();
            _reportFailure = null;
        }

        private static List<Entry> EntriesAt(RoundPoint point)
        {
            int index = (int)point;
            if (index < 0 || index >= PointCount)
                throw new ArgumentOutOfRangeException(nameof(point), point, "Unknown round point.");
            return Entries[index];
        }

        private static void Report(string message)
        {
            Action<string> report = _reportFailure;
            if (report == null)
                return;

            try
            {
                report(message);
            }
            catch (Exception)
            {
                // A report that fails must not undo what the reset loop guarantees.
            }
        }

        private static List<Entry>[] NewTable()
        {
            var table = new List<Entry>[PointCount];
            for (int i = 0; i < table.Length; i++)
                table[i] = new List<Entry>();
            return table;
        }
    }
}
