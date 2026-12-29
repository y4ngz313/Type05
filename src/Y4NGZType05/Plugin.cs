using System;
using System.Collections.Generic;
using System.Text;
using BepInEx;
using BepInEx.Logging;
using Dawn;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;
using static Y4NGZMonsters.Shared.PrefabPrep;

namespace Y4NGZType05
{
    [BepInPlugin(PluginInfo.PLUGIN_GUID, PluginInfo.PLUGIN_NAME, PluginInfo.PLUGIN_VERSION)]
    [BepInDependency(DawnLib.PLUGIN_GUID, BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency("com.y4ngz.core", BepInDependency.DependencyFlags.HardDependency)]
    [BepInDependency(Type05CctvBridge.PluginGuid, BepInDependency.DependencyFlags.SoftDependency)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal const string BundleFilename = "y4ngztype05.bundle";
        internal const string PrefabName = "Type05";
        internal const string PrefabPath = "Assets/Y4NGZ/Type05/Prefabs/Type05.prefab";
        internal const string BodyPrefabName = "Type05DormantBody";
        internal const string BodyPrefabPath = "Assets/Y4NGZ/Type05/Prefabs/Type05DormantBody.prefab";
        internal const string EnemyName = "Type-05";
        internal const string DawnNamespace = "y4ngz_monsters";
        internal const string DawnEnemyKey = "type05";
        internal const string TerminalKeyword = "type05";

        internal const string HeadBoneName = "bone_head";
        internal const string CoreName = "core";
        internal const string PlateName = "Type05Plate";
        // The right hand's grab socket a held player's head hangs from.
        internal const string GrabSocketName = "Socket_Grab_R";
        // The right palm the plasma torch's grip sits on.
        internal const string TorchBoneName = "bone_arm_palm_r";

        // The door props: the torch the robot holds while it works a door, and a weld's seam on one leaf and joint
        // between two.
        internal const string PlasmaTorchPath = "Assets/Y4NGZ/Type05/Prefabs/Props/Type05_PlasmaTorch.prefab";
        internal const string WeldSeamPath = "Assets/Y4NGZ/Type05/Prefabs/Props/Type05_WeldSeam.prefab";
        internal const string WeldJointPath = "Assets/Y4NGZ/Type05/Prefabs/Props/Type05_WeldJoint.prefab";

        // Added to the Blocker's radius for the body's hit trigger, so a shovel's hit point lies outside the Blocker.
        private const float HitBoxRadiusMargin = 0.05f;

        // Each foot's heel and last toe bone; the stride measurement takes their midpoint as the foot.
        private const string LeftHeelBone = "bone_leg_foot_heel_l";
        private const string LeftToeBone = "bone_leg_toe_l_3";
        private const string RightHeelBone = "bone_leg_foot_heel_r";
        private const string RightToeBone = "bone_leg_toe_r_3";

        // Poses sampled evenly over one walk cycle for its stride, after which one more closes the cycle.
        private const int StrideSamples = 60;

        // A walk clip whose planted foot travels no further than this per cycle cannot drive the walk phase.
        private const float MinWalkStride = 0.05f;

        internal static ManualLogSource Log;
        internal static Type05Config ModConfig;
        internal static AssetBundle ModAssets;
        internal static GameObject Type05Prefab;
        internal static GameObject DormantBodyPrefab;
        internal static GameObject PlasmaTorchPrefab;
        internal static GameObject WeldSeamPrefab;
        internal static GameObject WeldJointPrefab;
        internal static EnemyType Type05EnemyType;
        internal static Type05SpawnWeights SpawnWeights;

        /// <summary>The controller's clip lengths in seconds, indexed by Type05Clip.</summary>
        internal static readonly float[] ClipLengths = new float[Type05ClipPlan.ClipCount];

        /// <summary>Each walk clip's stride, the planted foot's travel per cycle in metres as spawned, indexed by Type05Clip; 0 for the other clips.</summary>
        internal static readonly float[] WalkStrides = new float[Type05ClipPlan.ClipCount];

        /// <summary>The compiled catch timelines indexed by Type05CatchAction; null until the events table compiles.</summary>
        internal static Type05CatchTimeline[] CatchTimelines;

        // What a dormant body's obstacle needs for its pass radius (Type05Body), in metres as spawned: the robot's
        // agent radius and agent type, the body's Blocker radius and its authored obstacle radius. The Blocker's bottom,
        // top (above the body's root) and layer are where a retired body would stand for a hand-over's retire spot.
        internal static float RobotAgentRadius;
        internal static int RobotAgentTypeId;
        internal static float BodyBlockerRadius;
        internal static float BodyObstacleRadius;
        internal static float BodyBlockerBottom;
        internal static float BodyBlockerTop;
        internal static int BodyBlockerLayer;

        private Harmony _harmony;
        private PluginLifetime _lifetime;

        private void Awake()
        {
            Log = Logger;
            _lifetime = new PluginLifetime(PluginInfo.HOST_NAME, PluginInfo.HOST_STAYS_ACTIVE, TearDown, Log.LogWarning);
            PluginHost.Create(PluginInfo.HOST_NAME, _lifetime);

            try
            {
                PluginBoot.InitializeNetcodeRpcs(typeof(Plugin).Assembly, Log);
                ModConfig = new Type05Config(Config);

                ModAssets = PluginBoot.LoadBundle(typeof(Plugin).Assembly, BundleFilename, Log);
                if (ModAssets == null)
                    return;

                Type05Prefab = ModAssets.LoadAsset<GameObject>(PrefabPath);
                DormantBodyPrefab = ModAssets.LoadAsset<GameObject>(BodyPrefabPath);
                if (Type05Prefab == null || DormantBodyPrefab == null)
                {
                    Log.LogError($"Type-05 bundle did not contain the required prefabs: {PrefabPath}={Type05Prefab != null}, {BodyPrefabPath}={DormantBodyPrefab != null}.");
                    return;
                }

                Type05AudioAssets.Load(ModAssets);
                Type05BloodAssets.Load(ModAssets);
                Type05VictimClips.Load(ModAssets);
                LoadDoorProps();

                Type05AI ai = PreparePrefab(Type05Prefab, out float robotTop);
                if (ai == null || !PrepareBodyPrefab(DormantBodyPrefab, ai.creatureAnimator, out float blockerTop, out float bodyDiameter))
                    return;

                // The taller of the body and the awake robot, so either fits the spot.
                Type05Bodies.Configure(Mathf.Max(blockerTop, robotTop), bodyDiameter);

                Type05EnemyType = CreateEnemyType(Type05Prefab, ai);
                ai.enemyType = Type05EnemyType;
                RegisterWithDawn();

                _harmony = new Harmony(PluginInfo.PLUGIN_GUID);
                Patches.Type05RoundResets.Register();
                RoundResetPatches.Install(_harmony, Log.LogError);
                ServerPlayerHealthPatches.Install(_harmony, Log.LogError);
                _harmony.PatchAll(typeof(Plugin).Assembly);

                if (!ModConfig.Enabled.Value)
                    Log.LogInfo($"{PluginInfo.PLUGIN_NAME}: registered network prefabs; spawning disabled by config.");
                Log.LogInfo($"{PluginInfo.PLUGIN_NAME} v{PluginInfo.PLUGIN_VERSION} loaded. Registered as '{DawnNamespace}:{DawnEnemyKey}'.");
                Type05PossessionDriver.Register(Log);
                _lifetime.MarkHostActivated();
            }
            catch (Exception e)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] Initialization failed: {e}");
            }
        }

