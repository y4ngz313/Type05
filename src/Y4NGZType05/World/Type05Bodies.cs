using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using Dawn;
using DunGen.Graph;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05.World
{
    /// <summary>
    /// Builds the round's level facts and stands its dormant bodies on the host once the interior exists, keeps each
    /// body's pose by index, and clears the round on every machine.
    /// </summary>
    internal static class Type05Bodies
    {
        private static readonly List<Type05PlannedBody> Planned = new List<Type05PlannedBody>(Type05DormantTuning.MaxBodies);
        private static readonly List<Vector3> Positions = new List<Vector3>(Type05DormantTuning.MaxBodies);
        private static readonly List<float> Yaws = new List<float>(Type05DormantTuning.MaxBodies);
        private static Type05CoreSpots _spots;
        private static int _generation;

        // The search for spots costs 50 to 400 ms. After the landing it takes this much of each frame.
        private const double SearchMillisecondsPerFrame = 3.0;

        /// <summary>The measured stand height and body diameter, in metres, the placement asks Core to fit.</summary>
        internal static void Configure(float standHeight, float bodyDiameter)
        {
            _spots = new Type05CoreSpots(standHeight, bodyDiameter);
        }

        /// <summary>
        /// Where body index stands now; host only: the pose its prop's state moved it to at a hand-over, else the one it
        /// was placed at this round.
        /// </summary>
        internal static bool TryGetPose(int index, out Vector3 position, out float yaw)
        {
            if (index < 0 || index >= Positions.Count)
            {
                position = default;
                yaw = 0f;
                return false;
            }

            if (Type05Body.TryGet(index, out Type05Body body) && body.State.HasPose)
            {
                Type05BodyState moved = body.State;
                position = new Vector3(moved.X, moved.Y, moved.Z);
                yaw = moved.Yaw;
                return true;
            }

            position = Positions[index];
            yaw = Yaws[index];
            return true;
        }

        internal static void Place(RoundManager round)
        {
            if (round == null || !round.IsServer || _spots == null)
                return;

            Reset("place", isServer: true);
            Type05LevelFacts.Build(round);
            // Read the refreshed spawn list before closing the roll gate or yielding to other mods.
            SelectableLevel level = round.currentLevel;
            DungeonFlow flow = round.dungeonGenerator?.Generator?.DungeonFlow;
            int weight = 0;
            int wanted = 0;
            try
            {
                weight = Weight(level, flow);
                Type05Config config = Plugin.ModConfig;
                wanted = level != null
                    ? Type05BodyCount.For(level.riskLevel, config.Enabled.Value, weight,
                        config.DormantBodiesLowRisk.Value, config.DormantBodiesMediumRisk.Value, config.DormantBodiesHighRisk.Value)
                    : 0;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Type05] could not determine body count: {e}");
            }

            Type05Wake.BeginRound(0);
            ObjectiveWait wait = default;
            if (wanted > 0 && wait.Poll() == PlacementTurn.Waiting)
            {
                round.StartCoroutine(PlaceAfterObjectives(round, wait, _generation, level, flow, weight, wanted));
                return;
            }
            // Still behind the loading screen, where one long frame is better than a late body.
            Drain(PlaceBodies(level, flow, weight, wanted, null));
        }

        private static void Drain(IEnumerator steps)
        {
            while (steps.MoveNext())
            {
            }
        }

        private static IEnumerator PlaceAfterObjectives(RoundManager round, ObjectiveWait wait, int generation,
            SelectableLevel level, DungeonFlow flow, int weight, int wanted)
        {
            var dungeon = round.dungeonGenerator?.Generator?.CurrentDungeon;
            bool SameRound() => generation == _generation && round && round.IsServer && round.isActiveAndEnabled
                && !Type05Wake.Rules.Closed && dungeon != null && ReferenceEquals(level, round.currentLevel)
                && ReferenceEquals(dungeon, round.dungeonGenerator?.Generator?.CurrentDungeon);
            while (true)
            {
                yield return null;
                if (!SameRound())
                    yield break;

                PlacementTurn turn = wait.Poll();
                if (turn == PlacementTurn.Waiting) continue;
                if (turn == PlacementTurn.Expired)
                {
                    Plugin.Log.LogInfo("[Type05] no dormant bodies this round because required objective placement timed out.");
                    yield break;
                }

                break;
            }

            // Everyone is on the ground by now, so the search gives the frame back every few milliseconds.
            IEnumerator place = PlaceBodies(level, flow, weight, wanted, SearchMillisecondsPerFrame);
            try
            {
                while (place.MoveNext())
                {
                    yield return null;
                    if (SameRound())
                        continue;

                    // A reset has already released what this search reserved; any other end releases it here.
                    if (generation == _generation)
                        ForgetPlan();
                    yield break;
                }
            }
            finally
            {
                (place as IDisposable)?.Dispose();
            }
        }

        /// <summary>Nothing is spawned yet, so every reservation this round made belongs to an unspawned spot.</summary>
        private static void ForgetPlan()
        {
            Planned.Clear();
            _spots.Clear(release: true);
        }

        /// <summary>
        /// Plans the bodies, one slice of millisecondsPerFrame per move (null plans them in one move), then spawns them.
        /// </summary>
        private static IEnumerator PlaceBodies(SelectableLevel level, DungeonFlow flow, int weight, int wanted, double? millisecondsPerFrame)
        {
            Stopwatch slice = new Stopwatch();
            double totalMilliseconds = 0.0;
            double worstMilliseconds = 0.0;
            int frames = 0;
            _spots.SliceSpent = millisecondsPerFrame.HasValue
                ? () => slice.Elapsed.TotalMilliseconds >= millisecondsPerFrame.Value
                : (Func<bool>)null;
            IEnumerator plan = Type05BodyPlanner.Plan(wanted, Type05Wake.Random, _spots, Planned);
            try
            {
                bool searching = true;
                while (searching)
                {
                    slice.Restart();
                    try
                    {
                        // Core also hands back between two grids of a search nobody asked to stop.
                        do searching = plan.MoveNext();
                        while (searching && (!millisecondsPerFrame.HasValue || slice.Elapsed.TotalMilliseconds < millisecondsPerFrame.Value));
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogError($"[Type05] body placement failed; placing no bodies this round: {e}");
                        ForgetPlan();
                        searching = false;
                    }

                    double spent = slice.Elapsed.TotalMilliseconds;
                    totalMilliseconds += spent;
                    worstMilliseconds = Math.Max(worstMilliseconds, spent);
                    frames++;
                    if (searching)
                        yield return null;
                }
            }
            finally
            {
                (plan as IDisposable)?.Dispose();
            }

            slice.Restart();
            int backToWall = 0;
            int freeStanding = 0;
            for (int i = 0; i < Planned.Count; i++)
            {
                Type05PlannedBody planned = Planned[i];
                if (!TrySpawnBody(planned.Spot, Positions.Count))
                {
                    _spots.Release(i);
                    continue;
                }

                if (planned.Rule == Type05PlacementRule.BackToWall)
                    backToWall++;
                else
                    freeStanding++;
            }

            int placed = Positions.Count;
            Type05Wake.Rules.FinishPlacement(placed);
            Type05Wake.ApplyGate();
            totalMilliseconds += slice.Elapsed.TotalMilliseconds;

            Type05PlacementSpec wall = _spots.BackToWall;
            Type05PlacementSpec free = _spots.FreeStanding;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] bodies placed moon='{(level != null ? level.PlanetName : "<none>")}' risk='{(level != null ? level.riskLevel : string.Empty)}' interior='{(flow != null ? flow.name : "<none>")}' weight={weight} wanted={wanted} placed={placed} backToWall={backToWall} freeStanding={freeStanding} standHeight={_spots.StandHeight:F2} diameter={_spots.BodyDiameter:F2} wallHeight={wall.Height:F2} wallProbeTop={Type05PlacementSpec.BackToWallProbeTop(wall.Height):F2} freeHeight={free.Height:F2} freeCeiling={Type05PlacementSpec.FreeStandingCeiling(free.Height):F2} ms={totalMilliseconds:F1} frames={frames} worstFrameMs={worstMilliseconds:F1}"));
        }

        /// <summary>
        /// Clears the round. Every machine first lets go of every catch hold it shows or lives. The server despawns
        /// every robot still spawned, leaving the power budget alone, then every body, and releases each reservation by
        /// its handle. Every machine forgets its robots, bodies, CCTV feeds, level facts and door map, lets go of every
        /// weld, seal guard and weld prompt it still shows, and forgets its input locks, the catch survivors and spares
        /// (after the despawn, so a spare a despawned catch records is forgotten too) and the collision rows its catch
        /// queries read, and the roll gate opens. The server forgets the poses, handles and rules; at a session start
        /// every machine does, since one that hosted the last session may now be a client, which drops its handles
        /// without releasing them.
        /// </summary>
        internal static void Reset(string reason, bool isServer, bool sessionStart = false)
        {
            _generation++;
            Type05VictimHold.ReleaseEvery(reason);
            int robots = Type05AI.DespawnAll();
            int despawned = Type05Body.DespawnAll();
            Type05CctvBridge.Reset();
            Type05LevelFacts.Clear(reason);
            Type05DoorMap.Clear(reason);
            Type05WeldHold.ReleaseEvery(reason);
            int released = 0;
            bool forgetRound = isServer || sessionStart;
            if (forgetRound)
            {
                released = _spots != null ? _spots.Clear(release: isServer) : 0;
                Planned.Clear();
                Positions.Clear();
                Yaws.Clear();
            }

            Type05Wake.Reset(forgetRound);
            PlayerInputLock.ClearAll();
            Type05PlayerCapsule.ForgetRows();
            Type05AI.ResetCatchHistory(sessionStart);
            Plugin.Log.LogInfo($"[Type05] round reset ({reason}, {(isServer ? "server" : "client")}): robots despawned={robots} bodies despawned={despawned} reservations released={released}");
        }

        /// <summary>Despawns body index on the server; false when it is not spawned here.</summary>
        internal static bool DespawnBody(int index)
        {
            if (!Type05Body.TryGet(index, out Type05Body body) || !body.IsServer || !body.IsSpawned)
                return false;

            body.DespawnOwn();
            return true;
        }

        private static int Weight(SelectableLevel level, DungeonFlow flow)
        {
            if (level == null || flow == null)
                return 0;

            bool found = false;
            int maxRarity = int.MinValue;
            List<SpawnableEnemyWithRarity> enemies = level.Enemies;
            if (enemies != null)
            {
                for (int i = 0; i < enemies.Count; i++)
                {
                    SpawnableEnemyWithRarity entry = enemies[i];
                    if (entry == null || entry.enemyType == null)
                        continue;

                    bool match = (Plugin.Type05EnemyType != null && ReferenceEquals(entry.enemyType, Plugin.Type05EnemyType))
                        || string.Equals(entry.enemyType.enemyName, Plugin.EnemyName, StringComparison.OrdinalIgnoreCase);
                    if (!match)
                        continue;

                    found = true;
                    if (entry.rarity > maxRarity)
                        maxRarity = entry.rarity;
                }
            }

            int dawnWeight = 0;
            if (Plugin.SpawnWeights != null)
            {
                DawnMoonInfo moon = SelectableLevelExtensions.GetDawnInfo(level);
                DawnDungeonInfo dungeon = DungeonFlowExtensions.GetDawnInfo(flow);
                dawnWeight = Plugin.SpawnWeights.GetWeight(new SpawnWeightContext(moon, dungeon, null));
            }

            return Type05BodyCount.LevelWeight(found, found ? maxRarity : 0, dawnWeight);
        }

        // A failed spawn leaves neither a network body nor a local one behind.
        private static bool TrySpawnBody(Type05Spot spot, int index)
        {
            Vector3 position = new Vector3(spot.X, spot.Y, spot.Z);
            GameObject instance = null;
            try
            {
                instance = UnityEngine.Object.Instantiate(Plugin.DormantBodyPrefab, position, Quaternion.Euler(0f, spot.Yaw, 0f));
                // Kept at the scene root: no network parent, and the level scene's unload removes it.
                Type05Body.PendingIndex = index;
                instance.GetComponent<NetworkObject>().Spawn(destroyWithScene: true);
                Positions.Add(position);
                Yaws.Add(spot.Yaw);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[Type05] dormant body {index} failed to spawn; skipping it: {e}");
                if (instance != null)
                {
                    NetworkObject networkObject = instance.GetComponent<NetworkObject>();
                    if (networkObject != null && networkObject.IsSpawned)
                        instance.GetComponent<Type05Body>().DespawnOwn();
                    else
                        UnityEngine.Object.Destroy(instance);
                }

                return false;
            }
            finally
            {
                Type05Body.PendingIndex = Type05State.NoBody;
            }
        }
    }
}
