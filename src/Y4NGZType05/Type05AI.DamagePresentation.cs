using System;
using UnityEngine;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // Every machine: the next spark burst of the current shutdown or fall clip, as an index into its spark times.
        private int _sparkNext;

        // Every machine: each body's broken plate as a loose part on this machine only, the mesh baked for it and its
        // own reference to the blood composite it showed at the break, by body index; the last slot is a robot's that
        // rose without a body.
        private readonly GameObject[] _loosePlates = new GameObject[Type05DormantTuning.MaxBodies + 1];
        private readonly Mesh[] _loosePlateMeshes = new Mesh[Type05DormantTuning.MaxBodies + 1];
        private readonly RenderTexture[] _loosePlateCoats = new RenderTexture[Type05DormantTuning.MaxBodies + 1];

        // Every machine, at each new state and at the spawn apply: vanilla's shown health, the attached plate, a live
        // break's loose plate, the spark cursor and a kill that waited for the Dead snapshot. A machine that joins late
        // sees the bare chest only and the bursts still ahead.
        private void ApplyDamage(in Type05State previous, in Type05State current, bool spawn)
        {
            enemyHP = Type05DamageRules.ShownHealth(current.ReactorHealth);
            bool attached = current.PlateHealth > 0f;
            if (_plateRenderer != null)
                _plateRenderer.enabled = attached;
            if (Type05DamageRules.PlateBreaks(previous.PlateHealth, current.PlateHealth, previous.BodyIndex, current.BodyIndex, spawn))
            {
                int slot = PlateSlot(current.BodyIndex);
                if (current.PlateDebris && _loosePlates[slot] == null)
                    DropLoosePlate(slot);
                LogPlate(current.PlateDebris ? "spawned" : "disabled");
            }
            else if (spawn && !attached)
            {
                LogPlate("initially-bare");
            }

            if (spawn)
            {
                float[] times = Type05DamageRules.SparkTimes(current.Phase, (Type05Clip)current.Clip);
                _sparkNext = times != null ? Type05DamageRules.FirstSpark(times, (float)(ServerNow - current.ClipStartTime)) : 0;
            }
            else if (previous.Phase != current.Phase || previous.Clip != current.Clip)
            {
                _sparkNext = 0;
            }

            if (spawn || !previous.PlateHealth.Equals(current.PlateHealth) || !previous.ReactorHealth.Equals(current.ReactorHealth)
                || (previous.Phase != current.Phase && (DamagePhase(previous.Phase) || DamagePhase(current.Phase))))
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] damage sync robot={NetworkObjectId} machine={(IsServer ? "host" : "client")} plate={current.PlateHealth:F2} reactor={current.ReactorHealth:F2} hp={enemyHP} phase={current.Phase} spawnApply={Flag(spawn)}"));

            if (current.Phase != Type05Phase.Dead || isEnemyDead)
                return;

            if (spawn)
            {
                PresentDead();
            }
            else if (!IsServer && _killDeferred)
            {
                _killDeferred = false;
                KillEnemy();
            }
        }

        // Hurt, Shutdown, Dying and Dead: the phases the damage owns.
        private static bool DamagePhase(Type05Phase phase) =>
            phase == Type05Phase.Hurt || phase == Type05Phase.Shutdown || phase == Type05Phase.Dying || phase == Type05Phase.Dead;

        // The loose plate slot of body index.
        private static int PlateSlot(int body) => body >= 0 && body < Type05DormantTuning.MaxBodies ? body : Type05DormantTuning.MaxBodies;

        private int LoosePlateCount()
        {
            int count = 0;
            for (int slot = 0; slot < _loosePlates.Length; slot++)
            {
                if (_loosePlates[slot] != null)
                    count++;
            }

            return count;
        }

        private void LogPlate(string debris)
        {
            Plugin.Log.LogInfo(
                $"[Type05] damage plate robot={NetworkObjectId} attached=false debris={debris} layer={Type05DamageTuning.LoosePlateLayer} count={LoosePlateCount()}");
        }

        // A machine that spawns the robot after its death shows the dead body only: the kill and its hooks already ran
        // on the machines that saw it. The scan node goes dark as vanilla's KillEnemy leaves it.
        private void PresentDead()
        {
            isEnemyDead = true;
            ScanNodeProperties scanNode = GetComponentInChildren<ScanNodeProperties>();
            Collider scanCollider = scanNode != null ? scanNode.GetComponent<Collider>() : null;
            if (scanCollider != null)
                scanCollider.enabled = false;
            if (agent != null)
                agent.enabled = false;
        }

        // Every machine, after the pose: each spark burst of the shutdown or fall clip once its clip time comes, when the
        // host's ElectricalFault allows them, at the core and under it so a despawn removes them.
        private void UpdateDamagePresentation()
        {
            Type05State state = State;
            if (!state.ElectricalFault || _core == null)
                return;

            float[] times = Type05DamageRules.SparkTimes(state.Phase, (Type05Clip)state.Clip);
            if (times == null)
                return;

            float elapsed = (float)(ServerNow - state.ClipStartTime);
            for (; _sparkNext < times.Length && times[_sparkNext] <= elapsed; _sparkNext++)
                Type05Body.PlaySpark(_core.position, _core);
        }

        // The plate as a loose part at the attached plate's exact world pose and size, thrown forward and down with a
        // random spin, in its body's slot, keeping the blood coat of the break for life. It is cosmetic and this
        // machine's own: no tag, scan node, network object or parent.
        private void DropLoosePlate(int slot)
        {
            if (_plateRenderer == null)
                return;

            Transform source = _plateRenderer.transform;
            Vector3 scale = source.lossyScale;
            Mesh mesh;
            if (_plateRenderer is SkinnedMeshRenderer skinned)
            {
                // BakeMesh without scale gives the posed vertices at world size, so the copy keeps scale 1.
                Mesh baked = new Mesh { name = "Type05LoosePlate" };
                skinned.BakeMesh(baked);
                baked.RecalculateBounds();
                _loosePlateMeshes[slot] = baked;
                mesh = baked;
                scale = Vector3.one;
            }
            else
            {
                MeshFilter filter = _plateRenderer.GetComponent<MeshFilter>();
                mesh = filter != null ? filter.sharedMesh : null;
            }

            if (mesh == null)
                return;

            GameObject plate = new GameObject("Type05LoosePlate") { layer = Type05DamageTuning.LoosePlateLayer };
            _loosePlates[slot] = plate;
            plate.transform.SetPositionAndRotation(source.position, source.rotation);
            plate.transform.localScale = scale;
            plate.AddComponent<MeshFilter>().sharedMesh = mesh;
            MeshRenderer looseRenderer = plate.AddComponent<MeshRenderer>();
            looseRenderer.sharedMaterials = _plateRenderer.sharedMaterials;
            RenderTexture coat = _bloodCoat?.AcquirePlate(State.BloodLevel, out _);
            ReleaseLoosePlateCoat(slot);
            if (coat != null)
            {
                _loosePlateCoats[slot] = coat;
                Type05BloodCoat.SetBaseMap(looseRenderer, 0, coat);
            }

            BoxCollider box = plate.AddComponent<BoxCollider>();
            Bounds bounds = mesh.bounds;
            box.center = bounds.center;
            box.size = bounds.size;
            box.includeLayers = Type05DamageTuning.LoosePlateIncludeMask;
            box.excludeLayers = Type05DamageTuning.LoosePlateExcludeMask;
            Rigidbody body = plate.AddComponent<Rigidbody>();
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            body.velocity = transform.forward * Type05DamageTuning.PlateLaunchForward + Vector3.down * Type05DamageTuning.PlateLaunchDown;
            float spin = Type05DamageTuning.PlateSpin;
            body.angularVelocity = new Vector3(UnityEngine.Random.Range(-spin, spin), UnityEngine.Random.Range(-spin, spin), UnityEngine.Random.Range(-spin, spin));
        }

        // Every machine, first at despawn: every loose plate, the mesh baked for it and its blood composite go with the robot.
        private void OnNetworkDespawnDamage() => CleanupLoosePlates(log: true);

        // Destroys every loose plate, its baked mesh and its blood composite; safe to run from both despawn and OnDestroy.
        private void CleanupLoosePlates(bool log)
        {
            int loosePlates = LoosePlateCount();
            for (int slot = 0; slot < _loosePlates.Length; slot++)
            {
                if (_loosePlates[slot] != null)
                    Destroy(_loosePlates[slot]);
                if (_loosePlateMeshes[slot] != null)
                    Destroy(_loosePlateMeshes[slot]);
                ReleaseLoosePlateCoat(slot);
                _loosePlates[slot] = null;
                _loosePlateMeshes[slot] = null;
            }

            if (log)
                Plugin.Log.LogInfo($"[Type05] damage cleanup robot={NetworkObjectId} loosePlate={loosePlates}");
        }

        // A loose plate's reference to its blood composite, given back once.
        private void ReleaseLoosePlateCoat(int slot)
        {
            if (!ReferenceEquals(_loosePlateCoats[slot], null))
                Type05BloodAssets.Release(_loosePlateCoats[slot]);
            _loosePlateCoats[slot] = null;
        }
    }
}