        // The door props only show: a missing one is logged and goes unshown.
        private static void LoadDoorProps()
        {
            PlasmaTorchPrefab = ModAssets.LoadAsset<GameObject>(PlasmaTorchPath);
            WeldSeamPrefab = ModAssets.LoadAsset<GameObject>(WeldSeamPath);
            WeldJointPrefab = ModAssets.LoadAsset<GameObject>(WeldJointPath);
            if (PlasmaTorchPrefab == null || WeldSeamPrefab == null || WeldJointPrefab == null)
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: door props missing, not shown: {PlasmaTorchPath}={PlasmaTorchPrefab != null}, {WeldSeamPath}={WeldSeamPrefab != null}, {WeldJointPath}={WeldJointPrefab != null}.");
        }

        private void OnDestroy() => _lifetime?.OnPluginDestroyed(Time.frameCount);

        private void TearDown(TeardownReason reason)
        {
            Type05PossessionDriver.Unregister();
            try
            {
                _harmony?.UnpatchSelf();
            }
            catch (Exception e)
            {
                Log.LogWarning($"Harmony UnpatchSelf failed ({reason}): {e.Message}");
            }
        }

        private static void RegisterWithDawn()
        {
            // Awake calls this only once the bundle and both prefabs pass their checks. Enabled does not gate it,
            // only the spawn weight, so installs with the same files agree on the network prefab list and bestiary ids.
            SpawnWeights = new Type05SpawnWeights(
                () => ModConfig.Enabled.Value ? ModConfig.SpawnWeightMultiplier.Value : 0f,
                () => ModConfig.MoonWeightOverrides.Value,
                message => Log.LogWarning(message));

            // The dormant body is a network prop the server places each round (Type05Bodies), so it
            // is only a network prefab; the robot is the enemy.
            DawnLib.RegisterNetworkPrefab(Type05Prefab);
            DawnLib.RegisterNetworkPrefab(DormantBodyPrefab);
            DawnLib.DefineEnemy(
                NamespacedKey<DawnEnemyInfo>.From(DawnNamespace, DawnEnemyKey),
                Type05EnemyType,
                builder =>
                {
                    builder
                        .DefineInside(location =>
                            location.SetWeights(table =>
                                table.SetGlobalWeight(SpawnWeights)))
                        .CreateBestiaryNode(Type05Bestiary.Text)
                        .CreateNameKeyword(TerminalKeyword)
                        // DawnLib adds the size tag from EnemySize.
                        .AddTags(new[] { Tags.Hostile, Tags.Mechanical, Tags.Biped });
                });
        }

