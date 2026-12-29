using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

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
    internal sealed class ActorHit : EnemyAICollisionDetect, IHittable
    {
        internal int Index;
        bool IHittable.Hit(int force, Vector3 direction, PlayerControllerB player, bool playHitSFX, int hitID)
        {
            if (!mainScript || mainScript.isEnemyDead) return false;
            return ((AutomatonAI)mainScript).RequestHit(Index, player, force);
        }
    }

    // One vanilla enemy and one ownership boundary. The other stage performers have local nav
    // agents on the server and no independent spawn, power or ownership bookkeeping.
    public sealed partial class AutomatonAI : EnemyAI
    {
        private readonly NetworkVariable<Frame> first = new();
#if ENSEMBLE
        private readonly NetworkVariable<Frame> second = new();
        private readonly NetworkVariable<Frame> third = new();
        private readonly NetworkVariable<Frame> fourth = new();
        private readonly EmployeeLift employee = new();
        private readonly FoxyPounce foxyPounce = new();
#endif
        private readonly ServerOwnershipGuard authority = new();
        private readonly Dictionary<ulong, Vector3> positions = new();
        private readonly HashSet<ulong> moving = new();
        private Actor[] actors;
        private double nextSample;
        private double Now => NetworkManager.ServerTime.Time;
        private static StartOfRound Round => StartOfRound.Instance;

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
#if ENSEMBLE
            if (IsServer && !StageSites.Active) StageSites.Active = this;
#endif
        }

        public override void Start()
        {
            currentSearch ??= new AISearchRoutine();
            base.Start();
            ventAnimationFinished = true;
            moveTowardsDestination = movingTowardsTargetPlayer = false;
            agent.enabled = IsServer;
#if ENSEMBLE
            if (IsServer && (!Hall.Live || StageSites.Active != this))
            {
                NetworkObject.Despawn();
                return;
            }
            if (IsServer) Hall.Live.Arm(true);
            var wires = new[] { first, second, third, fourth };
            const int role = 0;
#else
            var wires = new[] { first };
#if RAFTER
            const int role = 4;
#elif RESONATOR
            const int role = 5;
#else
            const int role = 6;
#endif
#endif
            actors = new Actor[wires.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                var root = transform.Find("Actor" + i);
                var rig = new Rig(root, role+i);
                var target = new GameObject("Contact") { layer = 19, tag = "Enemy" };
                target.transform.SetParent(root, false);
                target.AddComponent<Rigidbody>().isKinematic = true;
                var hit = target.AddComponent<CapsuleCollider>();
                hit.isTrigger = true;
                hit.height = 1.95f;
                hit.radius = .47f;
                var relay = target.AddComponent<ActorHit>();
                relay.mainScript = this;
                relay.Index = i;
                NavMeshAgent motor = IsServer ? agent : null;
#if ENSEMBLE
                if (IsServer)
                {
                    Vector3 mark = Hall.Live.Mark(i);
                    if (Routes.Sample(mark, .8f, out var nav)) mark = nav;
                    if (i == 0) motor.Warp(mark);
                    else
                    {
                        var driver = new GameObject("Stage motor " + i);
                        driver.transform.SetPositionAndRotation(mark, Hall.Live.Site(i).rotation);
                        motor = driver.AddComponent<NavMeshAgent>();
                    }
                }
#endif
                var a = actors[i] = new Actor(i, rig, wires[i], hit, motor);
                if (IsServer)
                {
                    Begin(a, Now);
                    a.Publish(Now);
                }
            }
        }

        public override void OnNetworkDespawn()
        {
            Cleanup();
            base.OnNetworkDespawn();
        }

        private void Cleanup()
        {
#if ENSEMBLE
            employee.Stop();
            foxyPounce.Stop();
            if (StageSites.Active == this)
            {
                if (IsServer && Hall.Live && Hall.Live.IsSpawned) Hall.Live.Arm(false);
                StageSites.Active = null;
            }
            if (actors != null)
                foreach (var actor in actors)
                {
                    actor?.Rig.Release();
                    if (actor != null && actor.Index != 0 && actor.Nav) Destroy(actor.Nav.gameObject);
                }
#endif
            actors = null;
        }

        // This actor moves only through its current action. The base interval must not assign a chase path.
        public override void DoAIInterval() { }

        public override void Update()
        {
            if (!IsSpawned || actors == null || !Round) return;
            double now = Now;
            // Keep vanilla's stun semantics on observers too. Zero still counts as invulnerable.
            if (stunnedIndefinitely <= 0)
            {
                if (stunNormalizedTimer >= 0) stunNormalizedTimer -= Time.deltaTime / enemyType.stunTimeMultiplier;
                else
                {
                    stunnedByPlayer = null;
                    if (postStunInvincibilityTimer >= 0) postStunInvincibilityTimer -= Time.deltaTime * 5;
                }
            }
#if !ENSEMBLE
            // The vanilla death RPC isn't replayed when someone joins after the kill.
            if (!IsServer && !isEnemyDead && first.Value.Action == Act.Dead) base.KillEnemy();
#endif
            if (IsServer && !isEnemyDead)
            {
                authority.Ensure(this, Plugin.Log);
                if (Round.shipIsLeaving || Round.inShipPhase || Round.allPlayersDead)
                {
#if ENSEMBLE
                    CancelLifts(now);
                    CancelFoxyCatch(now);
#endif
                    foreach (var a in actors)
                        if (a.Nav.isActiveAndEnabled && a.Nav.isOnNavMesh) a.Nav.isStopped = true;
                    return;
                }
                if (now >= nextSample)
                {
                    nextSample = now + .16;
                    moving.Clear();
                    foreach (var p in Round.allPlayerScripts)
                    {
                        if (!Routes.Inside(p)) continue;
                        var pos = p.transform.position;
                        if (positions.TryGetValue(p.playerClientId, out var last) &&
                            Vector3.ProjectOnPlane(pos-last, Vector3.up).sqrMagnitude > .0064f) moving.Add(p.playerClientId);
                        positions[p.playerClientId] = pos;
                    }
                }
                ResolveCatches(now);
                Tick(now);
                foreach (var a in actors) a.Publish(now);
            }
            else if (!IsServer && first.Value.Action != Act.None)
            {
                serverPosition = first.Value.Position;
                float blend = (serverPosition-transform.position).sqrMagnitude > 6 ? 1 : 1-Mathf.Exp(-25*Time.deltaTime);
                transform.position = Vector3.Lerp(transform.position, serverPosition, blend);
            }
        }

        private void LateUpdate()
        {
            if (!IsSpawned || actors == null) return;
            foreach (var a in actors) a.Render(Now, IsServer);
#if ENSEMBLE
            employee.Present(actors, Now);
            foxyPounce.Present(actors, Now);
            PresentWarning(fourth.Value);
            if (Hall.Live) Hall.Live.Curtain(fourth.Value.Action, (float)(Now - fourth.Value.Since));
#endif
        }

        private PlayerControllerB Find(Actor a, float range, bool scan = false)
        {
            PlayerControllerB result = null;
            foreach (var p in Round.allPlayerScripts)
            {
                if (!Routes.Inside(p) || !Routes.Targetable(this, p)) continue;
                Vector3 delta = p.transform.position - a.Position;
                float d = delta.magnitude;
                if (d > range || !Routes.Clear(a.Face, Routes.Eye(p))) continue;
                if (scan && !Rules.CanSee(d, moving.Contains(p.playerClientId), Vector3.Dot(a.Forward, delta.normalized), true)) continue;
                result = p;
                range = d;
            }
            return result;
        }

        private static void Lock(Actor a, PlayerControllerB p, double now)
        {
#if ENSEMBLE
            a.Set(Act.Windup, now, ClassicPlayback.Reach);
#else
            a.Set(Act.Windup, now, .62);
#endif
            a.Turn(p.transform.position);
            a.Victim = p;
        }

        private void Contact(Actor a, double now)
        {
            var p = a.Victim;
            if (Routes.Inside(p) && Routes.Targetable(this, p))
            {
                Vector3 delta = p.transform.position - a.Position;
                bool landed = Rules.AttackLands(true, true, delta.magnitude, Vector3.Dot(a.Forward, delta.normalized),
                    Routes.Clear(a.Face, Routes.Eye(p)));
#if ENSEMBLE
                landed = landed && CanLift(a, p);
#endif
                if (landed)
                {
#if ENSEMBLE
                    a.Turn(p.transform.position);
#endif
                    if (TryStrike(a, p, now)) return;
                }
            }
            a.Set(Act.Glitch, now, 2.2);
        }

        private bool TryStrike(Actor a, PlayerControllerB p, double now)
        {
            // Revalidate the same player slot after a windup or ownership change.
            ulong slot = p.playerClientId;
            if (Routes.Slot(slot) != p) return false;
#if ENSEMBLE
            a.Set(Act.Strike, now, ClassicPlayback.Paired(a.Index) ? ClassicPlayback.Recovery : 1.65);
#else
            a.Set(Act.Strike, now, 1.65);
#endif
            a.Victim = p;
            a.CaughtSlot = slot;
            a.CaughtOwner = p.OwnerClientId;
#if ENSEMBLE
            a.StationCatch = a.Index == 3 && StationBridge.TryGetSeatedOperator(out var op) && op == p;
#endif
            return true;
        }

        private void ResolveCatches(double now)
        {
            foreach (var a in actors)
            {
                var victim = a.Victim;
#if ENSEMBLE
                if (ClassicPlayback.Paired(a.Index))
                {
                    ResolveLift(a, victim, now);
                    continue;
                }
                if (a.Index == 3)
                {
                    ResolveFoxyCatch(a, victim, now);
                    continue;
                }
#endif
                if (!victim || !Rules.FinishCatch(a.State, now - a.Since, Routes.Alive(victim),
                        a.CaughtSlot, victim.playerClientId, a.CaughtOwner, victim.OwnerClientId)) continue;
                // Consume once, before the owner RPC. Set() clears pending catches on every transition.
                a.Victim = null;
#if ENSEMBLE
                if (Plugin.TraceEncounter.Value)
                    Plugin.Log.LogInfo($"[Stage {now:F2}] performer={a.Index} confirmed catch, sending kill.");
#endif
                KillTargetClientRpc(a.CaughtSlot, a.Forward);
            }
        }

        [ClientRpc]
        private void KillTargetClientRpc(ulong slot, Vector3 forward)
        {
            var victim = VictimRpc.LocalVictimFromSlot(slot);
            bool killLocal = Routes.Alive(victim) && victim.IsOwner;
#if ENSEMBLE
            try
            {
                if (killLocal)
                {
                    if (Routes.IsLocalPlayer(victim))
                        StationBridge.TryForceExitLocalOperator(victim, "afterhours-foxy-kill");
                    victim.KillPlayer(forward * 6, true, CauseOfDeath.Mauling);
                }
            }
            finally
            {
                foxyPounce.NotifyKilled(slot, NetworkManager ? Now : 0);
            }
#else
            if (killLocal)
                victim.KillPlayer(forward * 6, true, CauseOfDeath.Mauling);
#endif
        }

        internal bool RequestHit(int index, PlayerControllerB player, int force)
        {
            if (!IsSpawned || actors == null || force <= 0) return false;
            if (player && player.IsOwner) HitActorServerRpc(index, force);
            else if (!player && IsServer) Damage(index, force);
            else return false;
            return true;
        }

        [ServerRpc(RequireOwnership = false)]
        private void HitActorServerRpc(int index, int force, ServerRpcParams message = default)
        {
            if (actors == null || (uint)index >= actors.Length || force < 1) return;
            var p = Routes.Sender(message.Receive.SenderClientId);
            if (!Routes.Inside(p)) return;
            var a = actors[index];
            var from = p.gameplayCamera.transform.position;
            if ((from-a.Face).sqrMagnitude > 6*6 || !Routes.Clear(from, a.Face)) return;
            Damage(index, force);
        }

        public override void HitEnemy(int force = 1, PlayerControllerB playerWhoHit = null, bool playHitSFX = false, int hitID = -1)
        {
            // Only the per-actor collider has both the slot and an attributable hit.
            // Do not accept an anonymous vanilla hit RPC here.
        }

        private void Damage(int index, int force)
        {
            var a = actors[index];
            if (isEnemyDead || !Rules.CanHit(a.State) || Now < a.NextHit) return;
            a.NextHit = Now + .32;
            a.Damage += Mathf.Clamp(force, 1, 3);
            Hurt(a, Now);
            a.Publish(Now);
        }
    }
}
