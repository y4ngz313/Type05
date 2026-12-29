#if !ENSEMBLE
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.AI;

#if RAFTER
namespace AfterHours.Overhead
#elif RESONATOR
namespace AfterHours.Acoustic
#elif MIRAGE
namespace AfterHours.Optical
#else
namespace AfterHours
#endif
{
    public sealed partial class AutomatonAI
    {
        private double repath;
        private static void Begin(Actor a, double now) => a.Set(Act.Stalk, now, 5);

        public override void KillEnemy(bool destroy = false)
        {
            if (isEnemyDead) return;
            if (IsServer && IsSpawned && actors != null)
            {
                Actor a = actors[0];
                a.Set(Act.Dead, Now);
                a.Publish(Now);
            }
            base.KillEnemy(destroy);
        }

        private void Hurt(Actor a, double now)
        {
            enemyHP = PluginInfo.Health - a.Damage;
            if (enemyHP <= 0)
            {
                authority.Ensure(this, Plugin.Log);
                KillEnemyOnOwnerClient();
            }
            else a.Set(Act.Glitch, now, 1.7);
        }

        private void Tick(double now)
        {
            Actor a = actors[0];
            if (a.State == Act.Dead) return;
            if (Rules.Stunned(a.State) || a.State == Act.Strike)
            {
                if (now >= a.Until) Begin(a, now);
                return;
            }
            bool flash = false;
#if RAFTER
            flash = a.Flash(Time.deltaTime);
#endif
            if (flash || stunNormalizedTimer > 0 || stunnedIndefinitely > 0)
            {
                a.Set(flash ? Act.Blinded : Act.Glitch, now, 2.65);
                return;
            }
            if (a.State == Act.Windup)
            {
                if (now >= a.Until) Contact(a, now);
                return;
            }
            Hunt(a, now);
        }

        private void Patrol(Actor a, double now, PlayerControllerB p, float speed)
        {
            if (now < repath || !a.Nav.isOnNavMesh) return;
            repath = now + .4;
            if (p) a.Go(p.transform.position, speed);
            else if (!a.Nav.pathPending && (!a.Nav.hasPath || a.Nav.remainingDistance < .6f)
                && allAINodes != null && allAINodes.Length > 0)
                a.Go(allAINodes[Random.Range(0, allAINodes.Length)].transform.position, speed);
        }
    }
}
#endif
