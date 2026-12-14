using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZMonsters.Shared.Possession
{
    /// <summary>One possessed creature's steering and pose-replication bookkeeping. The default value is idle.</summary>
    internal struct PossessionNavState
    {
        internal Vector3 LastDestination;
        internal bool HasDestination;
        internal float NextRepathAt;
        internal float NextPoseSyncAt;
    }

    /// <summary>
    /// Server-side movement for a possessed creature: real NavMeshAgent destinations a few metres along the
    /// wanted direction, so the creature's own speed, acceleration, off-mesh links and walk presentation
    /// apply, and the position and yaw replication vanilla's suppressed DoAIInterval would have sent.
    /// </summary>
    internal static class PossessionAgentSteering
    {
        internal const float LookAheadMeters = 4.5f;
        // Vanilla's private stuck-swim bookkeeping (EnemyAI.SyncPositionToClients).
        private static readonly AccessTools.FieldRef<EnemyAI, float> SwimTimer = AccessTools.FieldRefAccess<EnemyAI, float>("enemySwimTimer");
        private static readonly AccessTools.FieldRef<EnemyAI, bool> Swimming = AccessTools.FieldRefAccess<EnemyAI, bool>("swimming");
        internal const float PoseSyncIntervalSeconds = 0.1f;
        private const float RepathIntervalSeconds = 0.06f;
        private const float RepathMinDeltaSqr = 0.09f;
        private const float PoseSyncPositionThreshold = 0.02f;

        internal static bool AgentReady(NavMeshAgent agent) => agent != null && agent.enabled && agent.isOnNavMesh;

        internal static void Reset(ref PossessionNavState state) => state = default;

        /// <summary>Paths toward a point ahead along <paramref name="worldDirection"/>; nothing while on an off-mesh link.</summary>
        internal static void Steer(EnemyAI enemy, ref PossessionNavState state, Vector3 worldDirection, float serverNow,
            float lookAheadMeters = LookAheadMeters)
        {
            NavMeshAgent agent = enemy != null ? enemy.agent : null;
            if (!AgentReady(agent) || agent.isOnOffMeshLink)
                return;

            agent.isStopped = false;
            int areaMask = agent.areaMask != 0 ? agent.areaMask : NavMesh.AllAreas;
            Vector3 origin = enemy.transform.position;
            float verticalVelocity = agent.velocity.y;
            bool sloped = Mathf.Abs(verticalVelocity) > 0.35f;
            float lookAhead = sloped ? Mathf.Min(lookAheadMeters, 2.5f) : lookAheadMeters;
            float verticalOffset = sloped ? Mathf.Clamp(verticalVelocity * 0.4f, -1.5f, 1.5f) : 0f;
            Vector3 target = ResolveAheadTarget(origin, worldDirection, lookAhead, verticalOffset, areaMask);

            if (!agent.hasPath
                || !state.HasDestination
                || (target - state.LastDestination).sqrMagnitude >= RepathMinDeltaSqr
                || serverNow >= state.NextRepathAt)
            {
                agent.SetDestination(target);
                state.LastDestination = target;
                state.HasDestination = true;
                state.NextRepathAt = serverNow + RepathIntervalSeconds;
            }
        }

        /// <summary>Stops the agent where it stands, easing its velocity down by <paramref name="deceleration"/> m/s².</summary>
        internal static void Stop(EnemyAI enemy, ref PossessionNavState state, float deceleration, float dt)
        {
            state.HasDestination = false;
            NavMeshAgent agent = enemy != null ? enemy.agent : null;
            if (!AgentReady(agent) || agent.isOnOffMeshLink)
                return;

            agent.isStopped = true;
            if (agent.hasPath)
                agent.ResetPath();
            float step = deceleration > 0f && dt > 0f ? deceleration * dt : float.PositiveInfinity;
            agent.velocity = Vector3.MoveTowards(agent.velocity, Vector3.zero, step);
        }

        /// <summary>
        /// At most every <see cref="PoseSyncIntervalSeconds"/>: the position through vanilla's own RPC with a fine
        /// threshold. Vanilla's owner Update already replicates the yaw once it turns by more than 6 degrees. Vanilla
        /// counts every motionless sync of an outside land-only monster toward a stuck trip that turns on water pathing
        /// after 15 s and later teleports it; a possessed monster standing still is not stuck, so the count restarts.
        /// </summary>
        internal static void SyncPose(EnemyAI enemy, ref PossessionNavState state, float serverNow)
        {
            if (enemy == null || !enemy.IsServer || serverNow < state.NextPoseSyncAt)
                return;

            state.NextPoseSyncAt = serverNow + PoseSyncIntervalSeconds;
            float savedThreshold = enemy.updatePositionThreshold;
            enemy.updatePositionThreshold = Mathf.Min(savedThreshold, PoseSyncPositionThreshold);
            try
            {
                enemy.SyncPositionToClients();
            }
            finally
            {
                enemy.updatePositionThreshold = savedThreshold;
            }

            if (!Swimming(enemy))
                SwimTimer(enemy) = 0f;
        }

        private static Vector3 ResolveAheadTarget(Vector3 origin, Vector3 direction, float lookAhead, float verticalOffset, int areaMask)
        {
            Vector3 candidate = origin + direction * lookAhead + Vector3.up * verticalOffset;
            if (!NavMesh.Raycast(origin, candidate, out NavMeshHit rayHit, areaMask))
                return candidate;
            if (rayHit.distance >= 0.75f)
                return rayHit.position;

            // Stairs, ramps and link edges can clip a flat raycast: sample ahead before sliding along the wall.
            if (NavMesh.SamplePosition(origin + direction * 2.5f + Vector3.up * verticalOffset, out NavMeshHit sampleHit, 2f, areaMask))
            {
                Vector3 sampleDelta = sampleHit.position - rayHit.position;
                sampleDelta.y = 0f;
                if (Vector3.Dot(sampleDelta, direction) > 0.5f)
                    return sampleHit.position;
            }

            Vector3 slide = Vector3.ProjectOnPlane(direction, rayHit.normal);
            slide.y = 0f;
            if (slide.sqrMagnitude > 0.05f)
            {
                Vector3 slideCandidate = origin + slide.normalized * 2.5f;
                if (!NavMesh.Raycast(origin, slideCandidate, out NavMeshHit slideHit, areaMask))
                    return slideCandidate;
                if (slideHit.distance >= 0.5f)
                    return slideHit.position;
            }

            return rayHit.position;
        }
    }
}
