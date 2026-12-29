using System;
using System.Collections.Generic;
using BepInEx.Logging;
using Dawn;
using UnityEngine;
using UnityEngine.AI;
using static Y4NGZMonsters.Shared.PrefabPrep;

namespace Y4NGZMonsters.Shared
{
    internal sealed class WildlifeAssets
    {
        private readonly ManualLogSource log;
        private readonly AssetBundle bundle;
        private readonly string key;
        private readonly Dictionary<string, AudioClip> cues = new Dictionary<string, AudioClip>();
        internal readonly Material WaterMaterial;

        internal WildlifeAssets(string id, ManualLogSource logger)
        {
            key = id.ToLowerInvariant();
            log = logger;
            bundle = PluginBoot.LoadBundle(typeof(WildlifeAssets).Assembly, $"y4ngz{key}.bundle", log);
            if (bundle == null)
                throw new InvalidOperationException($"Missing {id} bundle");
            foreach (AudioClip clip in bundle.LoadAllAssets<AudioClip>())
                cues.Add(clip.name, clip);
            if (id == "BlindElephant")
                WaterMaterial = bundle.LoadAsset<Material>("Water.mat");
        }

        internal void Play(AudioSource source, string cue, float volume)
        {
            if (source != null && cues.TryGetValue(cue, out AudioClip clip))
                CreatureAudioSetup.TransmitOneShot(source, clip, volume);
        }

        internal void Register<T>(string guid, WildlifeSettings settings, SpawnWeightTable table, string entry) where T : EnemyAI
        {
            var prefab = bundle.LoadAsset<GameObject>(key + ".prefab");
            if (prefab == null || prefab.transform.Find("Model") == null || !AssignNetworkHash(prefab, guid, log))
                throw new InvalidOperationException($"Invalid {key} network prefab");
            bool giant = settings.Elephant;
            TrySetTag(prefab, "Enemy", log);
            TrySetLayer(prefab, "Enemies", log);
            T ai = GetOrAddComponent<T>(prefab);
            ai.creatureAnimator = prefab.GetComponentInChildren<Animator>(true);
            ai.creatureAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            ai.creatureAnimator.applyRootMotion = false;
            ai.agent = GetOrAddComponent<NavMeshAgent>(prefab);
            ai.agent.speed = settings.WalkSpeed.Value;
            ai.agent.radius = giant ? 2.2f : 0.2f;
            ai.agent.height = giant ? 10f : 0.6f;
            ai.agent.acceleration = giant ? 2f : 18f;
            ai.agent.angularSpeed = giant ? 35f : 480f;
            ai.agent.stoppingDistance = giant ? 0.9f : 0.18f;
            ai.agent.avoidancePriority = giant ? 20 : 80;
            ai.updatePositionThreshold = 0.08f;
            ai.enemyBehaviourStates = new[] { new EnemyBehaviourState { name = "Roaming", parameterString = "Idle", boolValue = true } };
            ai.currentBehaviourState = ai.enemyBehaviourStates[0];
            ai.eye = FindChildRecursive(prefab.transform, "Head") ?? throw new InvalidOperationException("No Head joint");
            ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", Vector3.up * (giant ? 1f : 0.25f));
            ai.creatureVoice = GetOrCreateAudioSource(ai.eye, "CreatureVoice", Vector3.zero);
            foreach (var source in new[] { ai.creatureSFX, ai.creatureVoice })
            {
                source.rolloffMode = AudioRolloffMode.Logarithmic;
                source.maxDistance = giant ? 60f : 14f;
                source.minDistance = giant ? 6f : 1f;
                source.dopplerLevel = 0f;
            }
            PrepareBody(ai, giant);
            RadarDot.AddTo(prefab, log);
            ScanNodeRepair.Ensure(prefab, new ScanNodeSpec
            {
                LogTag = settings.Name, HeaderText = settings.Name, MinRange = 0, MaxRange = ScanRange.Outdoor,
                LocalPosition = Vector3.up * (giant ? 6.8f : 0.42f),
                ColliderSize = giant ? new Vector3(3.6f, 3f, 5f) : new Vector3(0.6f, 0.8f, 0.6f),
                KinematicBody = true
            }, log);

            EnemyType type = ScriptableObject.CreateInstance<EnemyType>();
            ai.enemyType = type;
            type.enemyName = settings.Name;
            type.enemyPrefab = prefab;
            type.PowerLevel = settings.PowerLevel.Value;
            type.DiversityPowerLevel = 1;
            type.MaxCount = giant ? 1 : settings.MaxCount.Value;
            type.spawnInGroupsOf = giant || type.MaxCount % 2 != 0 ? 1 : 2;
            type.canDie = !giant;
            type.canBeDestroyed = true;
            type.canBeStunned = false;
            type.isOutsideEnemy = type.isDaytimeEnemy = true;
            type.normalizedTimeInDayToLeave = 1f;
            type.probabilityCurve = AnimationCurve.Constant(0, 1, 1);
            type.numberSpawnedFalloff = AnimationCurve.Linear(0, 1, 1, 0);
            type.useNumberSpawnedFalloff = true;
            type.SizeLimit = giant ? NavSizeLimit.MediumSpaces : NavSizeLimit.NoLimit;
            type.EnemySize = giant ? EnemySize.Giant : EnemySize.Tiny;
            type.WaterType = EnemyWaterType.LandOnly;
            type.pushPlayerDistance = type.pushPlayerForce = 0f;
            cues.TryGetValue("squeal", out AudioClip squeal);
            CreatureSfx.Apply(type, ai, hitVoice: giant ? null : squeal, death: giant ? null : squeal);

            // Register even on peers with disabled natural spawning. Only the host rolls these weights.
            var weights = new Weights(table, settings, log);
            DawnLib.RegisterNetworkPrefab(prefab);
            DawnLib.DefineEnemy(NamespacedKey<DawnEnemyInfo>.From("y4ngz_monsters", key), type,
                builder => builder.DefineDaytime(location => location.SetWeights(t => t.SetGlobalWeight(weights)))
                    .CreateBestiaryNode(entry)
                    .CreateNameKeyword(key)
                    .AddTags(giant ? new[] { Tags.Passive, Tags.Organic, Tags.Quadruped, Tags.Large }
                                   : new[] { Tags.Passive, Tags.Organic, Tags.Quadruped, Tags.Killable }));
            log.LogInfo($"Registered {settings.Name} with {cues.Count} audio clips.");
        }

