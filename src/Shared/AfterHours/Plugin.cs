using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using Dawn;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using static Y4NGZMonsters.Shared.PrefabPrep;
#if RAFTER
using AfterHours.Overhead;
#elif RESONATOR
using AfterHours.Acoustic;
#elif MIRAGE
using AfterHours.Optical;
#endif

namespace AfterHours
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency(DawnLib.PLUGIN_GUID)]
#if ENSEMBLE
    [BepInDependency("com.y4ngz.core")]
    [BepInDependency("com.y4ngz.interactions", "1.0.3")]
    [BepInDependency("com.y4ngz.bloodfx", BepInDependency.DependencyFlags.SoftDependency)]
    [BepInDependency("com.y4ngz.company.lethalcctv", BepInDependency.DependencyFlags.SoftDependency)]
#endif
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static ManualLogSource Log;
        internal static EnemyType Type;
        internal static AssetBundle Assets;
        internal static ContextualSpawnWeights Weights;
        internal static ConfigEntry<bool> Enabled;
        private PluginLifetime lifetime;
#if ENSEMBLE
        internal static GameObject Set;
        private Harmony harmony;
        internal static ConfigEntry<bool> TraceEncounter;
#endif
        private void Awake()
        {
            Log = Logger;
            lifetime = new PluginLifetime(PluginInfo.HOST_NAME, PluginInfo.HOST_STAYS_ACTIVE, TearDown, Log.LogWarning);
            PluginHost.Create(PluginInfo.HOST_NAME, lifetime);
            try
            {
                var assembly = typeof(Plugin).Assembly;
                PluginBoot.InitializeNetcodeRpcs(assembly, Log);
                Enabled = Config.Bind("Spawning", "Enabled", true, "Allow natural spawns on the host.");
                var rate = Config.Bind("Spawning", "SpawnWeightMultiplier", 1f, "Multiplier for the indoor spawn weights.");
                var moons = Config.Bind("Spawning", "MoonWeightOverrides", "", "Comma-separated Moon:Weight overrides.");
                Weights = new IndoorWeights(() => Enabled.Value ? rate.Value : 0, () => moons.Value);
                var assets = Assets = PluginBoot.LoadBundle(assembly, "y4ngz" + PluginInfo.Key + ".bundle", Log);
                if (!assets) return;
#if ENSEMBLE
                var prefab = assets.LoadAsset<GameObject>("assets/afterhoursbake/afterhours.prefab");
                if (!prefab) throw new InvalidOperationException("Missing After Hours cast.");
                ClassicMotion.Validate(prefab.transform);
                var paired = PluginBoot.LoadBundle(assembly, EmployeeLift.Bundle, Log);
                if (!paired) return;
                ClassicMotion.LoadLifts(paired);
                EmployeeLift.Register(System.IO.Path.GetDirectoryName(assembly.Location), paired);
#else
                var prefab = assets.LoadAsset<GameObject>(PluginInfo.Prefab);
#endif
                if (!prefab || !AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + ".enemy", Log)) return;
                var ai = prefab.AddComponent<AutomatonAI>();
                ai.agent = prefab.GetComponent<NavMeshAgent>();
                ai.agent.radius = .34f;
                ai.agent.height = 1.97f;
                ai.agent.speed = 0;
                ai.eye = prefab.transform.Find("Actor0/Body/Head");
                ai.creatureAnimator = prefab.GetComponent<Animator>();
                ai.creatureVoice = GetOrCreateAudioSource(ai.eye, "CreatureVoice", Vector3.zero);
                ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", Vector3.up);
                ai.enemyHP = PluginInfo.Health;
                ai.updatePositionThreshold = .25f;
                ScanNodeRepair.Ensure(prefab, new ScanNodeSpec {
                    LogTag = PluginInfo.Key, HeaderText = PluginInfo.Title,
                    MaxRange = ScanRange.Indoor, MinRange = 1,
                    LocalPosition = Vector3.up, ColliderSize = new Vector3(.7f, 1.85f, .7f), KinematicBody = true
                }, Log);
                RadarDot.AddTo(prefab, Log);
                Type = ScriptableObject.CreateInstance<EnemyType>();
                Type.enemyName = PluginInfo.Title;
                Type.enemyPrefab = prefab;
                Type.PowerLevel = PluginInfo.Power;
                Type.DiversityPowerLevel = 1;
                Type.MaxCount = Type.spawnInGroupsOf = 1;
                Type.timeToPlayAudio = -100000f;
                Type.pushPlayerForce = 0;
#if ENSEMBLE
                TraceEncounter = Config.Bind("Diagnostics", "TraceEncounter", false,
                    "Log host decisions for the classic performers, camera focus and ship warning.");
                Type.canDie = false;
                Set = assets.LoadAsset<GameObject>("assets/afterhoursbake/hall.prefab");
                if (!Set || !AssignNetworkHash(Set, PluginInfo.PLUGIN_GUID + ".hall", Log)) return;
                // Validate and paint the prefab before either network prefab is registered.
                foreach (string path in new[] { "Booth/Left/Midnight", "Booth/Right/Midnight", "Velour", "Switch/Status" })
                {
                    var part = Set.transform.Find(path);
                    if (!part || !part.GetComponent<MeshRenderer>())
                        throw new InvalidOperationException($"Incompatible After Hours bundle. Hall is missing {path}.");
                }
                SetFinish.Paint(Set.transform, assets.LoadAsset<Texture2D>);
                Set.AddComponent<Hall>();
                Hall.AddSwitch(Set);
                DawnLib.RegisterNetworkPrefab(Set);
#else
                Type.canDie = true;
#endif
                Type.canBeDestroyed = false;
                Type.canBeStunned = true;
                Type.stunTimeMultiplier = Type.stunGameDifficultyMultiplier = 1;
                Type.doorSpeedMultiplier = 1;
                Type.normalizedTimeInDayToLeave = 1;
                Type.probabilityCurve = AnimationCurve.Constant(0, 1, 1);
                Type.numberSpawnedFalloff = AnimationCurve.Linear(0, 1, 1, .25f);
                Type.disableAnimatorWhenFar = false;
                Type.SizeLimit = NavSizeLimit.NoLimit;
                CreatureSfx.Apply(Type, ai);
                ai.enemyType = Type;
                DawnLib.RegisterNetworkPrefab(prefab);
                DawnLib.DefineEnemy(NamespacedKey<DawnEnemyInfo>.From("y4ngz_monsters", PluginInfo.Key), Type,
                    b => b.DefineInside(location => location.SetWeights(table => table.SetGlobalWeight(Weights)))
                        .CreateBestiaryNode(PluginInfo.Notes).CreateNameKeyword(PluginInfo.Key)
                        .AddTags(new[] { Tags.Hostile, Tags.Mechanical }));
#if ENSEMBLE
                harmony = new Harmony(PluginInfo.PLUGIN_GUID);
                RoundReset.RegisterRoundAndSession(PluginInfo.Key, StageSites.Clear);
                RoundResetPatches.Install(harmony, Log.LogError);
                harmony.PatchAll(assembly);
#endif
                lifetime.MarkHostActivated();
                Log.LogInfo("Registered " + PluginInfo.Title);
            }
            catch (Exception error) { Log.LogError(error); }
        }

        private void OnDestroy() => lifetime?.OnPluginDestroyed(Time.frameCount);
        private void TearDown(TeardownReason reason)
        {
#if ENSEMBLE
            StageSites.Clear();
            harmony?.UnpatchSelf();
#endif
        }

        private sealed class IndoorWeights : ContextualSpawnWeights
        {
            internal IndoorWeights(Func<float> multiplier, Func<string> overrides)
                : base(SpawnWeightTable.Type05, PluginInfo.Title, multiplier, overrides, Log.LogWarning) { }
        }
    }
}