        /// <summary>
        /// Checks the bundle's robot prefab against the shared contract (the bundle ships the NetworkObject,
        /// the NavMeshAgent, the Head, bone_head, core, Socket_Grab_R and Type05Plate with its renderer), keeps every
        /// clip's length and measures each walk clip's stride, then, once on the prefab, assigns the network hash, adds
        /// Type05AI and its victim hold, configures the agent, adds the two audio sources, binds the collision relays
        /// and adds the door watch. collisionTop is the top of the Collision trigger in metres as spawned.
        /// Returns null, after logging the missing part, when the prefab does not match.
        /// </summary>
        private static Type05AI PreparePrefab(GameObject prefab, out float collisionTop)
        {
            collisionTop = 0f;
            Transform visualRoot = prefab.transform.Find("VisualRoot");
            Animator animator = visualRoot != null ? visualRoot.GetComponentInChildren<Animator>(true) : null;
            AnimationClip[] clips = animator != null && animator.runtimeAnimatorController != null
                ? animator.runtimeAnimatorController.animationClips
                : Array.Empty<AnimationClip>();
            Transform head = visualRoot != null ? FindChildRecursive(visualRoot, "Head") : null;
            Transform headBone = visualRoot != null ? FindChildRecursive(visualRoot, HeadBoneName) : null;
            Transform core = visualRoot != null ? FindChildRecursive(visualRoot, CoreName) : null;
            Transform plate = visualRoot != null ? FindChildRecursive(visualRoot, PlateName) : null;
            Transform grabSocket = visualRoot != null ? FindChildRecursive(visualRoot, GrabSocketName) : null;
            Transform scanNode = prefab.transform.Find("ScanNode");
            Transform collision = prefab.transform.Find("Collision");
            EnemyAICollisionDetect detect = collision != null ? collision.GetComponent<EnemyAICollisionDetect>() : null;
            BoxCollider body = collision != null ? collision.GetComponent<BoxCollider>() : null;
            int missingClip = FillClipLengths(clips);

            string missing = visualRoot == null ? "VisualRoot"
                : animator == null ? "Animator under VisualRoot"
                : missingClip >= 0 ? $"clip '{Type05ClipPlan.StateName((Type05Clip)missingClip)}' in the Animator controller"
                : head == null ? "Head bone under VisualRoot"
                : headBone == null ? $"{HeadBoneName} under VisualRoot"
                : core == null ? $"{CoreName} under VisualRoot"
                : grabSocket == null ? $"{GrabSocketName} under VisualRoot"
                : plate == null || plate.GetComponent<Renderer>() == null ? $"{PlateName} with a Renderer under VisualRoot"
                : scanNode == null || scanNode.GetComponent<ScanNodeProperties>() == null ? "ScanNode child with ScanNodeProperties"
                : detect == null ? "Collision child with EnemyAICollisionDetect"
                : body == null || !body.isTrigger ? "trigger BoxCollider on Collision"
                : null;
            if (missing == null)
                missing = MeasureStrides(prefab.transform, visualRoot, clips);
            if (missing != null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: required part missing: {missing}.");
                return null;
            }

            LogStrides(visualRoot.lossyScale.y);
            AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + "." + PrefabName, Log);
            ScanNodeRepair.SetMaxRange(prefab, ScanRange.Indoor);
            RadarDot.AddTo(prefab, Log);