        private void PrepareBody(EnemyAI ai, bool giant)
        {
            // The solid body receives vanilla noises. Leave all the space between the elephant's feet open.
            var body = GetOrAddComponent<BoxCollider>(ai.gameObject);
            body.center = Vector3.up * (giant ? 7.1f : 0.28f);
            body.size = giant ? new Vector3(3.5f, 3.6f, 5.5f) : new Vector3(0.28f, 0.42f, 0.38f);
            MakeKinematic(ai.gameObject);
            if (giant) return; // Four moving hit triggers are bound to the planted feet by the rig.
            var hit = HitTrigger(ai, "Collision", log);
            var box = hit.AddComponent<BoxCollider>();
            box.center = body.center;
            box.size = body.size * 1.2f;
            box.isTrigger = true;
        }

        internal static GameObject HitTrigger(EnemyAI ai, string name, ManualLogSource log)
        {
            var hit = new GameObject(name);
            hit.transform.SetParent(ai.transform, false);
            TrySetTag(hit, "Enemy", log);
            TrySetLayer(hit, "Enemies", log);
            MakeKinematic(hit);
            var collision = hit.AddComponent<EnemyAICollisionDetect>();
            collision.mainScript = ai;
            collision.alwaysAllowHitting = true;
            collision.canCollideWithEnemies = true;
            return hit;
        }

        private static void MakeKinematic(GameObject go)
        {
            var body = GetOrAddComponent<Rigidbody>(go);
            body.useGravity = false;
            body.isKinematic = true;
        }

        private sealed class Weights : ContextualSpawnWeights
        {
            internal Weights(SpawnWeightTable table, WildlifeSettings settings, ManualLogSource log)
                : base(table, settings.Name,
                    () => settings.Enabled.Value ? settings.SpawnWeightMultiplier.Value : 0f,
                    () => settings.MoonWeightOverrides.Value, message => log.LogWarning(message)) { }
        }
    }
}
