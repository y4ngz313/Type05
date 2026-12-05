using UnityEngine;
using UnityEngine.AI;

namespace Y4NGZMonsters.Shared
{
    /// <summary>Stun edge reported by <see cref="EnemyStun.TrackStun"/>.</summary>
    internal enum StunEdge
    {
        /// <summary>The stun state did not change since the last call.</summary>
        None,

        /// <summary>The enemy became stunned this frame.</summary>
        Started,

        /// <summary>The stun wore off this frame.</summary>
        Ended,
    }

    /// <summary>
    /// Vanilla stun baseline for every Anomalies creature. Vanilla
    /// <c>SetEnemyStunned</c> runs on every machine (stun grenade, zap gun, fall stun)
    /// and <c>EnemyAI.Update</c> only counts <c>stunNormalizedTimer</c> down; each
    /// subclass has to halt itself. Adoption pattern:
    /// <list type="number">
    /// <item>Call <see cref="TrackStun"/> once per frame in Update after <c>base.Update()</c>
    /// on every machine; on <see cref="StunEdge.Started"/>/<see cref="StunEdge.Ended"/> set the
    /// animator's stunned bool if the controller has one.</item>
    /// <item>On the server, at the top of the tick and of DoAIInterval, while
    /// <see cref="IsStunned"/>: call <see cref="HoldAgent"/>, pause windup/attack timers,
    /// cancel pending attacks, and skip destination writes and navigation recovery.
    /// Reject damage events (animation events, hit volumes) while stunned.</item>
    /// <item>NEVER call <c>agent.ResetPath()</c> for a stun: it makes
    /// <c>remainingDistance</c> read Infinity and the vanilla <c>AISearchRoutine</c>
    /// advances on exactly that value.</item>
    /// <item>On <see cref="StunEdge.Ended"/> on the server, call <see cref="ReleaseAgent"/>
    /// and re-apply the current state's agent configuration.</item>
    /// </list>
    /// </summary>
    internal static class EnemyStun
    {
        /// <summary>True while a timed or indefinite stun is active on this machine.</summary>
        internal static bool IsStunned(this EnemyAI ai)
        {
            return ai.stunNormalizedTimer > 0f || ai.stunnedIndefinitely > 0;
        }

        /// <summary>
        /// Compares the current stun state against <paramref name="wasStunned"/>, stores
        /// the new state in it and reports the transition. Allocation-free; call once per frame.
        /// </summary>
        internal static StunEdge TrackStun(this EnemyAI ai, ref bool wasStunned)
        {
            bool stunned = ai.IsStunned();
            if (stunned == wasStunned)
                return StunEdge.None;

            wasStunned = stunned;
            return stunned ? StunEdge.Started : StunEdge.Ended;
        }

        /// <summary>
        /// Freezes the NavMeshAgent in place without clearing its path. Idempotent, so it
        /// may run every stunned frame to cover an agent that reached the NavMesh mid-stun.
        /// </summary>
        internal static void HoldAgent(this EnemyAI ai)
        {
            NavMeshAgent agent = ai.agent;
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                return;

            agent.isStopped = true;
            agent.velocity = Vector3.zero;
        }

        /// <summary>
        /// Lets the NavMeshAgent resume the path it held through the stun. The isOnNavMesh
        /// guard stays: Unity rejects the isStopped setter off the NavMesh with an error and
        /// no effect. An off-mesh agent is outside the crowd system and only returns through
        /// Warp or re-enabling, which re-adds it with isStopped cleared, so skipping the write
        /// here cannot leave it frozen.
        /// </summary>
        internal static void ReleaseAgent(this EnemyAI ai)
        {
            NavMeshAgent agent = ai.agent;
            if (agent == null || !agent.enabled || !agent.isOnNavMesh)
                return;

            agent.isStopped = false;
        }
    }
}