            Type05AI ai = GetOrAddComponent<Type05AI>(prefab);
            // No NetworkTransform: send vanilla position updates often enough to avoid lurches.
            ai.updatePositionThreshold = 0.3f;
            ai.creatureAnimator = animator;
            ai.eye = head;
            // The hold finds the socket again on each spawned robot (Type05AI.Catch).
            GetOrAddComponent<Type05VictimHold>(prefab);

            // The top of the body trigger and the trigger's size, in root space.
            float height = prefab.transform.InverseTransformPoint(
                body.transform.TransformPoint(body.center + 0.5f * body.size.y * Vector3.up)).y;
            Vector3 box = prefab.transform.InverseTransformVector(body.transform.TransformVector(body.size));
            NavMeshAgent agent = GetOrAddComponent<NavMeshAgent>(prefab);
            agent.radius = 0.5f * Mathf.Max(Mathf.Abs(box.x), Mathf.Abs(box.z));
            agent.height = height;
            agent.baseOffset = 0f;
            // Type05AI sets the speed every frame of a walk and brakes with its arrival cap, so standing the agent
            // has no speed, and it never brakes or stops short on its own.
            agent.speed = 0f;
            agent.acceleration = Type05BodyTuning.Metres(Type05BodyTuning.AccelerationUnits);
            agent.angularSpeed = Type05BodyTuning.PathTurnRate;
            agent.autoBraking = false;
            agent.stoppingDistance = 0f;
            ai.agent = agent;
            RobotAgentRadius = agent.radius * HorizontalScale(prefab.transform.localScale);
            RobotAgentTypeId = agent.agentTypeID;

            ai.creatureSFX = GetOrCreateAudioSource(prefab.transform, "CreatureSFX", new Vector3(0f, 0.5f * height, 0f));
            ai.creatureVoice = GetOrCreateAudioSource(head, "CreatureVoice", Vector3.zero);
            collisionTop = height * prefab.transform.localScale.y;

            // Every relay on the prefab reports to the AI.
            foreach (EnemyAICollisionDetect relay in prefab.GetComponentsInChildren<EnemyAICollisionDetect>(true))
                relay.mainScript = ai;
            // The Collision child carries the kinematic Rigidbody, so it hears the door triggers it enters.
            GetOrAddComponent<Type05DoorWatch>(collision.gameObject);
            return ai;
        }

        /// <summary>
        /// Checks the bundle's dormant body prefab against its contract, then, once on the prefab, assigns
        /// the network hash, adds Type05Body, a HitBox child (a trigger copy of the Blocker capsule,
        /// slightly wider, that relays melee hits to the body) and a disabled copy of the robot's
        /// animator. blockerTop is the top of the Blocker capsule and bodyDiameter the NavMeshObstacle's
        /// diameter, both in metres as spawned. Returns false, after logging the missing part, when the
        /// prefab does not match.
        /// </summary>
        private static bool PrepareBodyPrefab(GameObject prefab, Animator robotAnimator, out float blockerTop, out float bodyDiameter)
        {
            blockerTop = 0f;
            bodyDiameter = 0f;
            Transform root = prefab.transform;
            NavMeshObstacle obstacle = prefab.GetComponent<NavMeshObstacle>();
            Transform blocker = root.Find("Blocker");
            CapsuleCollider capsule = blocker != null ? blocker.GetComponent<CapsuleCollider>() : null;
            Transform scanNode = root.Find("ScanNode");

            string missing = prefab.GetComponent<NetworkObject>() == null ? "NetworkObject on the root"
                : obstacle == null ? "NavMeshObstacle on the root"
                : root.Find("VisualRoot") == null ? "VisualRoot"
                : capsule == null || capsule.isTrigger || capsule.direction != 1 ? "Blocker child with a solid Y-axis CapsuleCollider"
                : scanNode == null || scanNode.GetComponent<ScanNodeProperties>() == null ? "ScanNode child with ScanNodeProperties"
                : null;
            if (missing != null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: {BodyPrefabName} required part missing: {missing}.");
                return false;
            }

            AssignNetworkHash(prefab, PluginInfo.PLUGIN_GUID + "." + BodyPrefabName, Log);
            ScanNodeRepair.SetMaxRange(prefab, ScanRange.Indoor);
            Type05Body body = GetOrAddComponent<Type05Body>(prefab);

            // On the root's layer (Enemies), which melee weapons hit; the Blocker's layer never reaches IHittable.
            GameObject hitBox = new GameObject("HitBox") { layer = prefab.layer };
            hitBox.transform.SetParent(root, false);
            hitBox.transform.localPosition = blocker.localPosition;
            hitBox.transform.localRotation = blocker.localRotation;
            hitBox.transform.localScale = blocker.localScale;
            CapsuleCollider trigger = hitBox.AddComponent<CapsuleCollider>();
            trigger.isTrigger = true;
            trigger.center = capsule.center;
            trigger.direction = capsule.direction;
            trigger.height = capsule.height;
            trigger.radius = capsule.radius + HitBoxRadiusMargin;
            body.HitBox = trigger;
            hitBox.AddComponent<Type05BodyHit>().Body = body;
            AddBodyAnimator(root.Find("VisualRoot"), robotAnimator);

            blockerTop = root.InverseTransformPoint(blocker.TransformPoint(capsule.center + 0.5f * capsule.height * Vector3.up)).y
                * root.localScale.y;
            bodyDiameter = 2f * obstacle.radius * HorizontalScale(root.localScale);
            BodyBlockerRadius = capsule.radius * HorizontalScale(blocker.lossyScale);
            BodyObstacleRadius = 0.5f * bodyDiameter;
            BodyBlockerBottom = root.InverseTransformPoint(blocker.TransformPoint(capsule.center - 0.5f * capsule.height * Vector3.up)).y
                * root.localScale.y;
            BodyBlockerTop = blockerTop;
            BodyBlockerLayer = blocker.gameObject.layer;
            return true;
        }

        // The robot's animator, copied disabled onto the same object under the body's VisualRoot (the builder strips the
        // body's own), so a retired body can pose its clips; without that object the body keeps its baked sleep pose.
        private static void AddBodyAnimator(Transform visualRoot, Animator robotAnimator)
        {
            string path = PathUnder(robotAnimator.transform, "VisualRoot");
            Transform model = path == null ? null : path.Length == 0 ? visualRoot : visualRoot.Find(path);
            if (model == null)
            {
                Log.LogError($"[{PluginInfo.PLUGIN_NAME}] {BundleFilename}: {BodyPrefabName} has no VisualRoot/{path} for the robot's animator; a retired body keeps its sleep pose.");
                return;
            }

            Animator animator = GetOrAddComponent<Animator>(model.gameObject);
            animator.runtimeAnimatorController = robotAnimator.runtimeAnimatorController;
            animator.avatar = robotAnimator.avatar;
            animator.applyRootMotion = false;
            // Type05Body evaluates it by hand while a clip plays and turns it off after the last pose; culling could skip
            // that last pose and leave the body mid-clip.
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            // Turned off, it leaves the bones in the last pose it gave them.
            animator.writeDefaultValuesOnDisable = false;
            animator.enabled = false;
            Log.LogInfo($"[Type05] dormant body animator on VisualRoot/{path}");
        }

        // The path from the nearest ancestor named rootName down to child, as Transform.Find takes it: empty for that
        // ancestor itself, null when there is none.
        private static string PathUnder(Transform child, string rootName)
        {
            string path = string.Empty;
            for (Transform node = child; node != null; node = node.parent)
            {
                if (node.name == rootName)
                    return path;
                path = path.Length == 0 ? node.name : node.name + "/" + path;
            }

            return null;
        }

        // The controller clip named as the clip's state, or null when the controller has none.
        private static AnimationClip FindClip(AnimationClip[] clips, Type05Clip clip)
        {
            string name = Type05ClipPlan.StateName(clip);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null && string.Equals(clips[i].name, name, StringComparison.Ordinal))
                    return clips[i];
            }

            return null;
        }

        // Fills ClipLengths from the controller; returns the first clip it lacks, or -1.
        private static int FillClipLengths(AnimationClip[] clips)
        {
            int missing = -1;
            for (int clip = 0; clip < Type05ClipPlan.ClipCount; clip++)
            {
                AnimationClip found = FindClip(clips, (Type05Clip)clip);
                ClipLengths[clip] = found != null ? found.length : 0f;
                if (found == null && missing < 0)
                    missing = clip;
            }

            return missing;
        }

        // Fills WalkStrides from an active copy of VisualRoot under a probe at the origin, at the root's scale, posed by
        // its own Animator (PlayInFixedTime, then Update(0)) exactly as the game shows it; the probe is destroyed in
        // this call, so it never renders. World positions are root-space metres as spawned. Returns the missing part,
        // or null.
        private static string MeasureStrides(Transform root, Transform visualRoot, AnimationClip[] clips)
        {
            GameObject probe = new GameObject("Type05StrideProbe");
            probe.transform.localScale = root.localScale;
            try
            {
                Transform copy = UnityEngine.Object.Instantiate(visualRoot.gameObject, probe.transform, false).transform;
                Animator animator = copy.GetComponentInChildren<Animator>(true);
                Transform leftHeel = FindChildRecursive(copy, LeftHeelBone);
                Transform leftToe = FindChildRecursive(copy, LeftToeBone);
                Transform rightHeel = FindChildRecursive(copy, RightHeelBone);
                Transform rightToe = FindChildRecursive(copy, RightToeBone);
                string bone = leftHeel == null ? LeftHeelBone
                    : leftToe == null ? LeftToeBone
                    : rightHeel == null ? RightHeelBone
                    : rightToe == null ? RightToeBone
                    : null;
                if (bone != null)
                    return $"foot bone '{bone}' under VisualRoot";

                List<Type05FootSample> samples = new List<Type05FootSample>(StrideSamples + 1);
                for (int clip = 0; clip < Type05ClipPlan.ClipCount; clip++)
                {
                    if (!Type05ClipPlan.IsWalk((Type05Clip)clip))
                        continue;

                    AnimationClip walk = FindClip(clips, (Type05Clip)clip);
                    int state = Animator.StringToHash(Type05ClipPlan.StateName((Type05Clip)clip));
                    samples.Clear();
                    for (int i = 0; i <= StrideSamples; i++)
                    {
                        animator.PlayInFixedTime(state, 0, walk.length * i / StrideSamples);
                        animator.Update(0f);
                        samples.Add(new Type05FootSample(Foot(leftHeel, leftToe), Foot(rightHeel, rightToe)));
                    }

                    WalkStrides[clip] = Type05WalkPhase.MeasureStride(samples);
                    if (WalkStrides[clip] <= MinWalkStride)
                        return FormattableString.Invariant(
                            $"walk clip '{walk.name}' with a stride over {MinWalkStride} m (measured {WalkStrides[clip]:F3} m)");
                }

                return null;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(probe);
            }
        }

        // The foot between its heel and toe bones, at the lower one's height.
        private static Type05Point Foot(Transform heel, Transform toe)
        {
            Vector3 a = heel.position;
            Vector3 b = toe.position;
            return new Type05Point(0.5f * (a.x + b.x), Mathf.Min(a.y, b.y), 0.5f * (a.z + b.z));
        }

        private static void LogStrides(float modelScale)
        {
            StringBuilder line = new StringBuilder(FormattableString.Invariant($"[Type05] walk strides at scale {modelScale:F2}:"));
            string separator = " ";
            for (int clip = 0; clip < Type05ClipPlan.ClipCount; clip++)
            {
                if (!Type05ClipPlan.IsWalk((Type05Clip)clip))
                    continue;

                line.Append(separator).Append(FormattableString.Invariant($"{Type05ClipPlan.StateName((Type05Clip)clip)} {WalkStrides[clip]:F3} m"));
                separator = ", ";
            }

            Log.LogInfo(line.ToString());
        }

        private static EnemyType CreateEnemyType(GameObject prefab, Type05AI ai)
        {
            EnemyType enemyType = ScriptableObject.CreateInstance<EnemyType>();
            enemyType.enemyName = EnemyName;
            enemyType.enemyPrefab = prefab;
            enemyType.PowerLevel = ModConfig.PowerLevel.Value;
            enemyType.DiversityPowerLevel = 1;
            // One robot is awake at a time.
            enemyType.MaxCount = 1;
            enemyType.spawnInGroupsOf = 1;
            // A vent never warns for Type-05: the vent plays its crawl sound once
            // spawnTime - currentDayTime < timeToPlayAudio. Never 0: the vent divides by it.
            enemyType.timeToPlayAudio = -100000f;
            // The robot never pushes a player; every machine builds this type.
            enemyType.pushPlayerForce = 0f;
            // Only the final-death gate in Type05AI.Damage kills it, opening canDie for that one call: DawnLib tags
            // an enemy Killable from canDie, so it stays false. Nothing destroys it. A stun holds it in place
            // (Type05AI.Damage). Vanilla's stun and death one-shots get the shared silent clip, never a null one
            // (CreatureSfx.Apply below); hitBodySFX stays null, so base HitEnemy plays nothing.
            enemyType.canDie = false;
            enemyType.canBeStunned = true;
            enemyType.canBeDestroyed = false;
            // Never 0: base Update divides the stun timer by it.
            enemyType.stunTimeMultiplier = 1f;
            enemyType.stunGameDifficultyMultiplier = 1f;
            enemyType.destroyOnDeath = false;
            // 1 / 0.2 s, so the door meter fills in the addon's door check interval.
            enemyType.doorSpeedMultiplier = Type05BodyTuning.DoorSpeedMultiplier;
            enemyType.isOutsideEnemy = false;
            enemyType.isDaytimeEnemy = false;
            enemyType.normalizedTimeInDayToLeave = 1f;
            enemyType.probabilityCurve = AnimationCurve.Constant(0f, 1f, 1f);
            enemyType.numberSpawnedFalloff = AnimationCurve.Linear(0f, 1f, 1f, 0.25f);
            enemyType.useNumberSpawnedFalloff = true;
            // About 2.4 m tall; DawnLib derives the size tag from this.
            enemyType.EnemySize = EnemySize.Giant;
            enemyType.disableAnimatorWhenFar = false;
            enemyType.SizeLimit = NavSizeLimit.NoLimit;
            CreatureSfx.Apply(enemyType, ai);
            return enemyType;
        }

        /// <summary>The larger horizontal scale, which scales a NavMesh radius or a Y-axis capsule's radius.</summary>
        internal static float HorizontalScale(Vector3 scale) => Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
    }
}
