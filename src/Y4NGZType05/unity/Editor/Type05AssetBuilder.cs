using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEditor.Rendering.HighDefinition;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Video;
using Object = UnityEngine.Object;

namespace Y4NGZ.Type05Editor
{
    // Builds y4ngztype05.bundle for Unity 2022.3.9f1 + HDRP 14. The bundle carries no plugin script: the plugin
    // adds Type05AI, wires the relays, adds the audio sources and sets the NetworkObject hash when it registers the
    // prefab (Plugin.PreparePrefab). This file is excluded from the plugin build (unity\**);
    // asset-pipeline/type05/Build-Type05Bundle.ps1 stages every input into Assets/Y4NGZ/Type05, copies this file to
    // Assets/Y4NGZ/Type05/Editor/ and runs it headless.
    //
    // BuildAll: import settings -> victim clip import and generation -> materials -> controller -> prefabs
    // (measurements inside) -> pose offsets -> victim clip validation -> bundle. Every failed check throws before
    // anything later runs.
    //
    // Batch entries (never -nographics; each exits Unity with 0 on success):
    //   -executeMethod Y4NGZ.Type05Editor.Type05AssetBuilder.RunBuildAll -type05Out <dir>   last line TYPE05_BUILD_DONE ok=true|false
    //   -executeMethod Y4NGZ.Type05Editor.Type05AssetBuilder.RunValidateBundle -type05Bundle <file>   last line TYPE05_VALIDATE_DONE ok=true|false
    //   -executeMethod Y4NGZ.Type05Editor.Type05AssetBuilder.DumpVictimFidelitySamples [-type05FidelityDir <dir>]   not part of BuildAll
    public static class Type05AssetBuilder
    {
        private const string Tag = "[Type05AssetBuilder] ";
        private const string Root = "Assets/Y4NGZ/Type05";
        private const string PrefabPath = Root + "/Prefabs/Type05.prefab";
        private const string DormantPrefabPath = Root + "/Prefabs/Type05DormantBody.prefab";
        private const string ControllerPath = Root + "/Controllers/Type05.controller";
        private const string BundleName = "y4ngztype05.bundle";

        // The one height number: localScale of the model under VisualRoot. Heights measured from the geometry and the
        // body-size literals below follow it.
        public const float ModelScale = 1.15f;
        private const float ExpectedIdleHeight = 2.375f;
        private const float HeightTolerance = 0.01f;
        private const float GroundTolerance = 0.02f;
        private const float EyesDepthTolerance = 0.001f;
        private const string IdleClip = "idle_01";
        private const string DormantClip = "sleep_01";
        private static readonly string[] WakeClips = { "rise_01", "wake_agressive" };

        private const string SourceRoot = Root + "/Source";
        private const string RigPath = SourceRoot + "/Model/Type05_Rig.fbx";
        private const string ClipDir = SourceRoot + "/Clips";
        private const string RobotTextureDir = SourceRoot + "/Textures/Robot";
        private const string PropTextureDir = SourceRoot + "/Textures/Props";
        private const string PropModelDir = SourceRoot + "/Props";
        private const string AudioDir = SourceRoot + "/Audio";
        private const string BloodDir = SourceRoot + "/Blood";
        private const string VideoDir = SourceRoot + "/Video";
        private const string ClipTablePath = SourceRoot + "/Data/clips.json";
        private const string TableDir = Root + "/Tables";
        private const string MaterialDir = Root + "/Materials";
        private const string GeneratedDir = Root + "/Textures/Generated";
        private const string PropPrefabDir = Root + "/Prefabs/Props";
        private const string VfxPrefabDir = Root + "/Prefabs/Vfx";
        private const string VfxMeshDir = Root + "/Vfx";
        private const string ScanBeamShaderName = "Y4NGZ/Type05/ScanBeam";
        private const string ScanFlareShaderName = "Y4NGZ/Type05/ScanFlare";
        private const string ScanBeamMaterialPath = MaterialDir + "/Type05_ScanBeam.mat";
        private const string ScanFlareMaterialPath = MaterialDir + "/Type05_ScanFlare.mat";
        private const string ScanBeamMeshPath = VfxMeshDir + "/Type05_ScanBeamMesh.asset";
        private const string ScanFlareMeshPath = VfxMeshDir + "/Type05_ScanFlareMesh.asset";
        private const string ScanBeamPrefabPath = VfxPrefabDir + "/Type05_ScanBeam.prefab";
        private const string ScanFlarePrefabPath = VfxPrefabDir + "/Type05_ScanFlare.prefab";
        private const string HeadGlowPath = GeneratedDir + "/mat_character_type05_head_default_glow.png";
        // The blood the plugin loads (Type05BloodAssets): the 18 coat sheets and the 4 print frames in BloodDir, and the
        // print and drop materials in BloodMaterialDir, beside the drop's mask, which ships only as the drop's map.
        private const string BloodSheetPattern = "blood_*.png";
        private const string PrintFramePattern = "mechanical_blood_footprint_*.png";
        private const string PrintFramePrefix = BloodDir + "/mechanical_blood_footprint_";
        private const string BloodMaterialDir = Root + "/Blood";
        private const string PrintMaterialPath = BloodMaterialDir + "/Type05_BloodFootprint.mat";
        private const string DropMaterialPath = BloodMaterialDir + "/Type05_BloodDrop.mat";
        private const string DropMaskPath = BloodMaterialDir + "/Type05_BloodDropMask.png";
        private const string BloodShader = "HDRP/Lit";
        private const int PrintFrameMaxSize = 512;
        private const int DropMaskSize = 64;
        private const float PrintSmoothness = 0.35f;
        private const float DropSmoothness = 0.55f;
        // Type05BloodTuning's PrintWidth, PrintLift and DropStartSize, and Type05BloodDrip's DropColor; the blood renders use them.
        private const float PrintWidth = 0.304292f;
        private const float PrintLift = 0.003048f;
        private const float DropSize = 0.01397f;
        private static readonly Color DropColor = new Color32(120, 7, 5, 245);

        // Victim clips play on the vanilla player body (see "victim clips" below).
        private const string VictimDir = SourceRoot + "/Victim";
        private const string VictimTablePath = SourceRoot + "/Data/victim-clips.json";
        private const string VictimGeneratedDir = Root + "/Victim";
        private const string VanillaPlayerPrefabPath = "Assets/LethalCompany/Game/Prefabs/Player.prefab";
        private const string VictimModelPath = "ScavengerModel";
        private const string VictimRigPath = "ScavengerModel/metarig";
        private const string VictimSkinPath = "ScavengerModel/LOD1";
        private const string VictimArmsOnlyName = "ScavengerModelArmsOnly";
        private const string VictimRootBone = "spine";
        private const int VictimBoneCount = 43;
        private const string FidelityDirArg = "-type05FidelityDir";

        private const int EnemiesLayer = 19;
        private const int ScanNodeLayer = 22;
        private const int CollidersLayer = 11;
        private const float AgentRadius = 0.5f;
        // Body-size literals follow ModelScale; AgentRadius stays: the NavMesh is baked for a fixed agent type, so the radius only changes avoidance.
        private const float BodyWidth = 0.9f * ModelScale;
        private const float BlockerRadius = 0.45f * ModelScale;
        private const float ObstacleRadius = AgentRadius * ModelScale;
        private const float MinChestSize = 0.15f;
        private const float HeadGlowIntensity = 4f;
        private const float PropSmoothness = 0.35f;
        private const float VideoFrameRate = 29.97f;
        private const float VideoFrameRateTolerance = 0.05f;
        private const int VideoSize = 512;
        private const int VideoFrames = 90;

        private const int ExpectedClips = 41;
        private const int ExpectedAudio = 314;
        private const int ExpectedBlood = 18;
        private const int ExpectedPrintFrames = 4;
        private const int ExpectedRobotTextures = 11;
        private const int ExpectedPropTextures = 10;
        private const int ExpectedVictimClips = 4;

        private static readonly Color HeadGlowTint = new Color(1.461042f, 1.546543f, 1.0f, 1f);
        private static readonly string[] VideoNames = { "scan_movie_1", "scan_movie_2" };
        private static readonly string[] TableNames = { "events", "cues" };
        private static readonly string[] PropModels =
            { "Type05_PlasmaTorch", "Type05_WeldSeam", "Type05_WeldJoint", "Type05_WeldNozzle" };
        private static readonly string[] VictimNames = { "grab_start_01", "grab_start_01_low", "t5_kill_01", "grab_end_01" };

        // FBX slot name -> (base map, normal map, smoothness); the slot name is also the material name.
        private static readonly (string Slot, string Base, string Normal, float Smoothness)[] RobotMaterials =
        {
            ("MAT_ASN_Core_Brain", "mat_asn_core_brain_d", "mat_asn_core_brain_n", 0.45f),
            ("MAT_Cable_Sinew_01", "mat_cable_sinew_01_d", "mat_cable_sinew_01_n", 0.35f),
            ("MAT_Character_Type05_Armour_Default", "mat_character_type05_armour_default_d", "mat_character_type05_armour_default_n", 0.4f),
            ("MAT_Character_Type05_GripHand_Default", "mat_character_type05_armour_default_d", "mat_character_type05_armour_default_n", 0.4f),
            ("MAT_Character_Type05_Head_Default", "mat_character_type05_head_default_d", "mat_character_type05_head_default_n", 0.4f),
            ("MAT_Character_Type05_Innards_Default", "mat_character_type05_innards_default_d", "mat_character_type05_innards_default_n", 0.3f),
            ("MAT_Character_Type05_RightForearm_Default", "mat_character_type05_armour_default_d", "mat_character_type05_armour_default_n", 0.4f),
            ("MAT_Character_Type05_RightLegArmour_Default", "mat_character_type05_armour_default_d", "mat_character_type05_armour_default_n", 0.4f),
            ("MAT_Character_Type05_RightLegInnards_Default", "mat_character_type05_innards_default_d", "mat_character_type05_innards_default_n", 0.3f),
        };
        private const string HeadSlot = "MAT_Character_Type05_Head_Default";

        // The look's torch: one material per slot, named as its texture in Source/Textures/Props.
        private static readonly string[] TorchSlots =
        {
            "black_ceramic_thermal_insulator", "charcoal_textured_grip", "dark_red_trigger_and_interlock", "exposed_aluminium_edges",
            "heat_aged_copper_nozzle", "machined_dark_steel", "muted_safety_orange", "recessed_matte_lcd", "smoked_green_protective_glass",
            "worn_pale_industrial_enamel",
        };
        // The weld props use the faithful door_tools solid tints: material -> tint (no map).
        private static readonly (string Material, Color Tint)[] WeldMaterials =
        {
            ("Prop_weld", new Color(0.62f, 0.60f, 0.56f, 1f)), ("Prop_heat", new Color(0.24f, 0.21f, 0.16f, 1f)),
            ("Prop_copper", new Color(0.48f, 0.25f, 0.10f, 1f)), ("Prop_dark", new Color(0.065f, 0.075f, 0.085f, 1f)),
            ("Prop_steel", new Color(0.46f, 0.49f, 0.50f, 1f)),
        };
        // FBX slot name -> material of the weld prop FBXs (the ".001" slots belong to the second mesh of a prop).
        private static readonly (string Slot, string Material)[] WeldSlots =
        {
            ("weld", "Prop_weld"), ("weld.001", "Prop_weld"), ("heat", "Prop_heat"), ("heat.001", "Prop_heat"),
            ("copper", "Prop_copper"), ("dark", "Prop_dark"), ("steel", "Prop_steel"),
        };

        // The names the plugin, the damage rules and the dormant body rely on; each exactly once under Model.
        private static readonly string[] RequiredNames =
        {
            "Type05", "Type05Mesh", "Type05Plate", "bone_head", "Socket_Grab_R", "Socket_Scan", "Socket_Cell", "Socket_Cell_Armour",
            "eyes", "core", "scanner", "grab", "grip_center", "blood_hand_left", "blood_hand_ring_left",
        };

        [Serializable]
        private class ClipEntry
        {
            public string name;
            public int frames;
            public float fps;
            public float seconds;
            public bool loop;
        }

        [Serializable]
        private class ClipTableFile
        {
            public ClipEntry[] clips;
        }

        private static ClipEntry[] clipTable;

        private static ClipEntry[] Clips
        {
            get
            {
                if (clipTable == null)
                {
                    var file = JsonUtility.FromJson<ClipTableFile>(File.ReadAllText(ProjectFile(ClipTablePath)));
                    Check(file != null && file.clips != null && file.clips.Length == ExpectedClips, $"{ClipTablePath} lists {ExpectedClips} clips");
                    Check(file.clips.Select(c => c.name).Distinct().Count() == ExpectedClips && file.clips.All(c => c.frames >= 2 && c.fps > 0f),
                        "clip names are unique and every clip has frames and fps");
                    clipTable = file.clips;
                }

                return clipTable;
            }
        }

        [Serializable]
        private class VictimRootSample
        {
            public float frame;
            public float[] origin_unity_m;
        }

        [Serializable]
        private class VictimEntry
        {
            public string name;
            public string fbx;
            public int frames;
            public float fps;
            public float duration_s;
            public string frame;
            public float origin_scale;
            public VictimRootSample[] frame_zero_and_paired_event_root_positions;
        }

        [Serializable]
        private class VictimTableFile
        {
            public float rig_scale_k;
            public VictimEntry[] clips;
        }

        private static VictimTableFile victimFile;

        private static VictimTableFile VictimFile
        {
            get
            {
                if (victimFile == null)
                {
                    var file = JsonUtility.FromJson<VictimTableFile>(File.ReadAllText(ProjectFile(VictimTablePath)));
                    Check(file != null && file.clips != null && file.clips.Length == ExpectedVictimClips && file.rig_scale_k > 0f, $"{VictimTablePath} lists rig_scale_k and {ExpectedVictimClips} clips");
                    Check(file.clips.Select(c => c.name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(VictimNames.OrderBy(n => n, StringComparer.Ordinal)), $"{VictimTablePath} names the victim clips {string.Join(", ", VictimNames)}");
                    foreach (VictimEntry entry in file.clips)
                    {
                        Check(entry.fbx == VictimFbxName(entry.name) && entry.frames >= 1 && entry.fps > 0f && entry.origin_scale > 0f
                            && Mathf.Abs(entry.duration_s - (entry.frames - 1) / entry.fps) <= 0.5f / entry.fps,
                            $"victim {entry.name} has its fbx, frames, fps, origin_scale and duration_s = (frames - 1) / fps");
                        VictimRootSample[] samples = entry.frame_zero_and_paired_event_root_positions;
                        Check(samples != null && samples.Length > 0 && samples[0].frame == 0f && samples.All(s => s.frame >= 0f && s.frame <= entry.frames - 1 && s.origin_unity_m != null && s.origin_unity_m.Length == 3),
                            $"victim {entry.name} lists root samples starting at frame 0, each an xyz origin_unity_m inside its frames");
                    }

                    victimFile = file;
                }

                return victimFile;
            }
        }

        private static VictimEntry[] VictimTable => VictimFile.clips;

        // One measured pose: bounds in prefab-root space.
        private sealed class Measure
        {
            public Bounds Mesh;
            public Bounds Plate;
            public Bounds All;
            public Transform Eyes;
            public Transform HeadBone;
        }

        [MenuItem("Y4NGZ Tools/Type05/Build All")]
        public static void BuildAll() => BuildAll(Path.GetFullPath("AssetBundles/Type05"), null);

        public static void RunBuildAll()
        {
            bool ok = false;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-type05Out");
                Check(index >= 0 && index + 1 < args.Length, "-type05Out <dir> on the command line");
                int renders = Array.IndexOf(args, "-type05Renders");
                BuildAll(Path.GetFullPath(args[index + 1]), renders >= 0 && renders + 1 < args.Length ? Path.GetFullPath(args[renders + 1]) : null);
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "BuildAll failed: " + e);
            }
            finally
            {
                Log("TYPE05_BUILD_DONE ok=" + (ok ? "true" : "false"));
            }

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        public static void RunValidateBundle()
        {
            bool ok = false;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                int index = Array.IndexOf(args, "-type05Bundle");
                Check(index >= 0 && index + 1 < args.Length, "-type05Bundle <path> on the command line");
                ValidateBundle(args[index + 1]);
                ok = true;
            }
            catch (Exception e)
            {
                Debug.LogError(Tag + "ValidateBundle failed: " + e);
            }
            finally
            {
                Log("TYPE05_VALIDATE_DONE ok=" + (ok ? "true" : "false"));
            }

            if (Application.isBatchMode)
                EditorApplication.Exit(ok ? 0 : 1);
        }

        private static void BuildAll(string outputDir, string rendersDir)
        {
            Log($"BuildAll START Unity {Application.unityVersion} ModelScale={F(ModelScale)} out={outputDir}");
            ImportSettings();
            ImportVictimClips();
            BuildVictimClips();
            BuildMaterials();
            BuildController();
            BuildPrefabs();
            LogPoseOffsets();
            ValidateVictimClips();
            BuildBundle(outputDir);
            if (rendersDir != null)
                RenderViews(rendersDir);
        }

        // ---- import settings -------------------------------------------------------------------------------

        private static void ImportSettings()
        {
            string[] robot = StagedFiles(RobotTextureDir, "*.png");
            string[] props = StagedFiles(PropTextureDir, "*.png");
            string[] blood = StagedFiles(BloodDir, BloodSheetPattern);
            string[] prints = StagedFiles(BloodDir, PrintFramePattern);
            Check(robot.Length == ExpectedRobotTextures, $"{ExpectedRobotTextures} robot textures staged (found {robot.Length})");
            Check(props.Length == ExpectedPropTextures, $"{ExpectedPropTextures} prop textures staged (found {props.Length})");
            Check(blood.Length == ExpectedBlood, $"{ExpectedBlood} blood textures staged (found {blood.Length})");
            Check(prints.SequenceEqual(PrintFramePaths()) && StagedFiles(BloodDir, "*.png").Length == ExpectedBlood + ExpectedPrintFrames,
                $"{ExpectedPrintFrames} print frames {PrintFramePrefix}<0..{ExpectedPrintFrames - 1}>.png staged beside the sheets and nothing else (found {prints.Length})");
            Check(StagedFiles(BloodMaterialDir, "*.png").SequenceEqual(new[] { DropMaskPath }), $"the drop mask {DropMaskPath} staged and no other PNG beside it");

            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in robot)
                {
                    string name = Path.GetFileNameWithoutExtension(path);
                    if (name.EndsWith("_d", StringComparison.Ordinal) || name.EndsWith("_n", StringComparison.Ordinal))
                        ConfigureTexture(path, normal: name.EndsWith("_n", StringComparison.Ordinal), max: 1024, alphaSource: TextureImporterAlphaSource.None, highQuality: name.EndsWith("_d", StringComparison.Ordinal));
                }

                foreach (string path in props)
                    ConfigureTexture(path, normal: false, max: 512, alphaSource: TextureImporterAlphaSource.FromInput);
                foreach (string path in blood)
                    ConfigureTexture(path, normal: false, max: 1024, alphaSource: TextureImporterAlphaSource.FromInput);
                foreach (string path in prints)
                    ConfigureTexture(path, normal: false, max: PrintFrameMaxSize, alphaSource: TextureImporterAlphaSource.FromInput, alphaIsTransparency: true, wrapMode: TextureWrapMode.Clamp);
                ConfigureTexture(DropMaskPath, normal: false, max: DropMaskSize, alphaSource: TextureImporterAlphaSource.FromInput, alphaIsTransparency: true, wrapMode: TextureWrapMode.Clamp);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            foreach (string path in robot.Where(p => p.EndsWith("_n.png", StringComparison.Ordinal)))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Check(importer.textureType == TextureImporterType.NormalMap && !importer.flipGreenChannel && !importer.sRGBTexture, Path.GetFileName(path) + " imports as a linear normal map without a green flip");
            }

            foreach (string path in prints.Append(DropMaskPath))
            {
                var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                Texture2D texture = Require<Texture2D>(path);
                Log($"BLOOD_TEXTURE {Path.GetFileName(path)} {texture.width}x{texture.height} format={texture.format} mips={texture.mipmapCount} wrap={texture.wrapMode}");
                Check(importer.sRGBTexture && importer.alphaIsTransparency && importer.mipmapEnabled && !importer.isReadable && texture.wrapMode == TextureWrapMode.Clamp && texture.mipmapCount > 1,
                    Path.GetFileName(path) + " imports sRGB, alpha as transparency, mipmapped, clamped and not readable");
            }

            Log($"Import textures PASS: {robot.Length} robot, {props.Length} props, {blood.Length} blood, {prints.Length} print frames, 1 drop mask");

            string[] audio = AudioFiles();
            Check(audio.Length == ExpectedAudio, $"{ExpectedAudio} audio files staged (found {audio.Length})");
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string path in audio)
                    ConfigureAudio(path);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            float seconds = 0f;
            foreach (string path in audio)
            {
                AudioClip clip = Require<AudioClip>(path);
                Check(clip.length > 0f && clip.loadType == AudioClipLoadType.CompressedInMemory, $"{path} imports with a length and CompressedInMemory");
                seconds += clip.length;
            }

            Log($"Import audio PASS: {audio.Length} Vorbis 0.7 CompressedInMemory clips, {F(seconds)} s in total");

            foreach (string name in VideoNames)
                ConfigureVideo(VideoPath(name));

            ConfigureModel(RigPath, ModelImporterAnimationType.Generic, null, animated: false, importMaterials: true);
            Avatar avatar = Require<Avatar>(RigPath);
            Check(avatar.isValid && !avatar.isHuman, "valid Generic avatar from " + RigPath);
            GameObject rig = Require<GameObject>(RigPath);

            string[] clipFiles = StagedFiles(ClipDir, "*.fbx");
            Check(clipFiles.Length == ExpectedClips && Clips.All(c => clipFiles.Contains(ClipPath(c.name))), $"{ExpectedClips} clip FBXs staged, one per clips.json entry");
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (ClipEntry entry in Clips)
                    ConfigureModel(ClipPath(entry.name), ModelImporterAnimationType.Generic, avatar, animated: true, importMaterials: false);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            foreach (ClipEntry entry in Clips)
                ImportClip(entry, rig);

            foreach (string name in PropModels)
                ConfigureModel(PropModelPath(name), ModelImporterAnimationType.None, null, animated: false, importMaterials: true);
            AssetDatabase.SaveAssets();
            Log($"ImportSettings PASS: rig, {Clips.Length} clips, {audio.Length} sounds, {VideoNames.Length} videos, {PropModels.Length} prop models");
        }

        private static void ImportClip(ClipEntry entry, GameObject rig)
        {
            string path = ClipPath(entry.name);
            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
            Check(takes.Length == 1, $"{path} holds one take (found {takes.Length})");
            ModelImporterClipAnimation take = takes[0];
            take.name = entry.name;
            take.loopTime = entry.loop;
            take.loopPose = false;
            take.lockRootRotation = false;
            take.lockRootHeightY = false;
            take.lockRootPositionXZ = false;
            take.keepOriginalOrientation = true;
            take.keepOriginalPositionY = true;
            take.keepOriginalPositionXZ = true;
            take.events = Array.Empty<AnimationEvent>();
            importer.clipAnimations = new[] { take };
            importer.SaveAndReimport();

            AnimationClip clip = LoadClip(entry.name);
            EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
            string[] paths = bindings.Select(b => b.path).Distinct().ToArray();
            string[] unbound = paths.Where(p => p.Length > 0 && rig.transform.Find(p) == null).ToArray();
            Check(bindings.Length > 0 && unbound.Length == 0, $"{entry.name} curve paths bind to the rig (unbound: {string.Join(", ", unbound)})");

            float diffFrames = (clip.length - entry.seconds) * entry.fps;
            Log($"CLIP {entry.name} s1={F(entry.seconds)} unity={F(clip.length)} fps={F(clip.frameRate)} frames={entry.frames} loop={clip.isLooping} diff_frames={F(diffFrames)} bindings={bindings.Length} paths={paths.Length}");
            Check(Mathf.Abs(clip.length - entry.seconds) <= 1f / entry.fps, $"{entry.name} length {F(clip.length)} s is within one frame of {F(entry.seconds)} s");
            Check(clip.isLooping == entry.loop && clip.events.Length == 0, $"{entry.name} loop={clip.isLooping} (expected {entry.loop}), no events");
        }

        private static ModelImporter ConfigureModel(string path, ModelImporterAnimationType type, Avatar avatar, bool animated, bool importMaterials)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            Check(importer != null, "ModelImporter for " + path);
            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.bakeAxisConversion = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.isReadable = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.preserveHierarchy = true;
            importer.addCollider = false;
            importer.materialImportMode = importMaterials ? ModelImporterMaterialImportMode.ImportViaMaterialDescription : ModelImporterMaterialImportMode.None;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
            importer.animationType = type;
            if (type == ModelImporterAnimationType.Generic)
            {
                importer.optimizeGameObjects = false;
                importer.motionNodeName = string.Empty;
                importer.avatarSetup = avatar == null ? ModelImporterAvatarSetup.CreateFromThisModel : ModelImporterAvatarSetup.CopyFromOther;
                importer.sourceAvatar = avatar;
            }

            importer.importAnimation = animated;
            importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
            importer.resampleCurves = true;
            importer.SaveAndReimport();
            return importer;
        }

        private static void ConfigureTexture(string path, bool normal, int max, TextureImporterAlphaSource alphaSource, bool highQuality = false,
            bool alphaIsTransparency = false, TextureWrapMode wrapMode = TextureWrapMode.Repeat)
        {
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            Check(importer != null, "TextureImporter for " + path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.flipGreenChannel = false;
            importer.sRGBTexture = !normal;
            importer.alphaSource = alphaSource;
            importer.alphaIsTransparency = alphaIsTransparency;
            importer.wrapMode = wrapMode;
            importer.mipmapEnabled = true;
            importer.isReadable = false;
            importer.maxTextureSize = max;
            importer.textureCompression = highQuality ? TextureImporterCompression.CompressedHQ : TextureImporterCompression.Compressed;
            importer.crunchedCompression = false;
            importer.SaveAndReimport();
        }

        private static void ConfigureAudio(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as AudioImporter;
            Check(importer != null, "AudioImporter for " + path);
            AudioImporterSampleSettings settings = importer.defaultSampleSettings;
            settings.loadType = AudioClipLoadType.CompressedInMemory;
            settings.compressionFormat = AudioCompressionFormat.Vorbis;
            settings.quality = 0.7f;
            settings.sampleRateSetting = AudioSampleRateSetting.PreserveSampleRate;
            settings.preloadAudioData = true;
            importer.defaultSampleSettings = settings;
            importer.forceToMono = false;
            importer.loadInBackground = false;
            importer.SaveAndReimport();
        }

        private static void ConfigureVideo(string path)
        {
            var importer = AssetImporter.GetAtPath(path) as VideoClipImporter;
            Check(importer != null, "VideoClipImporter for " + path);
            importer.keepAlpha = false;
            VideoImporterTargetSettings settings = importer.defaultTargetSettings;
            settings.enableTranscoding = false;
            importer.defaultTargetSettings = settings;
            importer.ClearTargetSettings("Standalone");
            importer.SaveAndReimport();

            VideoClip clip = Require<VideoClip>(path);
            Log($"VIDEO {clip.name} width={clip.width} height={clip.height} frameCount={clip.frameCount} frameRate={F((float)clip.frameRate)} length={F((float)clip.length)}");
            Check(clip.width == VideoSize && clip.height == VideoSize && clip.frameCount == VideoFrames
                && Math.Abs(clip.frameRate - VideoFrameRate) <= VideoFrameRateTolerance, $"{path} is {VideoSize}x{VideoSize}, {VideoFrames} frames at about {VideoFrameRate} fps");
        }

        // ---- materials -------------------------------------------------------------------------------------

        private static void BuildMaterials()
        {
            EnsureFolder(MaterialDir);
            BakeHeadGlow();
            Texture2D glow = Require<Texture2D>(HeadGlowPath);

            foreach (var (slot, baseName, normalName, smoothness) in RobotMaterials)
            {
                Material material = Lit(slot, Require<Texture2D>(RobotTexturePath(baseName)), Color.white, Require<Texture2D>(RobotTexturePath(normalName)), smoothness);
                if (slot == HeadSlot)
                {
                    material.SetTexture("_EmissiveColorMap", glow);
                    material.SetFloat("_UseEmissiveIntensity", 0f);
                    material.SetColor("_EmissiveColor", new Color(HeadGlowTint.r * HeadGlowIntensity, HeadGlowTint.g * HeadGlowIntensity, HeadGlowTint.b * HeadGlowIntensity, 1f));
                }

                Finish(material);
            }

            foreach (string slot in TorchSlots)
                Finish(Lit(slot, Require<Texture2D>(PropTexturePath(slot)), Color.white, null, PropSmoothness));
            foreach (var (name, tint) in WeldMaterials)
                Finish(Lit(name, null, tint, null, PropSmoothness));
            AssetDatabase.SaveAssets();

            foreach (string name in RobotMaterials.Select(m => m.Slot).Concat(TorchSlots).Concat(WeldMaterials.Select(m => m.Material)))
            {
                Material material = Require<Material>(MaterialPath(name));
                Check(material.shader.isSupported, name + " shader " + material.shader.name + " is supported");
                Log($"Material {name}: shader={material.shader.name} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
            }

            foreach (var (slot, _, _, _) in RobotMaterials)
                Check(Require<Material>(MaterialPath(slot)).IsKeywordEnabled("_NORMALMAP"), slot + " enables _NORMALMAP");
            Check(Require<Material>(MaterialPath(HeadSlot)).IsKeywordEnabled("_EMISSIVE_COLOR_MAP"), HeadSlot + " enables _EMISSIVE_COLOR_MAP");

            RemapMaterials(RigPath, RobotMaterials.Select(m => (m.Slot, m.Slot)).ToArray());
            RemapMaterials(PropModelPath("Type05_PlasmaTorch"), TorchSlots.Select(s => (s, s)).ToArray());
            foreach (string name in PropModels.Skip(1))
                RemapMaterials(PropModelPath(name), WeldSlots);
            BuildBloodMaterials();
            Log("BuildMaterials PASS");
        }

        // The print and the drop: transparent HDRP/Lit with alpha blending, so the scene's lights and exposure shade them
        // like the floor under them. Single-sided, fogged, metallic 0, no depth writes, alpha clip or decals, sort
        // priority 0, and specular faded with the alpha so the clear part of a quad shows no sheen. A print's map is set
        // per print by property block (frame 0 is the material's own) over a white base colour, so it shows the frame's
        // tint at the print's alpha; the drop's map is the round mask, and HDRP/Lit ignores particle vertex colour, so its
        // base colour DropColor is what shows.
        private static void BuildBloodMaterials()
        {
            EnsureFolder(BloodMaterialDir);
            Finish(TransparentLit(PrintMaterialPath, Require<Texture2D>(PrintFramePaths()[0]), Color.white, PrintSmoothness));
            Finish(TransparentLit(DropMaterialPath, Require<Texture2D>(DropMaskPath), DropColor, DropSmoothness));
            AssetDatabase.SaveAssets();
            CheckBloodMaterials("Material", Require<Material>);
        }

        private static Material TransparentLit(string path, Texture2D map, Color color, float smoothness)
        {
            Material material = LoadOrCreateMaterial(path, BloodShader);
            material.SetColor("_BaseColor", color);
            material.SetTexture("_BaseColorMap", map);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", smoothness);
            HDMaterial.SetSurfaceType(material, true);
            material.SetFloat("_BlendMode", 0f); // HDRP's BlendMode.Alpha
            material.SetFloat("_EnableBlendModePreserveSpecularLighting", 0f);
            material.SetFloat("_EnableFogOnTransparent", 1f);
            material.SetFloat("_TransparentZWrite", 0f);
            material.SetFloat("_TransparentSortPriority", 0f);
            material.SetFloat("_DoubleSidedEnable", 0f);
            material.SetFloat("_AlphaCutoffEnable", 0f);
            material.SetFloat("_SupportDecals", 0f);
            return material;
        }

        // Logs both blood materials under tag and checks them against BuildBloodMaterials. They have no _UnlitColorMap,
        // so Type05BloodAssets reads _BaseColorMap and _BaseColor.
        private static void CheckBloodMaterials(string tag, Func<string, Material> load)
        {
            foreach (var (path, color, mapName, smoothness) in new[]
            {
                (PrintMaterialPath, Color.white, Path.GetFileNameWithoutExtension(PrintFramePaths()[0]), PrintSmoothness),
                (DropMaterialPath, DropColor, Path.GetFileNameWithoutExtension(DropMaskPath), DropSmoothness),
            })
            {
                Material material = load(path);
                Check(material != null, "Material " + path);
                Texture map = material.GetTexture("_BaseColorMap");
                Log($"{tag} {path} shader={material.shader.name} supported={material.shader.isSupported} queue={material.renderQueue} surface={F(material.GetFloat("_SurfaceType"))} blend={F(material.GetFloat("_BlendMode"))} src={F(material.GetFloat("_SrcBlend"))} dst={F(material.GetFloat("_DstBlend"))} zwrite={F(material.GetFloat("_ZWrite"))} cull={F(material.GetFloat("_CullMode"))} preserveSpecular={F(material.GetFloat("_EnableBlendModePreserveSpecularLighting"))} decals={F(material.GetFloat("_SupportDecals"))} sortPriority={F(material.GetFloat("_TransparentSortPriority"))} metallic={F(material.GetFloat("_Metallic"))} smoothness={F(material.GetFloat("_Smoothness"))} color={material.GetColor("_BaseColor")} map={(map != null ? map.name : "none")} keywords=[{string.Join(" ", material.shaderKeywords.OrderBy(k => k, StringComparer.Ordinal))}]");
                Check(material.shader.name == BloodShader && material.shader.isSupported && !material.HasProperty("_UnlitColorMap"), $"{path} is {BloodShader}, supported, without _UnlitColorMap");
                Check(material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") && material.IsKeywordEnabled("_ENABLE_FOG_ON_TRANSPARENT") && material.IsKeywordEnabled("_DISABLE_DECALS")
                    && material.renderQueue == (int)RenderQueue.Transparent && material.GetFloat("_BlendMode") == 0f
                    && material.GetFloat("_SrcBlend") == (float)UnityEngine.Rendering.BlendMode.One && material.GetFloat("_DstBlend") == (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha
                    && material.GetFloat("_ZWrite") == 0f && material.GetFloat("_DoubleSidedEnable") == 0f && material.GetFloat("_AlphaCutoffEnable") == 0f
                    && material.GetFloat("_EnableBlendModePreserveSpecularLighting") == 0f && material.GetFloat("_TransparentSortPriority") == 0f,
                    $"{path} is transparent, alpha blended, fogged, decal-free, single-sided, at sort priority 0, without alpha clip, depth writes or kept specular");
                Check(material.GetColor("_BaseColor") == color && map != null && map.name == mapName && material.GetFloat("_Metallic") == 0f && Mathf.Approximately(material.GetFloat("_Smoothness"), smoothness),
                    $"{path} has base colour {color}, map {mapName}, metallic 0 and smoothness {F(smoothness)}");
            }
        }

        // HDRP's emissive map is not multiplied by the base colour, so the glow map is baked:
        // toSRGB(toLinear(base, bilinear) * mask.r) at the mask's size.
        private static void BakeHeadGlow()
        {
            EnsureFolder(GeneratedDir);
            var baseMap = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
            var maskMap = new Texture2D(2, 2, TextureFormat.RGBA32, false, true) { wrapMode = TextureWrapMode.Clamp };
            var glow = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            try
            {
                Check(baseMap.LoadImage(File.ReadAllBytes(ProjectFile(RobotTexturePath("mat_character_type05_head_default_d")))), "decode the head base map");
                Check(maskMap.LoadImage(File.ReadAllBytes(ProjectFile(RobotTexturePath("mat_character_type05_head_default_e")))), "decode the head glow mask");
                int width = maskMap.width;
                int height = maskMap.height;
                var pixels = new Color32[width * height];
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        Color source = baseMap.GetPixelBilinear((x + 0.5f) / width, (y + 0.5f) / height);
                        float mask = maskMap.GetPixel(x, y).r;
                        pixels[y * width + x] = new Color32(Glow(source.r, mask), Glow(source.g, mask), Glow(source.b, mask), 255);
                    }
                }

                glow.Reinitialize(width, height);
                glow.SetPixels32(pixels);
                glow.Apply();
                File.WriteAllBytes(ProjectFile(HeadGlowPath), glow.EncodeToPNG());
                Log($"BakeHeadGlow {width}x{height} from base {baseMap.width}x{baseMap.height}");
            }
            finally
            {
                Object.DestroyImmediate(baseMap);
                Object.DestroyImmediate(maskMap);
                Object.DestroyImmediate(glow);
            }

            AssetDatabase.ImportAsset(HeadGlowPath, ImportAssetOptions.ForceSynchronousImport);
            ConfigureTexture(HeadGlowPath, normal: false, max: 1024, alphaSource: TextureImporterAlphaSource.None, highQuality: true);
        }

        private static byte Glow(float srgb, float mask) =>
            (byte)Mathf.RoundToInt(Mathf.Clamp01(Mathf.LinearToGammaSpace(Mathf.GammaToLinearSpace(srgb) * mask)) * 255f);

        private static Material Lit(string name, Texture2D baseMap, Color baseColor, Texture2D normalMap, float smoothness)
        {
            Material material = LoadOrCreateMaterial(MaterialPath(name), "HDRP/Lit");
            material.SetColor("_BaseColor", baseColor);
            material.SetTexture("_BaseColorMap", baseMap);
            material.SetTexture("_NormalMap", normalMap);
            material.SetFloat("_NormalScale", 1f);
            material.SetFloat("_Metallic", 0f);
            material.SetFloat("_Smoothness", smoothness);
            return material;
        }

        // An existing material is reset to the shader defaults so a rebuild never keeps stale values.
        private static Material LoadOrCreateMaterial(string path, string shaderName)
        {
            Shader shader = Shader.Find(shaderName);
            Check(shader != null, "shader " + shaderName);
            string name = Path.GetFileNameWithoutExtension(path);
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                material = new Material(shader) { name = name };
                AssetDatabase.CreateAsset(material, path);
                return material;
            }

            var defaults = new Material(shader);
            material.shader = shader;
            material.CopyPropertiesFromMaterial(defaults);
            Object.DestroyImmediate(defaults);
            return material;
        }

        private static void Finish(Material material)
        {
            HDMaterial.ValidateMaterial(material);
            HDShaderUtils.ResetMaterialKeywords(material);
            EditorUtility.SetDirty(material);
        }

        // Every slot the FBX carries must be in the map; a slot missing from the FBX is fine, one missing from the map is not.
        private static void RemapMaterials(string modelPath, (string Slot, string Material)[] map)
        {
            string[] slots = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>().Select(m => m.name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            string[] unmapped = slots.Where(s => map.All(m => m.Slot != s)).ToArray();
            Check(slots.Length > 0 && unmapped.Length == 0, $"{modelPath} slots [{string.Join(", ", slots)}] all map to a material (unmapped: {string.Join(", ", unmapped)})");

            var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
            foreach (string slot in slots)
                importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), slot), Require<Material>(MaterialPath(map.First(m => m.Slot == slot).Material)));
            importer.SaveAndReimport();

            string[] embedded = AssetDatabase.LoadAllAssetsAtPath(modelPath).OfType<Material>().Select(m => m.name).ToArray();
            Check(embedded.Length == 0, $"{modelPath} keeps no unmapped FBX material (found {string.Join(", ", embedded)})");
            string[] used = Require<GameObject>(modelPath).GetComponentsInChildren<Renderer>(true).SelectMany(r => r.sharedMaterials)
                .Select(m => m == null ? "<null>" : m.name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(used.Length > 0 && used.All(n => map.Any(m => m.Material == n)), $"{modelPath} renderers use [{string.Join(", ", used)}]");
            Log($"Remap {modelPath}: {string.Join(", ", slots.Select(s => s + "->" + map.First(m => m.Slot == s).Material))}");
        }

        // ---- controller ------------------------------------------------------------------------------------

        private static void BuildController()
        {
            EnsureFolder(Path.GetDirectoryName(ControllerPath).Replace('\\', '/'));
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            }
            else
            {
                controller.layers = Array.Empty<AnimatorControllerLayer>();
                foreach (Object sub in AssetDatabase.LoadAllAssetsAtPath(ControllerPath))
                {
                    if (sub != controller)
                        Object.DestroyImmediate(sub, true);
                }

                controller.AddLayer("Base Layer");
            }

            controller.parameters = Array.Empty<AnimatorControllerParameter>();
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            for (int i = 0; i < Clips.Length; i++)
            {
                AnimatorState state = machine.AddState(Clips[i].name, new Vector3(300f + (i / 20) * 260f, (i % 20) * 60f, 0f));
                state.motion = LoadClip(Clips[i].name);
                state.writeDefaultValues = true;
                if (Clips[i].name == IdleClip)
                    machine.defaultState = state;
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();

            AnimatorControllerLayer[] built = controller.layers;
            Check(built.Length == 1 && controller.parameters.Length == 0, "controller has one layer and no parameters");
            Check(machine.states.Length == ExpectedClips && machine.defaultState != null && machine.defaultState.name == IdleClip
                && machine.states.All(s => s.state.transitions.Length == 0 && s.state.motion is AnimationClip c && c.name == s.state.name)
                && machine.anyStateTransitions.Length == 0 && machine.entryTransitions.Length == 0 && machine.stateMachines.Length == 0,
                $"controller: {ExpectedClips} states named as their clips, default {IdleClip}, no transitions");
            Log($"BuildController PASS: 1 layer, {machine.states.Length} states, default {machine.defaultState.name}, no parameters, no transitions");
        }

        // ---- prefabs ---------------------------------------------------------------------------------------

        private static void BuildPrefabs()
        {
            EnsureFolder(Path.GetDirectoryName(PrefabPath).Replace('\\', '/'));
            EnsureFolder(PropPrefabDir);
            Check(Layer("Enemies") == EnemiesLayer && Layer("ScanNode") == ScanNodeLayer && Layer("Colliders") == CollidersLayer, "layers Enemies=19, ScanNode=22, Colliders=11");
            string[] tags = UnityEditorInternal.InternalEditorUtility.tags;
            Check(tags.Contains("Enemy") && tags.Contains("DoNotSet"), "tags Enemy and DoNotSet");
            BuildEnemyPrefab();
            BuildDormantPrefab();
            foreach (string name in PropModels)
                BuildPropPrefab(name);
            BuildScanVfxPrefabs();
            AssetDatabase.SaveAssets();
            Log("BuildPrefabs PASS");
        }

        // Builds the custom HDRP additive volumetric scan beam/ray frustum and scanner origin lens flare prefabs.
        private static void BuildScanVfxPrefabs()
        {
            EnsureFolder(MaterialDir);
            EnsureFolder(VfxMeshDir);
            EnsureFolder(VfxPrefabDir);

            Shader beamShader = Shader.Find(ScanBeamShaderName);
            Shader flareShader = Shader.Find(ScanFlareShaderName);
            Check(beamShader != null && beamShader.isSupported, $"shader {ScanBeamShaderName} found and supported");
            Check(flareShader != null && flareShader.isSupported, $"shader {ScanFlareShaderName} found and supported");

            var beamMat = new Material(beamShader) { name = "Type05_ScanBeam" };
            beamMat.SetColor("_Color", new Color(1.0f, 0.0f, 0.357f, 1.0f));
            beamMat.SetFloat("_AlphaScale", 0.85f);
            beamMat.SetFloat("_CoreBoost", 2.4f);
            beamMat.SetFloat("_AxialFalloff", 1.45f);
            beamMat.SetFloat("_EdgePower", 1.65f);
            beamMat.SetFloat("_RayStrength", 1.45f);
            beamMat.SetFloat("_SweepSpeed", 2.2f);
            SaveAsset(beamMat, ScanBeamMaterialPath);

            var flareMat = new Material(flareShader) { name = "Type05_ScanFlare" };
            flareMat.SetColor("_Color", new Color(1.0f, 0.0f, 0.357f, 1.0f));
            flareMat.SetFloat("_Intensity", 2.4f);
            flareMat.SetFloat("_StreakStrength", 0.9f);
            SaveAsset(flareMat, ScanFlareMaterialPath);

            Mesh beamMesh = BuildScanBeamMesh();
            SaveAsset(beamMesh, ScanBeamMeshPath);
            Mesh flareMesh = BuildScanFlareMesh();
            SaveAsset(flareMesh, ScanFlareMeshPath);

            SaveVfxPrefab("Type05_ScanBeam", Require<Mesh>(ScanBeamMeshPath), Require<Material>(ScanBeamMaterialPath), ScanBeamPrefabPath);
            SaveVfxPrefab("Type05_ScanFlare", Require<Mesh>(ScanFlareMeshPath), Require<Material>(ScanFlareMaterialPath), ScanFlarePrefabPath);
            Log("BuildScanVfxPrefabs PASS: beam + flare meshes, materials, shaders and prefabs built");
        }

        private static void SaveAsset(Object asset, string path)
        {
            if (AssetDatabase.LoadAssetAtPath<Object>(path) != null)
                AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(asset, path);
        }

        private static void SaveVfxPrefab(string name, Mesh mesh, Material material, string prefabPath)
        {
            var root = new GameObject(name);
            try
            {
                root.AddComponent<MeshFilter>().sharedMesh = mesh;
                MeshRenderer renderer = root.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderer.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
                SavePrefab(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // Unit pyramid along +Z (z = 0..1, aperture half-width 0.025 -> far half-width 1.0) combining a 4-sided
        // outer volumetric shell (color.r = 0) with 6 internal laser/lidar ray sheets (color.r = 1).
        private static Mesh BuildScanBeamMesh()
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var colors = new List<Color>();
            var tris = new List<int>();

            const float nearHalf = 0.025f;
            const int uSegs = 6;
            const int vSegs = 8;

            void AddSheet(Vector2 nearA, Vector2 nearB, Vector2 farA, Vector2 farB, float isRay, float phase, float alpha)
            {
                int baseIdx = verts.Count;
                Vector3 p00 = new Vector3(nearA.x, nearA.y, 0f);
                Vector3 p10 = new Vector3(nearB.x, nearB.y, 0f);
                Vector3 p01 = new Vector3(farA.x, farA.y, 1f);
                Vector3 p11 = new Vector3(farB.x, farB.y, 1f);
                Vector3 side = (p11 - p01).normalized;
                Vector3 fwd = (((p01 + p11) * 0.5f) - ((p00 + p10) * 0.5f)).normalized;
                Vector3 faceNormal = Vector3.Cross(fwd, side).normalized;
                if (faceNormal.sqrMagnitude < 1e-4f)
                    faceNormal = Vector3.up;

                Color col = new Color(isRay, phase, 0f, alpha);
                for (int iv = 0; iv <= vSegs; iv++)
                {
                    float v = (float)iv / vSegs;
                    Vector3 left = Vector3.Lerp(p00, p01, v);
                    Vector3 right = Vector3.Lerp(p10, p11, v);
                    for (int iu = 0; iu <= uSegs; iu++)
                    {
                        float u = (float)iu / uSegs;
                        verts.Add(Vector3.Lerp(left, right, u));
                        norms.Add(faceNormal);
                        uvs.Add(new Vector2(u, v));
                        colors.Add(col);
                    }
                }

                int row = uSegs + 1;
                for (int iv = 0; iv < vSegs; iv++)
                {
                    for (int iu = 0; iu < uSegs; iu++)
                    {
                        int a = baseIdx + iv * row + iu;
                        int b = a + 1;
                        int c = a + row;
                        int d = c + 1;
                        tris.Add(a); tris.Add(c); tris.Add(b);
                        tris.Add(b); tris.Add(c); tris.Add(d);
                    }
                }
            }

            // Outer 4 pyramid faces (volumetric shell).
            Vector2[] corners = { new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(1f, 1f), new Vector2(-1f, 1f) };
            for (int f = 0; f < 4; f++)
            {
                Vector2 c0 = corners[f];
                Vector2 c1 = corners[(f + 1) % 4];
                AddSheet(c0 * nearHalf, c1 * nearHalf, c0, c1, isRay: 0f, phase: f * 0.25f, alpha: 0.50f);
            }

            // 6 internal ray sheets radiating from the scanner aperture through the frustum volume.
            Vector2[] rayAxes =
            {
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(0.85f, 0.85f),
                new Vector2(0.85f, -0.85f),
                new Vector2(0.95f, 0.38f),
                new Vector2(0.38f, -0.95f),
            };
            for (int r = 0; r < rayAxes.Length; r++)
            {
                Vector2 axis = rayAxes[r];
                AddSheet(-axis * nearHalf, axis * nearHalf, -axis, axis, isRay: 1f, phase: r / (float)rayAxes.Length, alpha: 0.65f);
            }

            var mesh = new Mesh { name = "Type05_ScanBeamMesh" };
            mesh.SetVertices(verts);
            mesh.SetNormals(norms);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh BuildScanFlareMesh()
        {
            var mesh = new Mesh { name = "Type05_ScanFlareMesh" };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            });
            mesh.SetNormals(new[] { -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward });
            mesh.SetUVs(0, new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) });
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            mesh.RecalculateBounds();
            return mesh;
        }

        private static void BuildEnemyPrefab()
        {
            var root = new GameObject("Type05") { tag = "Enemy", layer = EnemiesLayer };
            try
            {
                GameObject model = AddBody(root, IdleClip, out Transform head);
                Measure idle = MeasurePose(root.transform, model.transform);
                float height = idle.All.size.y;
                LogMeasure("idle", idle);
                CheckFacing("idle", idle, root.transform, require: true);
                float expected = ExpectedIdleHeight * ModelScale;
                bool ground = Mathf.Abs(idle.All.min.y) <= GroundTolerance * ModelScale;
                bool tall = Mathf.Abs(height - expected) <= HeightTolerance * ModelScale;
                Check(tall && ground, $"idle height {F(height)} m is within {F(HeightTolerance * ModelScale)} m of {F(expected)} and minY {F(idle.All.min.y)} within {F(GroundTolerance * ModelScale)} m of 0 at ModelScale {F(ModelScale)}");

                AddComponentByName(root, "Unity.Netcode.NetworkObject");
                NavMeshAgent agent = root.AddComponent<NavMeshAgent>();
                agent.radius = AgentRadius;
                agent.height = height;
                agent.baseOffset = 0f;
                agent.speed = 0f;
                agent.angularSpeed = 0f;

                Animator animator = model.GetComponent<Animator>();
                animator.runtimeAnimatorController = Require<AnimatorController>(ControllerPath);
                animator.avatar = Require<Avatar>(RigPath);
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                AddScanNode(root, height);
                AddRelay(AddChild(root, "Collision", Vector3.zero), new Vector3(0f, height / 2f, 0f), new Vector3(BodyWidth, height, BodyWidth));

                Transform socket = One(model.transform, "Socket_Cell_Armour");
                GameObject chest = new GameObject("ChestHitbox") { tag = "Enemy", layer = EnemiesLayer };
                chest.transform.SetParent(socket, false);
                chest.transform.position = idle.Plate.center;
                Bounds local = LocalBounds(One(model.transform, "Type05Plate").GetComponent<Renderer>(), chest.transform);
                Vector3 size = Vector3.Max(local.size, Vector3.one * MinChestSize);
                AddRelay(chest, local.center, size);

                SavePrefab(root, PrefabPath);
                Log($"BuildEnemyPrefab PASS: H={F(height)}, ChestHitbox center={V(local.center)} size={V(size)} local, {V(Vector3.Scale(size, chest.transform.lossyScale))} world under {socket.name}, Head at {V(root.transform.InverseTransformPoint(head.position))}");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void BuildDormantPrefab()
        {
            var root = new GameObject("Type05DormantBody") { layer = EnemiesLayer };
            try
            {
                GameObject model = AddBody(root, DormantClip, out Transform head);
                Measure sleep = MeasurePose(root.transform, model.transform);
                LogMeasure("sleep", sleep);
                CheckFacing("sleep", sleep, root.transform, require: false);
                float height = sleep.All.size.y;
                Check(height > 0.1f, $"sleep pose height {F(height)} m is more than 0.1 m");

                // Nothing animates the dormant body: the pose is the saved transforms.
                Object.DestroyImmediate(model.GetComponent<Animator>());
                AddComponentByName(root, "Unity.Netcode.NetworkObject");

                NavMeshObstacle obstacle = root.AddComponent<NavMeshObstacle>();
                obstacle.shape = NavMeshObstacleShape.Capsule;
                obstacle.center = new Vector3(0f, height / 2f, 0f);
                obstacle.radius = ObstacleRadius;
                obstacle.height = height;
                obstacle.carving = true;
                obstacle.carveOnlyStationary = true;
                obstacle.enabled = true;

                GameObject blocker = AddChild(root, "Blocker", Vector3.zero);
                blocker.layer = CollidersLayer;
                CapsuleCollider capsule = blocker.AddComponent<CapsuleCollider>();
                capsule.isTrigger = false;
                capsule.direction = 1;
                capsule.center = new Vector3(0f, height / 2f, 0f);
                capsule.radius = BlockerRadius;
                capsule.height = height;

                AddScanNode(root, height);
                SavePrefab(root, DormantPrefabPath);
                Log($"BuildDormantPrefab PASS: Hd={F(height)}, Head at {V(root.transform.InverseTransformPoint(head.position))}");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        // VisualRoot (ModelScale) -> Model (the rig, unpacked, sampled at the pose's first frame) and the Head empty.
        private static GameObject AddBody(GameObject root, string poseClip, out Transform head)
        {
            GameObject visual = AddChild(root, "VisualRoot", Vector3.zero);
            visual.transform.localScale = Vector3.one * ModelScale;
            var model = (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(RigPath));
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.transform.SetParent(visual.transform, false);
            model.name = "Model";

            foreach (string name in RequiredNames)
                One(model.transform, name);
            Check(model.GetComponentsInChildren<Transform>(true).All(t => t.name != "Head"), "the rig has no transform named Head");
            Renderer meshRenderer = One(model.transform, "Type05Mesh").GetComponent<Renderer>();
            Renderer plateRenderer = One(model.transform, "Type05Plate").GetComponent<Renderer>();
            Check(meshRenderer != null && plateRenderer != null && meshRenderer != plateRenderer, "Type05Mesh and Type05Plate each own a renderer");
            Check(model.GetComponent<Animator>() != null && model.GetComponent<Animator>().avatar != null, "Animator with an avatar on the rig model");
            foreach (SkinnedMeshRenderer skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skin.updateWhenOffscreen = true;
                skin.shadowCastingMode = ShadowCastingMode.On;
                skin.receiveShadows = true;
            }

            LoadClip(poseClip).SampleAnimation(model, 0f);

            // The eye: on bone_head, at the eyes attachment, facing the root's forward.
            var eye = new GameObject("Head");
            eye.transform.SetParent(One(model.transform, "bone_head"), false);
            eye.transform.position = One(model.transform, "eyes").position;
            eye.transform.rotation = root.transform.rotation;
            head = eye.transform;

            foreach (Transform t in visual.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = EnemiesLayer;
            return model;
        }

        private static void AddScanNode(GameObject root, float height)
        {
            GameObject scan = AddChild(root, "ScanNode", new Vector3(0f, 0.65f * height, 0f));
            scan.layer = ScanNodeLayer;
            scan.tag = "DoNotSet";
            BoxCollider box = scan.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = Vector3.one * ModelScale;
            AddKinematicBody(scan);
            ScanNodeProperties properties = scan.AddComponent<ScanNodeProperties>();
            properties.headerText = "Type-05";
            properties.subText = string.Empty;
            properties.nodeType = 1;
            properties.minRange = 1;
            properties.maxRange = 18;
            properties.requiresLineOfSight = true;
            properties.creatureScanID = -1;
        }

        // A damage relay: trigger box, kinematic body, EnemyAICollisionDetect that the plugin binds at load.
        private static void AddRelay(GameObject owner, Vector3 center, Vector3 size)
        {
            owner.tag = "Enemy";
            owner.layer = EnemiesLayer;
            BoxCollider box = owner.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.center = center;
            box.size = size;
            AddKinematicBody(owner);
            EnemyAICollisionDetect detect = owner.AddComponent<EnemyAICollisionDetect>();
            detect.mainScript = null;
            detect.canCollideWithEnemies = true;
            detect.alwaysAllowHitting = true;
            detect.onlyCollideWhenGrounded = false;
        }

        private static void BuildPropPrefab(string name)
        {
            GameObject instance = InstantiateModel(PropModelPath(name), null, name);
            try
            {
                Check(instance.GetComponentsInChildren<Collider>(true).Length == 0, name + " has no collider");
                Check(instance.GetComponentsInChildren<Renderer>(true).All(r => r.sharedMaterials.All(m => m != null)), name + " renders with materials");
                foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                    t.gameObject.layer = 0;
                SavePrefab(instance, PropPrefabPath(name));
            }
            finally
            {
                Object.DestroyImmediate(instance);
            }
        }

        // ---- measurements ----------------------------------------------------------------------------------

        private static Measure MeasurePose(Transform root, Transform model)
        {
            var scratch = new Mesh();
            try
            {
                Renderer mesh = One(model, "Type05Mesh").GetComponent<Renderer>();
                Renderer plate = One(model, "Type05Plate").GetComponent<Renderer>();
                Bounds meshBounds = RootBounds(mesh, root, scratch);
                Bounds plateBounds = RootBounds(plate, root, scratch);
                Bounds all = meshBounds;
                all.Encapsulate(plateBounds);
                return new Measure { Mesh = meshBounds, Plate = plateBounds, All = all, Eyes = One(model, "eyes"), HeadBone = One(model, "bone_head") };
            }
            finally
            {
                Object.DestroyImmediate(scratch);
            }
        }

        // Skinned renderers are baked in the current pose (useScale: the baked vertices are renderer-local with the
        // lossy scale divided out, so the renderer's localToWorldMatrix, which carries the ancestors' scale, finishes the
        // carry into world space); static ones go through their transform.
        private static Vector3[] WorldVertices(Renderer renderer, Mesh scratch)
        {
            Transform t = renderer.transform;
            if (renderer is SkinnedMeshRenderer skin)
            {
                skin.BakeMesh(scratch, true);
                Matrix4x4 toWorld = t.localToWorldMatrix;
                return scratch.vertices.Select(v => toWorld.MultiplyPoint3x4(v)).ToArray();
            }

            var filter = renderer.GetComponent<MeshFilter>();
            Check(filter != null && filter.sharedMesh != null, renderer.name + " has a mesh");
            return filter.sharedMesh.vertices.Select(v => t.TransformPoint(v)).ToArray();
        }

        private static Bounds RootBounds(Renderer renderer, Transform root, Mesh scratch)
        {
            Vector3[] world = WorldVertices(renderer, scratch);
            Check(world.Length > 0, renderer.name + " has vertices");
            var bounds = new Bounds(root.InverseTransformPoint(world[0]), Vector3.zero);
            foreach (Vector3 v in world)
                bounds.Encapsulate(root.InverseTransformPoint(v));
            return bounds;
        }

        private static Bounds LocalBounds(Renderer renderer, Transform space)
        {
            var scratch = new Mesh();
            try
            {
                return RootBounds(renderer, space, scratch);
            }
            finally
            {
                Object.DestroyImmediate(scratch);
            }
        }

        private static void LogMeasure(string pose, Measure m)
        {
            Log($"BOUNDS {pose} minY={F(m.All.min.y)} maxY={F(m.All.max.y)} height={F(m.All.size.y)} sizeX={F(m.All.size.x)} sizeZ={F(m.All.size.z)}");
        }

        private static void CheckFacing(string pose, Measure m, Transform root, bool require)
        {
            float plateZ = m.Plate.center.z;
            float meshZ = m.Mesh.center.z;
            float eyesZ = root.InverseTransformPoint(m.Eyes.position).z;
            float headZ = root.InverseTransformPoint(m.HeadBone.position).z;
            Log($"FACING {pose} plateCenterZ={F(plateZ)} meshCenterZ={F(meshZ)} eyesZ={F(eyesZ)} headBoneZ={F(headZ)} eyesForwardZ={F(root.InverseTransformDirection(m.Eyes.forward).z)}");
            // The eyes attachment sits on the head bone's origin, so the plate is what tells front from back; the eyes
            // only have to be no further back than the head bone.
            if (require)
                Check(plateZ > meshZ && eyesZ >= headZ - EyesDepthTolerance, $"{pose}: the plate centre is in front (+Z) of the body centre and the eyes are not behind the head bone");
        }

        // Largest and mean distance of each armature transform from its sleep-pose position, in model space.
        private static void LogPoseOffsets()
        {
            GameObject probe = Object.Instantiate(Require<GameObject>(RigPath));
            try
            {
                Transform[] bones = One(probe.transform, "Type05").GetComponentsInChildren<Transform>(true);
                LoadClip(DormantClip).SampleAnimation(probe, 0f);
                Vector3[] sleep = bones.Select(b => probe.transform.InverseTransformPoint(b.position)).ToArray();
                foreach (string clip in WakeClips.Append(IdleClip))
                {
                    LoadClip(clip).SampleAnimation(probe, 0f);
                    float max = 0f;
                    float sum = 0f;
                    string maxBone = "-";
                    for (int i = 0; i < bones.Length; i++)
                    {
                        float distance = Vector3.Distance(probe.transform.InverseTransformPoint(bones[i].position), sleep[i]);
                        sum += distance;
                        if (distance > max)
                        {
                            max = distance;
                            maxBone = bones[i].name;
                        }
                    }

                    Log($"POSE_OFFSET from={DormantClip} to={clip} max_cm={F(max * 100f)} bone={maxBone} mean_cm={F(sum / bones.Length * 100f)}");
                }
            }
            finally
            {
                Object.DestroyImmediate(probe);
            }
        }

        // ---- victim clips ----------------------------------------------------------------------------------

        // The four victim clips play on the vanilla player body (Player.prefab ScavengerModel/metarig, Generic, root bone
        // spine, 43 bones). Each FBX under Source/Victim is animation-only, in Blender metres, with the vanilla net rig
        // scale k = ScavengerModel x metarig baked into its child offsets, unit bone scale and a spine scale of 1/F,
        // where F (origin_scale) is the lossy scale of the frame the spine translation is expressed in. The skin's
        // bindposes expect bone world scale k, so BuildVictimClips multiplies the spine scale curves by k and divides
        // every other bone's position curves by k; rotations and the spine translation are untouched. The raw FBX clips
        // stay in the project; the generated .anim copies ship.
        //
        // victim-clips.json holds rig_scale_k and, per clip: name, fbx, frames, fps, duration_s = (frames - 1) / fps, frame
        // (socket or root, documentation only), origin_scale and
        // frame_zero_and_paired_event_root_positions, a list of { frame, origin_unity_m } with frame 0 first.
        // origin_unity_m is the spine bone's m_LocalPosition (x, y, z) in Unity metres as the imported clip carries it
        // (the origin frame, before the vanilla rig scale) at time frame / fps; ValidateVictimClips compares it with the
        // generated clip's spine position curves at that time and allows 1 mm.

        private static void ImportVictimClips()
        {
            string[] expected = VictimNames.Select(VictimSourcePath).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            Check(StagedFiles(VictimDir, "*.fbx").SequenceEqual(expected), $"exactly the {ExpectedVictimClips} victim FBXs staged in {VictimDir}");
            foreach (VictimEntry entry in VictimTable)
            {
                ConfigureVictimClip(VictimSourcePath(entry.name), entry.name);
                AnimationClip clip = LoadClipAt(VictimSourcePath(entry.name), entry.name);
                Log($"VICTIM_IMPORT {entry.name} unity={F(clip.length)} fps={F(clip.frameRate)} frames={entry.frames} bindings={AnimationUtility.GetCurveBindings(clip).Length}");
            }

            AssetDatabase.SaveAssets();
            Log($"Import victim clips PASS: {ExpectedVictimClips} Generic NoAvatar FBXs, compression off, no events, not looping");
        }

        // Generic with no avatar: the clips bind by path to the vanilla body, never to the robot's avatar.
        private static void ConfigureVictimClip(string path, string clipName)
        {
            var importer = AssetImporter.GetAtPath(path) as ModelImporter;
            Check(importer != null, "ModelImporter for " + path);
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            importer.importAnimation = true;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            importer.resampleCurves = true;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.optimizeGameObjects = false;
            importer.addCollider = false;
            importer.globalScale = 1f;
            importer.useFileUnits = true;
            importer.SaveAndReimport();

            ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
            Check(takes.Length == 1, $"{path} holds one take (found {takes.Length})");
            ModelImporterClipAnimation take = takes[0];
            take.name = clipName;
            take.lockRootHeightY = true;
            take.lockRootPositionXZ = true;
            take.lockRootRotation = true;
            take.keepOriginalPositionY = true;
            take.keepOriginalPositionXZ = true;
            take.keepOriginalOrientation = true;
            take.loopTime = false;
            take.loopPose = false;
            take.events = Array.Empty<AnimationEvent>();
            importer.clipAnimations = new[] { take };
            importer.SaveAndReimport();
        }

        // Net rig scale of the vanilla body: ScavengerModel x ScavengerModel/metarig local scales (uniform), which must
        // be the rig_scale_k the clips were authored with.
        private static float ReadVictimRigScale()
        {
            GameObject player = Require<GameObject>(VanillaPlayerPrefabPath);
            Transform model = player.transform.Find(VictimModelPath);
            Transform rig = player.transform.Find(VictimRigPath);
            Check(model != null && rig != null, $"{VanillaPlayerPrefabPath} has {VictimModelPath} and {VictimRigPath}");
            Vector3 scale = Vector3.Scale(model.localScale, rig.localScale);
            float tolerance = Mathf.Abs(scale.x) * 1e-5f;
            Check(Mathf.Abs(scale.x - scale.y) <= tolerance && Mathf.Abs(scale.x - scale.z) <= tolerance,
                $"vanilla rig scale is uniform: {VictimModelPath} {V(model.localScale)} x {VictimRigPath} {V(rig.localScale)}");
            Log($"Victim rig scale k={K(scale.x)} from {VanillaPlayerPrefabPath} ({VictimModelPath} {K(model.localScale.x)} x {VictimRigPath} {K(rig.localScale.x)}), victim-clips.json rig_scale_k={K(VictimFile.rig_scale_k)}");
            Check(Mathf.Abs(VictimFile.rig_scale_k - scale.x) <= tolerance, $"{VictimTablePath} rig_scale_k {K(VictimFile.rig_scale_k)} matches the vanilla k {K(scale.x)} within 1e-5 relative");
            return scale.x;
        }

        private static void BuildVictimClips()
        {
            float k = ReadVictimRigScale();
            EnsureFolder(VictimGeneratedDir);
            foreach (VictimEntry entry in VictimTable)
            {
                string sourcePath = VictimSourcePath(entry.name);
                string generatedPath = VictimGeneratedPath(entry.name);
                var generated = new AnimationClip();
                EditorUtility.CopySerialized(LoadClipAt(sourcePath, entry.name), generated);
                generated.name = entry.name;

                var changed = new List<EditorCurveBinding>();
                var curves = new List<AnimationCurve>();
                foreach (EditorCurveBinding binding in AnimationUtility.GetCurveBindings(generated))
                {
                    if (binding.type != typeof(Transform))
                        continue;
                    bool spine = binding.path == VictimRootBone;
                    bool scaleUp = spine && binding.propertyName.StartsWith("m_LocalScale.", StringComparison.Ordinal);
                    bool scaleDown = !spine && binding.propertyName.StartsWith("m_LocalPosition.", StringComparison.Ordinal);
                    if (!scaleUp && !scaleDown)
                        continue;

                    AnimationCurve curve = AnimationUtility.GetEditorCurve(generated, binding);
                    Keyframe[] keys = curve.keys;
                    for (int i = 0; i < keys.Length; i++)
                    {
                        keys[i].value = scaleUp ? keys[i].value * k : keys[i].value / k;
                        keys[i].inTangent = scaleUp ? keys[i].inTangent * k : keys[i].inTangent / k;
                        keys[i].outTangent = scaleUp ? keys[i].outTangent * k : keys[i].outTangent / k;
                    }

                    curve.keys = keys;
                    changed.Add(binding);
                    curves.Add(curve);
                }

                AnimationUtility.SetEditorCurves(generated, changed.ToArray(), curves.ToArray());
                AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(generated);
                settings.loopTime = false;
                AnimationUtility.SetAnimationClipSettings(generated, settings);
                AnimationUtility.SetAnimationEvents(generated, Array.Empty<AnimationEvent>());

                // Overwritten in place so the asset GUID (and its .meta) stays stable across rebuilds.
                var existing = AssetDatabase.LoadAssetAtPath<AnimationClip>(generatedPath);
                if (existing != null)
                {
                    EditorUtility.CopySerialized(generated, existing);
                    EditorUtility.SetDirty(existing);
                    Object.DestroyImmediate(generated);
                }
                else
                {
                    AssetDatabase.CreateAsset(generated, generatedPath);
                }

                Log($"Victim clip generated: {generatedPath} from {sourcePath} (F={F(entry.origin_scale)}, spine scale x k, {changed.Count} curves converted)");
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // Plays each generated clip's bindings against the vanilla body (Player.prefab instantiated in memory, never
        // saved): Generic playerBodyAnimator root ScavengerModel/metarig, 43 bones.
        private static void ValidateVictimClips()
        {
            float k = ReadVictimRigScale();
            GameObject player = Object.Instantiate(Require<GameObject>(VanillaPlayerPrefabPath));
            int unresolved = 0;
            var problems = new List<string>();
            try
            {
                Transform rig = player.transform.Find(VictimRigPath);
                Check(rig != null, $"{VanillaPlayerPrefabPath} has {VictimRigPath}");
                foreach (VictimEntry entry in VictimTable)
                {
                    AnimationClip clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(VictimGeneratedPath(entry.name));
                    if (clip == null)
                    {
                        problems.Add($"{entry.name}: generated clip missing at {VictimGeneratedPath(entry.name)}");
                        continue;
                    }

                    EditorCurveBinding[] bindings = AnimationUtility.GetCurveBindings(clip);
                    var paths = new HashSet<string>();
                    int misses = 0;
                    foreach (EditorCurveBinding binding in bindings)
                    {
                        paths.Add(binding.path);
                        if (binding.path.Split('/').Contains(VictimArmsOnlyName))
                            problems.Add($"{entry.name}: binding path '{binding.path}' is under {VictimArmsOnlyName}");
                        if (AnimationUtility.GetFloatValue(rig.gameObject, binding, out _))
                            continue;
                        misses++;
                        Debug.LogError($"{Tag}{entry.name}: unresolved binding path='{binding.path}' property='{binding.propertyName}' on {VanillaPlayerPrefabPath}/{VictimRigPath}");
                    }

                    unresolved += misses;

                    AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
                    AnimationEvent[] events = AnimationUtility.GetAnimationEvents(clip);
                    if (clip.name != entry.name)
                        problems.Add($"{entry.name}: generated clip is named '{clip.name}'");
                    if (paths.Count != VictimBoneCount)
                        problems.Add($"{entry.name}: {paths.Count} distinct bone paths, expected {VictimBoneCount}");
                    if (settings.loopTime)
                        problems.Add($"{entry.name}: loopTime is on");
                    if (Mathf.Abs(clip.length - entry.duration_s) > 0.5f / entry.fps)
                        problems.Add($"{entry.name}: length {F(clip.length)} s, expected {F(entry.duration_s)} s within half a frame");
                    if (events.Length != 0)
                        problems.Add($"{entry.name}: {events.Length} events, expected none");

                    var positionCurves = new AnimationCurve[3];
                    Vector3 scale = Vector3.zero;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        string component = "xyz"[axis].ToString();
                        positionCurves[axis] = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(VictimRootBone, typeof(Transform), "m_LocalPosition." + component));
                        AnimationCurve scaleCurve = AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(VictimRootBone, typeof(Transform), "m_LocalScale." + component));
                        if (positionCurves[axis] == null || scaleCurve == null)
                        {
                            problems.Add($"{entry.name}: spine is missing m_LocalPosition.{component} or m_LocalScale.{component}");
                            continue;
                        }

                        scale[axis] = scaleCurve.Evaluate(0f);
                    }

                    // Every root sample (frame 0 and the paired event frames, half frames included) must match the
                    // spine translation within 1 mm in the origin frame.
                    var spineSamples = new List<string>();
                    float worstOriginError = 0f;
                    if (positionCurves.All(c => c != null))
                    {
                        foreach (VictimRootSample sample in entry.frame_zero_and_paired_event_root_positions)
                        {
                            var origin = new Vector3(sample.origin_unity_m[0], sample.origin_unity_m[1], sample.origin_unity_m[2]);
                            float time = sample.frame / entry.fps;
                            var position = new Vector3(positionCurves[0].Evaluate(time), positionCurves[1].Evaluate(time), positionCurves[2].Evaluate(time));
                            float originError = Vector3.Distance(position, origin);
                            worstOriginError = Mathf.Max(worstOriginError, originError);
                            spineSamples.Add($"f{F(sample.frame)}={F(originError * 1000f)}mm");
                            if (originError > 0.001f)
                                problems.Add($"{entry.name}: spine position at frame {F(sample.frame)} {V(position)} differs from origin_unity_m {V(origin)} by {F(originError * 1000f)} mm");
                        }
                    }

                    float expectedScale = k / entry.origin_scale;
                    float scaleError = Mathf.Max(Mathf.Abs(scale.x - expectedScale), Mathf.Abs(scale.y - expectedScale), Mathf.Abs(scale.z - expectedScale));
                    if (scaleError > 0.001f)
                        problems.Add($"{entry.name}: spine scale at t=0 {V(scale)}, expected k/F={F(expectedScale)}");

                    Log($"Victim {entry.name}: length={F(clip.length)}s (duration_s {F(entry.duration_s)}) fps={F(clip.frameRate)} loop={settings.loopTime} bindings={bindings.Length} paths={paths.Count} unresolved={misses} events={events.Length} spineScale0={F(scale.x)} (k/F={F(expectedScale)})");
                    Log($"Victim {entry.name}: spine origin checked at {spineSamples.Count} samples (gate 1 mm), worst {F(worstOriginError * 1000f)} mm ({string.Join(", ", spineSamples)})");
                }
            }
            finally
            {
                Object.DestroyImmediate(player);
            }

            foreach (string problem in problems)
                Debug.LogError(Tag + problem);
            Check(unresolved == 0 && problems.Count == 0, $"victim clips validate on the vanilla body: {unresolved} unresolved binding(s), {problems.Count} other problem(s)");
            Log($"Victim clip binding validation PASS: {VictimTable.Length} clips, 0 unresolved paths");
        }

        // Fidelity evidence (not part of BuildAll; needs the generated clips from a BuildAll in the same project): for
        // the raw FBX clip and the generated clip, sample the vanilla body with metarig detached at the origin (identity
        // rotation, uniform scale F) and write the baked LOD1 world vertices plus the 43 bone world positions and lossy
        // scales per sample as JSON, with mesh.json beside them.
        [MenuItem("Y4NGZ Tools/Type05/Dump Victim Fidelity Samples")]
        public static void DumpVictimFidelitySamples()
        {
            string outDir = Path.GetFullPath(CommandLineValue(FidelityDirArg) ?? "Type05VictimFidelity");
            Directory.CreateDirectory(outDir);
            float k = ReadVictimRigScale();
            var prefab = Require<GameObject>(VanillaPlayerPrefabPath);
            WriteVictimMeshReference(prefab, Path.Combine(outDir, "mesh.json"));

            int written = 0;
            foreach (VictimEntry entry in VictimTable)
            {
                var frames = new SortedSet<float>();
                for (int frame = 0; frame < entry.frames; frame++)
                    frames.Add(frame);
                foreach (VictimRootSample sample in entry.frame_zero_and_paired_event_root_positions)
                    frames.Add(sample.frame);

                foreach ((string variant, AnimationClip clip) in new[]
                {
                    ("raw", LoadClipAt(VictimSourcePath(entry.name), entry.name)),
                    ("generated", AssetDatabase.LoadAssetAtPath<AnimationClip>(VictimGeneratedPath(entry.name))),
                })
                {
                    Check(clip != null, $"{entry.name}: {variant} clip exists; run BuildAll first");
                    foreach (float frame in frames)
                    {
                        string file = Path.Combine(outDir, $"{entry.name}_{variant}_f{frame.ToString("000.0", CultureInfo.InvariantCulture)}.json");
                        File.WriteAllText(file, SampleVictimPose(prefab, clip, entry, variant, frame, k));
                        written++;
                    }
                }

                Log($"Victim fidelity {entry.name}: frames {string.Join(", ", frames.Select(f => f.ToString("0.#", CultureInfo.InvariantCulture)))} (raw + generated)");
            }

            Log($"Victim fidelity samples written: {written} files to {outDir} (k={K(k)})");
        }

        private static string SampleVictimPose(GameObject prefab, AnimationClip clip, VictimEntry entry, string variant, float frame, float k)
        {
            GameObject player = Object.Instantiate(prefab);
            Transform rig = player.transform.Find(VictimRigPath);
            var baked = new Mesh();
            try
            {
                SkinnedMeshRenderer skin = player.transform.Find(VictimSkinPath)?.GetComponent<SkinnedMeshRenderer>();
                Check(rig != null && skin != null, $"{VanillaPlayerPrefabPath} has {VictimRigPath} and the {VictimSkinPath} SkinnedMeshRenderer");
                rig.SetParent(null, false);
                rig.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                rig.localScale = Vector3.one * entry.origin_scale;
                float time = frame / entry.fps;
                clip.SampleAnimation(rig.gameObject, time);
                skin.BakeMesh(baked, true);
                Matrix4x4 toWorld = skin.transform.localToWorldMatrix;

                var json = new StringBuilder(1 << 20);
                json.Append("{\"clip\":\"").Append(entry.name).Append("\",\"variant\":\"").Append(variant)
                    .Append("\",\"frame\":").Append(JsonFloat(frame)).Append(",\"time\":").Append(JsonFloat(time))
                    .Append(",\"origin_scale\":").Append(JsonFloat(entry.origin_scale)).Append(",\"k\":").Append(JsonFloat(k))
                    .Append(",\"clip_asset\":\"").Append(AssetDatabase.GetAssetPath(clip)).Append("\",\"bones\":[");
                Transform[] bones = skin.bones;
                for (int i = 0; i < bones.Length; i++)
                {
                    Transform bone = bones[i];
                    json.Append(i == 0 ? "" : ",").Append("{\"name\":\"").Append(bone.name)
                        .Append("\",\"path\":\"").Append(AnimationUtility.CalculateTransformPath(bone, rig))
                        .Append("\",\"position\":").Append(JsonVector(bone.position))
                        .Append(",\"lossy_scale\":").Append(JsonVector(bone.lossyScale)).Append('}');
                }

                json.Append("],\"vertices\":[");
                Vector3[] vertices = baked.vertices;
                for (int i = 0; i < vertices.Length; i++)
                    json.Append(i == 0 ? "" : ",").Append(JsonVector(toWorld.MultiplyPoint3x4(vertices[i])));
                json.Append("]}");
                return json.ToString();
            }
            finally
            {
                Object.DestroyImmediate(baked);
                if (rig != null)
                    Object.DestroyImmediate(rig.gameObject);
                Object.DestroyImmediate(player);
            }
        }

        private static void WriteVictimMeshReference(GameObject prefab, string file)
        {
            SkinnedMeshRenderer skin = prefab.transform.Find(VictimSkinPath)?.GetComponent<SkinnedMeshRenderer>();
            Transform rig = prefab.transform.Find(VictimRigPath);
            Check(skin != null && skin.sharedMesh != null && rig != null, $"{VanillaPlayerPrefabPath} has the {VictimSkinPath} SkinnedMeshRenderer mesh");
            Mesh mesh = skin.sharedMesh;
            var json = new StringBuilder(1 << 18);
            json.Append("{\"mesh\":\"").Append(mesh.name).Append("\",\"vertex_count\":").Append(mesh.vertexCount)
                .Append(",\"bones\":[").Append(string.Join(",", skin.bones.Select(b => "\"" + AnimationUtility.CalculateTransformPath(b, rig) + "\"")))
                .Append("],\"triangles\":[").Append(string.Join(",", mesh.triangles)).Append("]}");
            File.WriteAllText(file, json.ToString());
        }

        private static string JsonFloat(float value) => value.ToString("G9", CultureInfo.InvariantCulture);

        private static string JsonVector(Vector3 v) => "[" + JsonFloat(v.x) + "," + JsonFloat(v.y) + "," + JsonFloat(v.z) + "]";

        // ---- bundle ----------------------------------------------------------------------------------------

        private static string[] BundleAssets() =>
            new[] { PrefabPath, DormantPrefabPath, ControllerPath }
                .Concat(Clips.Select(c => ClipPath(c.name)))
                .Concat(AudioFiles())
                .Concat(VideoNames.Select(VideoPath))
                .Concat(TableNames.Select(TablePath))
                .Concat(StagedFiles(BloodDir, BloodSheetPattern))
                .Concat(PrintFramePaths())
                .Concat(new[] { PrintMaterialPath, DropMaterialPath, ScanBeamPrefabPath, ScanFlarePrefabPath })
                .Concat(PropModels.Select(PropPrefabPath))
                .Concat(VictimNames.Select(VictimGeneratedPath))
                .ToArray();

        private static void BuildBundle(string outputDir)
        {
            Directory.CreateDirectory(outputDir);
            string[] assets = BundleAssets();
            Check(assets.Length == 3 + ExpectedClips + ExpectedVictimClips + ExpectedAudio + VideoNames.Length + TableNames.Length + ExpectedBlood + ExpectedPrintFrames + 4 + PropModels.Length && assets.Distinct().Count() == assets.Length,
                "bundle roots are distinct and counted");
            var build = new AssetBundleBuild { assetBundleName = BundleName, assetNames = assets };
            AssetBundleManifest manifest = BuildPipeline.BuildAssetBundles(outputDir, new[] { build },
                BuildAssetBundleOptions.ChunkBasedCompression | BuildAssetBundleOptions.StrictMode | BuildAssetBundleOptions.ForceRebuildAssetBundle,
                BuildTarget.StandaloneWindows64);
            Check(manifest != null, "BuildPipeline.BuildAssetBundles returned a manifest");
            Check(manifest.GetAllDependencies(BundleName).Length == 0, BundleName + " depends on no other bundle");
            string path = Path.Combine(outputDir, BundleName);
            Check(File.Exists(path), "bundle written to " + path);
            Log($"BuildBundle PASS {path} bytes={new FileInfo(path).Length} assets={assets.Length}");
        }

        // ---- renders ---------------------------------------------------------------------------------------

        private const int RenderSize = 900;
        private const float RenderMargin = 1.06f;
        private const float RenderBackground = 0.4745f;
        private const float RenderSky = 1f;
        private const float RenderKeyLux = 27f;
        private const float RenderRimLux = 10.8f;
        private const float RenderExposureEv = 3f;
        private const float RenderMinMean = 0.02f;
        private const float RenderMinVisible = 0.05f;
        private static readonly Vector3 RenderKeyDirection = new Vector3(-0.469846f, -0.573576f, -0.671010f).normalized;
        private static readonly Vector3 RenderRimDirection = new Vector3(0.383022f, -0.642788f, 0.663414f).normalized;

        // Two orthographic HDRP renders of the enemy prefab in its idle pose with fixed values: a solid grey background
        // (the sRGB value HDRP takes for backgroundColorHDR), a uniform sky for ambient, a 27 lux key and a 10.8 lux rim
        // (3.0 : 1.2) and fixed exposure with no tonemapping, then the three blood renders (RenderBlood) in the same setup.
        // The values are logged; the check is that each frame is written, is not black and shows its subject.
        private static void RenderViews(string directory)
        {
            Directory.CreateDirectory(directory);
            GameObject prefab = Require<GameObject>(PrefabPath);
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var temporary = new List<Object>();
            var scratch = new Mesh();
            RenderTexture target = null;
            Camera camera = null;
            try
            {
                target = new RenderTexture(RenderSize, RenderSize, 24, RenderTextureFormat.ARGB32);
                target.Create();
                var pixels = new Texture2D(RenderSize, RenderSize, TextureFormat.RGB24, false);
                temporary.Add(pixels);
                var cameraObject = new GameObject("Type05RenderCamera");
                temporary.Add(cameraObject);
                camera = cameraObject.AddComponent<Camera>();
                camera.orthographic = true;
                camera.nearClipPlane = 0.3f;
                camera.farClipPlane = 100f;
                camera.targetTexture = target;
                var data = cameraObject.AddComponent<HDAdditionalCameraData>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.allowHDR = false;
                data.clearColorMode = HDAdditionalCameraData.ClearColorMode.Color;
                data.antialiasing = HDAdditionalCameraData.AntialiasingMode.None;

                var volumeObject = new GameObject("Type05RenderVolume");
                temporary.Add(volumeObject);
                var volume = volumeObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 1000;
                VolumeProfile profile = volume.profile;
                temporary.Add(profile);
                var exposure = profile.Add<Exposure>(true);
                exposure.mode.Override(ExposureMode.Fixed);
                exposure.fixedExposure.Override(RenderExposureEv);
                profile.Add<Tonemapping>(true).mode.Override(TonemappingMode.None);
                profile.Add<Bloom>(true).intensity.Override(0f);
                profile.Add<Vignette>(true).intensity.Override(0f);
                profile.Add<ScreenSpaceAmbientOcclusion>(true).intensity.Override(0f);
                profile.Add<Fog>(true).enabled.Override(false);
                var environment = profile.Add<VisualEnvironment>(true);
                environment.skyType.Override((int)SkyType.Gradient);
                environment.skyAmbientMode.Override(SkyAmbientMode.Dynamic);
                var sky = profile.Add<GradientSky>(true);

                HDAdditionalLightData key = AddDirectionalLight("Type05RenderKey", RenderKeyDirection, temporary);
                HDAdditionalLightData rim = AddDirectionalLight("Type05RenderRim", RenderRimDirection, temporary);

                data.backgroundColorHDR = new Color(RenderBackground, RenderBackground, RenderBackground, 1f);
                var skyColor = new Color(RenderSky, RenderSky, RenderSky, 1f);
                sky.top.Override(skyColor);
                sky.middle.Override(skyColor);
                sky.bottom.Override(skyColor);
                key.intensity = RenderKeyLux;
                rim.intensity = RenderRimLux;

                // An empty frame gives the background pixel the model is told apart from.
                Color32 backgroundPixel = Capture(camera, pixels)[0];
                Log($"RENDER_SETUP exposureEv={F(RenderExposureEv)} tonemapping=None backgroundHdr={F(RenderBackground)} backgroundPixel=({backgroundPixel.r}, {backgroundPixel.g}, {backgroundPixel.b}) sky={F(RenderSky)} keyLux={F(RenderKeyLux)} rimLux={F(RenderRimLux)}");

                // The enemy's visuals at the origin in the pose the prefab saved.
                GameObject body = Object.Instantiate(prefab.transform.Find("VisualRoot").gameObject);
                temporary.Add(body);
                body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                foreach (Animator animator in body.GetComponentsInChildren<Animator>(true))
                    animator.enabled = false;
                var skin = One(body.transform, "Type05Mesh").GetComponent<SkinnedMeshRenderer>();
                Renderer plate = One(body.transform, "Type05Plate").GetComponent<Renderer>();
                Check(skin != null && skin.sharedMesh != null, "Type05Mesh is a SkinnedMeshRenderer with a mesh");
                Vector3[] meshWorld = WorldVertices(skin, scratch);
                Vector3[] all = meshWorld.Concat(WorldVertices(plate, scratch)).ToArray();

                float low = all.Min(p => p.y);
                float high = all.Max(p => p.y);
                Vector3[] upper = all.Where(p => p.y > low + 0.45f * (high - low)).ToArray();
                RenderView(camera, pixels, backgroundPixel, Path.Combine(directory, "type05_upper_front_3q.png"), upper,
                    new Vector3(0.582086f, -0.242536f, -0.776114f), new Vector3(0.145521f, 0.970143f, -0.194029f));

                BoneWeight[] weights = skin.sharedMesh.boneWeights;
                Transform[] bones = skin.bones;
                Check(weights.Length == meshWorld.Length, $"one bone weight per Type05Mesh vertex ({weights.Length} against {meshWorld.Length})");
                var shoulder = new List<Vector3>();
                for (int i = 0; i < weights.Length; i++)
                {
                    if (bones[weights[i].boneIndex0].name == "bone_arm_upper_l")
                        shoulder.Add(meshWorld[i]);
                }

                Check(shoulder.Count > 0, "some Type05Mesh vertex is weighted mostly to bone_arm_upper_l");
                float median = shoulder.Select(p => p.y).OrderBy(y => y).ElementAt(shoulder.Count / 2);
                RenderView(camera, pixels, backgroundPixel, Path.Combine(directory, "type05_shoulder_l_front.png"),
                    shoulder.Where(p => p.y >= median).ToArray(), new Vector3(0f, 0f, -1f), Vector3.up);

                body.SetActive(false);
                RenderBlood(camera, data, sky, key, rim, pixels, directory, temporary);
                RenderScanVfx(camera, data, sky, key, rim, pixels, body, directory, temporary);
            }
            finally
            {
                if (camera != null)
                    camera.targetTexture = null;
                RenderTexture.active = null;
                foreach (Object obj in temporary)
                {
                    if (obj != null)
                        Object.DestroyImmediate(obj);
                }

                Object.DestroyImmediate(scratch);
                if (target != null)
                    Object.DestroyImmediate(target);
            }
        }

        private const float BloodEyeHeight = 1.7f;
        private const float BloodPrintFloor = 0.5f;
        private const float BloodMinChanged = 0.001f;
        private static readonly float[] BloodPrintDistances = { 1.5f, 3f, 6f, 12f };
        // The dark render's one spot light hangs this high over the gap between the two nearest prints and points down; its
        // cone (BloodSpotAngle wide, full strength over its inner 60%) reaches neither far print.
        private const float BloodSpotHeight = 3f;
        private const float BloodSpotAngle = 50f;
        private static readonly Vector3 BloodSpotPosition = new Vector3(0f, BloodSpotHeight, 2.25f);

        // In perspective with a 0.05 m near plane: type05_blood_print.png, one print of each frame at full strength on a
        // 50% grey HDRP/Lit floor, lifted PrintLift as the pool lifts it, seen from a standing eye at 1.5 to 12 m, where
        // the floor and the print would z-fight; type05_blood_print_dark.png, the same with the sky, background, key and
        // rim black and one spot light on the two nearest prints, so the far two show whether a print glows in the dark;
        // type05_blood_drop.png, a column of drops as billboards of their true size seen from 0.25 m in the first light.
        // Each is checked against the same frame without the prints or the drops.
        private static void RenderBlood(Camera camera, HDAdditionalCameraData data, GradientSky sky, HDAdditionalLightData key, HDAdditionalLightData rim,
            Texture2D pixels, string directory, List<Object> temporary)
        {
            camera.orthographic = false;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 400f;

            var floorMaterial = new Material(Shader.Find("HDRP/Lit")) { name = "Type05RenderFloor" };
            temporary.Add(floorMaterial);
            floorMaterial.SetColor("_BaseColor", new Color(BloodPrintFloor, BloodPrintFloor, BloodPrintFloor, 1f));
            floorMaterial.SetFloat("_Smoothness", 0.2f);
            HDMaterial.ValidateMaterial(floorMaterial);
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            temporary.Add(floor);
            floor.transform.localScale = new Vector3(4f, 1f, 4f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMaterial;

            float half = PrintWidth * 0.5f;
            var quad = new Mesh { name = "Type05RenderPrint" };
            temporary.Add(quad);
            quad.vertices = new[] { new Vector3(-half, 0f, -half), new Vector3(half, 0f, -half), new Vector3(half, 0f, half), new Vector3(-half, 0f, half) };
            quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            quad.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            quad.triangles = new[] { 0, 3, 2, 0, 2, 1 };
            quad.RecalculateBounds();
            var printMaterial = Require<Material>(PrintMaterialPath);
            string[] frames = PrintFramePaths();
            var prints = new List<Renderer>();
            for (int i = 0; i < BloodPrintDistances.Length; i++)
            {
                var print = new GameObject("Type05RenderPrint_" + i);
                temporary.Add(print);
                print.transform.SetPositionAndRotation(new Vector3(0f, PrintLift, BloodPrintDistances[i]), Quaternion.Euler(0f, 20f * i, 0f));
                print.AddComponent<MeshFilter>().sharedMesh = quad;
                var renderer = print.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = printMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                var block = new MaterialPropertyBlock();
                block.SetTexture("_BaseColorMap", Require<Texture2D>(frames[i % frames.Length]));
                block.SetColor("_BaseColor", Color.white);
                renderer.SetPropertyBlock(block);
                prints.Add(renderer);
            }

            camera.fieldOfView = 60f;
            var eye = new Vector3(0f, BloodEyeHeight, 0f);
            RenderBloodShot(camera, pixels, Path.Combine(directory, "type05_blood_print.png"), eye, new Vector3(0f, 0f, 4f), prints);

            floor.SetActive(false);
            prints.ForEach(p => p.gameObject.SetActive(false));

            var dropObject = new GameObject("Type05RenderDrops");
            temporary.Add(dropObject);
            var system = dropObject.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ParticleSystem.MainModule main = system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 8;
            main.gravityModifier = 0f;
            ParticleSystem.EmissionModule emission = system.emission;
            emission.enabled = false;
            var dropRenderer = dropObject.GetComponent<ParticleSystemRenderer>();
            dropRenderer.renderMode = ParticleSystemRenderMode.Billboard;
            dropRenderer.sharedMaterial = Require<Material>(DropMaterialPath);
            dropRenderer.shadowCastingMode = ShadowCastingMode.Off;
            dropRenderer.receiveShadows = false;
            // Outside play mode nothing updates the system, so the drops are written into its buffer after a zero-time
            // simulation has set it up.
            const int drops = 4;
            var particles = new ParticleSystem.Particle[drops];
            for (int i = 0; i < drops; i++)
            {
                particles[i].position = new Vector3(0f, 1f + 0.025f * i, 0f);
                particles[i].velocity = Vector3.zero;
                particles[i].startSize = DropSize;
                particles[i].startColor = DropColor;
                particles[i].startLifetime = 1000f;
                particles[i].remainingLifetime = 1000f;
            }

            system.Simulate(0f, true, true);
            system.SetParticles(particles, drops);
            system.Pause();
            Check(system.particleCount == drops, $"the drop render holds {drops} drops (found {system.particleCount})");
            camera.fieldOfView = 25f;
            RenderBloodShot(camera, pixels, Path.Combine(directory, "type05_blood_drop.png"), new Vector3(0f, 1.0375f, -0.25f), new Vector3(0f, 1.0375f, 0f), new List<Renderer> { dropRenderer });

            dropObject.SetActive(false);
            floor.SetActive(true);
            prints.ForEach(p => p.gameObject.SetActive(true));
            data.backgroundColorHDR = Color.black;
            sky.top.Override(Color.black);
            sky.middle.Override(Color.black);
            sky.bottom.Override(Color.black);
            key.gameObject.SetActive(false);
            rim.gameObject.SetActive(false);
            var spotObject = new GameObject("Type05RenderSpot");
            temporary.Add(spotObject);
            spotObject.transform.SetPositionAndRotation(BloodSpotPosition, Quaternion.LookRotation(Vector3.down, Vector3.forward));
            var spot = spotObject.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = Color.white;
            spot.shadows = LightShadows.None;
            spot.range = 10f;
            var spotData = spotObject.AddComponent<HDAdditionalLightData>();
            spotData.SetSpotAngle(BloodSpotAngle, 60f);
            spotData.SetSpotLightLuxAt(RenderKeyLux, BloodSpotHeight);
            Log($"RENDER_DARK sky=0 background=0 key=off rim=off spotPos={V(BloodSpotPosition)} spotAngle={F(BloodSpotAngle)} spotLux={F(RenderKeyLux)}@{F(BloodSpotHeight)}m");
            camera.fieldOfView = 60f;
            RenderBloodShot(camera, pixels, Path.Combine(directory, "type05_blood_print_dark.png"), eye, new Vector3(0f, 0f, 4f), prints);
        }

        // Renders the frame without the subjects, then with them, and writes the second; enough pixels must differ.
        private static void RenderBloodShot(Camera camera, Texture2D pixels, string path, Vector3 position, Vector3 target, List<Renderer> subjects)
        {
            camera.transform.SetPositionAndRotation(position, Quaternion.LookRotation(target - position));
            subjects.ForEach(r => r.enabled = false);
            Color32[] without = Capture(camera, pixels);
            subjects.ForEach(r => r.enabled = true);
            Color32[] frame = Capture(camera, pixels);
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            int changed = 0;
            for (int i = 0; i < frame.Length; i++)
            {
                if (Mathf.Abs(frame[i].r - without[i].r) + Mathf.Abs(frame[i].g - without[i].g) + Mathf.Abs(frame[i].b - without[i].b) > 12)
                    changed++;
            }

            float fraction = changed / (float)frame.Length;
            Log($"RENDER {Path.GetFileName(path)} size={RenderSize}x{RenderSize} fov={F(camera.fieldOfView)} near={F(camera.nearClipPlane)} camPos={V(position)} target={V(target)} changed={F(fraction)}");
            Check(File.Exists(path) && fraction >= BloodMinChanged, $"{Path.GetFileName(path)} is written and shows its subject ({F(fraction)} of the pixels change)");
        }

        // Renders Type-05 in a dark scene projecting the custom HDRP additive scan beam + flare + emitter point light
        // from its scanner attachment so the custom shaders are visually verified during the bundle build.
        private static void RenderScanVfx(Camera camera, HDAdditionalCameraData data, GradientSky sky, HDAdditionalLightData key, HDAdditionalLightData rim,
            Texture2D pixels, GameObject body, string directory, List<Object> temporary)
        {
            body.SetActive(true);
            data.backgroundColorHDR = new Color(0.015f, 0.015f, 0.02f, 1f);
            Color darkSky = new Color(0.05f, 0.05f, 0.06f, 1f);
            sky.top.Override(darkSky);
            sky.middle.Override(darkSky);
            sky.bottom.Override(darkSky);
            key.gameObject.SetActive(true);
            key.intensity = 2.5f;
            rim.gameObject.SetActive(true);
            rim.intensity = 4.0f;

            Transform scanner = One(body.transform, "scanner");
            Vector3 origin = scanner.position;
            Vector3 aimPoint = origin + new Vector3(0f, -0.35f, 4.5f);
            Quaternion beamRot = Quaternion.LookRotation(aimPoint - origin, Vector3.up);

            GameObject beam = Object.Instantiate(Require<GameObject>(ScanBeamPrefabPath));
            temporary.Add(beam);
            beam.transform.SetPositionAndRotation(origin, beamRot);
            float length = 4.5f;
            float halfSpan = length * Mathf.Tan(45f * Mathf.Deg2Rad);
            beam.transform.localScale = new Vector3(halfSpan, halfSpan, length);

            Vector3 camPos = origin + new Vector3(2.4f, 0.35f, 2.8f);
            Vector3 camTarget = origin + new Vector3(0f, -0.15f, 1.4f);

            GameObject flare = Object.Instantiate(Require<GameObject>(ScanFlarePrefabPath));
            temporary.Add(flare);
            flare.transform.position = origin + (aimPoint - origin).normalized * 0.04f;
            flare.transform.rotation = Quaternion.LookRotation(camPos - flare.transform.position, Vector3.up);
            flare.transform.localScale = Vector3.one * 0.36f;

            var emitter = new GameObject("Type05ScanEmitterPreview");
            temporary.Add(emitter);
            emitter.transform.position = origin + (aimPoint - origin).normalized * 0.08f;
            var emitterLight = emitter.AddComponent<Light>();
            emitterLight.type = LightType.Point;
            emitterLight.color = new Color32(255, 0, 91, 255);
            emitterLight.shadows = LightShadows.None;
            var emitterData = emitter.AddComponent<HDAdditionalLightData>();
            emitterData.SetColor(emitterLight.color);
            emitterData.SetRange(2.2f);
            emitterData.SetIntensity(350f, LightUnit.Lumen);
            emitterData.EnableShadows(false);
            emitterData.volumetricDimmer = 0f;

            var subjects = new List<Renderer>
            {
                beam.GetComponent<Renderer>(),
                flare.GetComponent<Renderer>(),
            };
            camera.orthographic = false;
            camera.fieldOfView = 55f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 100f;
            RenderBloodShot(camera, pixels, Path.Combine(directory, "type05_scan_vfx.png"), camPos, camTarget, subjects);
            body.SetActive(false);
        }

        private static HDAdditionalLightData AddDirectionalLight(string name, Vector3 direction, List<Object> temporary)
        {
            var holder = new GameObject(name);
            temporary.Add(holder);
            var light = holder.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = Color.white;
            light.shadows = LightShadows.None;
            holder.transform.rotation = Quaternion.LookRotation(direction);
            return holder.AddComponent<HDAdditionalLightData>();
        }

        // Frames the points as contact_sheet.py does: the camera looks along direction, centred on the points' box in
        // camera space, orthographic size from the larger of the two extents plus the margin.
        private static void RenderView(Camera camera, Texture2D pixels, Color32 backgroundPixel, string path, Vector3[] points, Vector3 direction, Vector3 up)
        {
            Check(points.Length > 0, "points to frame for " + Path.GetFileName(path));
            direction.Normalize();
            Quaternion rotation = Quaternion.LookRotation(direction, up);
            Quaternion inverse = Quaternion.Inverse(rotation);
            Vector3 lo = Vector3.positiveInfinity;
            Vector3 hi = Vector3.negativeInfinity;
            foreach (Vector3 point in points)
            {
                Vector3 local = inverse * point;
                lo = Vector3.Min(lo, local);
                hi = Vector3.Max(hi, local);
            }

            Vector3 centre = rotation * ((lo + hi) * 0.5f);
            float size = Mathf.Max(hi.x - lo.x, hi.y - lo.y) * RenderMargin / 2f;
            Vector3 position = centre - 20f * direction;
            camera.orthographicSize = size;
            camera.transform.SetPositionAndRotation(position, rotation);

            Color32[] frame = Capture(camera, pixels);
            File.WriteAllBytes(path, pixels.EncodeToPNG());
            float r = 0f, g = 0f, b = 0f;
            int visible = 0;
            foreach (Color32 c in frame)
            {
                r += Mathf.GammaToLinearSpace(c.r / 255f);
                g += Mathf.GammaToLinearSpace(c.g / 255f);
                b += Mathf.GammaToLinearSpace(c.b / 255f);
                if (Mathf.Abs(c.r - backgroundPixel.r) + Mathf.Abs(c.g - backgroundPixel.g) + Mathf.Abs(c.b - backgroundPixel.b) > 12)
                    visible++;
            }

            float n = frame.Length;
            float mean = (r + g + b) / (3f * n);
            float visibleFraction = visible / n;
            Log($"RENDER {Path.GetFileName(path)} size={RenderSize}x{RenderSize} ortho={F(size)} camPos={V(position)} mean=({F(r / n)}, {F(g / n)}, {F(b / n)}) visible={F(visibleFraction)} points={points.Length}");
            Check(File.Exists(path) && mean >= RenderMinMean && visibleFraction >= RenderMinVisible, $"{Path.GetFileName(path)} is written, not black, and shows the model (mean {F(mean)}, visible {F(visibleFraction)})");
        }

        private static Color32[] Capture(Camera camera, Texture2D pixels)
        {
            for (int warm = 0; warm < 4; warm++)
                camera.Render();
            Check(RenderPipelineManager.currentPipeline is HDRenderPipeline, "the camera executed HDRP");
            RenderTexture previous = RenderTexture.active;
            try
            {
                RenderTexture.active = camera.targetTexture;
                pixels.ReadPixels(new Rect(0, 0, RenderSize, RenderSize), 0, 0);
                pixels.Apply(false);
            }
            finally
            {
                RenderTexture.active = previous;
            }

            return pixels.GetPixels32();
        }

        // ---- bundle validation -----------------------------------------------------------------------------

        private static void ValidateBundle(string path)
        {
            string full = Path.GetFullPath(path);
            AssetBundle bundle = AssetBundle.LoadFromFile(full);
            Check(bundle != null, "AssetBundle.LoadFromFile " + full);
            GameObject modelCopy = null;
            try
            {
                string[] names = bundle.GetAllAssetNames().OrderBy(n => n, StringComparer.Ordinal).ToArray();
                string[] expected = BundleAssets().Select(a => a.ToLowerInvariant()).OrderBy(n => n, StringComparer.Ordinal).ToArray();
                Check(names.SequenceEqual(expected), $"bundle lists exactly the {expected.Length} build roots (found {names.Length})");

                GameObject enemy = Load<GameObject>(bundle, PrefabPath);
                CheckEnemy(enemy);
                GameObject dormant = Load<GameObject>(bundle, DormantPrefabPath);
                CheckMaterials(enemy, "Type05");
                CheckMaterials(dormant, "Type05DormantBody");
                CheckDormant(dormant);

                // The Animator is exercised on a copy of the model alone: instantiating the prefab would enable its NavMeshAgent off the NavMesh.
                modelCopy = Object.Instantiate(enemy.transform.Find("VisualRoot/Model").gameObject);
                CheckRuntimeController(modelCopy);
                CheckBundleClips(bundle);
                CheckBundleVictimClips(bundle);
                CheckInventory(bundle);
                Log($"BUNDLE size={new FileInfo(full).Length}");
            }
            finally
            {
                if (modelCopy != null)
                    Object.DestroyImmediate(modelCopy);
                bundle.Unload(false);
            }
        }

        private static void Part(string name, bool condition, string detail)
        {
            Check(condition, $"PART {name}: {detail}");
            Log($"PART {name} ok {detail}");
        }

        private static void CheckEnemy(GameObject prefab)
        {
            Transform root = prefab.transform;
            Part("root", prefab.name == "Type05" && prefab.CompareTag("Enemy") && prefab.layer == EnemiesLayer, "Type05, tag Enemy, layer Enemies (19)");
            Component[] all = prefab.GetComponentsInChildren<Component>(true);
            Check(all.All(c => c != null), "no missing script on the enemy prefab");
            Part("NoNetworkTransform", all.All(c => !c.GetType().Name.Contains("NetworkTransform")), "no NetworkTransform on any object");
            Part("NoRigidbodyOrAudioOnRoot", prefab.GetComponent<Rigidbody>() == null && prefab.GetComponentInChildren<AudioSource>(true) == null, "no Rigidbody on the root, no AudioSource anywhere");
            Part("NetworkObject", prefab.GetComponent(FindType("Unity.Netcode.NetworkObject")) != null, "NetworkObject on the root");
            NavMeshAgent agent = prefab.GetComponent<NavMeshAgent>();
            Part("NavMeshAgent", agent != null && Near(agent.radius, AgentRadius) && Near(agent.baseOffset, 0f) && Near(agent.speed, 0f) && Near(agent.angularSpeed, 0f),
                $"radius {F(agent != null ? agent.radius : -1f)} height {F(agent != null ? agent.height : -1f)} speed 0 angularSpeed 0");

            Transform visual = root.Find("VisualRoot");
            Part("VisualRoot", visual != null && visual.childCount == 1 && visual.localPosition == Vector3.zero && Near(visual.localScale, Vector3.one * ModelScale),
                $"direct root child, identity position, scale {F(ModelScale)}");
            Transform model = visual.Find("Model");
            Animator animator = model != null ? model.GetComponent<Animator>() : null;
            Part("Animator", animator != null && animator.runtimeAnimatorController != null && animator.runtimeAnimatorController.name == "Type05"
                && animator.avatar != null && animator.avatar.isValid && !animator.avatar.isHuman && !animator.applyRootMotion && animator.cullingMode == AnimatorCullingMode.AlwaysAnimate,
                "Animator on Model: controller Type05, valid Generic avatar, no root motion, AlwaysAnimate");
            Part("Layers", visual.GetComponentsInChildren<Transform>(true).All(t => t.gameObject.layer == EnemiesLayer), "VisualRoot hierarchy on Enemies (19)");

            foreach (string name in RequiredNames)
                Part("name:" + name, One(model, name) != null, "exactly one under Model: " + AnimationUtility.CalculateTransformPath(One(model, name), root));
            Renderer meshRenderer = One(model, "Type05Mesh").GetComponent<Renderer>();
            Renderer plateRenderer = One(model, "Type05Plate").GetComponent<Renderer>();
            Part("Type05Plate", meshRenderer != null && plateRenderer != null && meshRenderer != plateRenderer && plateRenderer.sharedMaterials.Length > 0,
                $"own GameObject with its own renderer ({plateRenderer.GetType().Name}, {plateRenderer.sharedMaterials.Length} materials)");

            Transform head = One(visual, "Head");
            Vector3 facing = root.InverseTransformDirection(head.forward);
            Part("Head", head.parent == One(model, "bone_head") && Vector3.Angle(facing, Vector3.forward) < 1f,
                $"child of bone_head, forward in root space {V(facing)}, at {V(root.InverseTransformPoint(head.position))}");

            Transform scan = root.Find("ScanNode");
            CheckScanNode(scan, root, "ScanNode");

            Transform collision = root.Find("Collision");
            BoxCollider body = collision != null ? collision.GetComponent<BoxCollider>() : null;
            float top = body == null ? -1f : root.InverseTransformPoint(body.transform.TransformPoint(body.center + 0.5f * body.size.y * Vector3.up)).y;
            Part("Collision", collision != null && collision.parent == root && CheckRelay(collision) && Mathf.Abs(top - ExpectedIdleHeight * ModelScale) <= HeightTolerance * ModelScale,
                $"direct root child, layer {EnemiesLayer}, trigger, kinematic Rigidbody, relay unbound, box size {V(body.size)}, top in root space {F(top)}");

            Transform chest = One(root, "ChestHitbox");
            BoxCollider chestBox = chest.GetComponent<BoxCollider>();
            Part("ChestHitbox", chest.parent == One(model, "Socket_Cell_Armour") && CheckRelay(chest),
                $"child of Socket_Cell_Armour, trigger box size {V(chestBox.size)} local, {V(Vector3.Scale(chestBox.size, chest.lossyScale))} world, relay unbound");
        }

        private static bool CheckRelay(Transform owner)
        {
            if (owner == null)
                return false;
            BoxCollider box = owner.GetComponent<BoxCollider>();
            Rigidbody body = owner.GetComponent<Rigidbody>();
            EnemyAICollisionDetect detect = owner.GetComponent<EnemyAICollisionDetect>();
            return owner.CompareTag("Enemy") && owner.gameObject.layer == EnemiesLayer && box != null && box.isTrigger && body != null && body.isKinematic && !body.useGravity
                && detect != null && detect.mainScript == null && detect.canCollideWithEnemies && detect.alwaysAllowHitting && !detect.onlyCollideWhenGrounded;
        }

        private static void CheckScanNode(Transform scan, Transform root, string name)
        {
            Check(scan != null, name + " exists");
            BoxCollider box = scan.GetComponent<BoxCollider>();
            ScanNodeProperties properties = scan.GetComponent<ScanNodeProperties>();
            Rigidbody body = scan.GetComponent<Rigidbody>();
            Part(name, scan.parent == root && scan.gameObject.layer == ScanNodeLayer && scan.CompareTag("DoNotSet") && box != null && box.isTrigger && Near(box.size, Vector3.one * ModelScale)
                && body != null && body.isKinematic && !body.useGravity && properties != null && properties.headerText == "Type-05" && string.IsNullOrEmpty(properties.subText)
                && properties.maxRange == 18 && properties.minRange == 1 && properties.requiresLineOfSight && properties.nodeType == 1 && properties.creatureScanID == -1,
                $"direct root child, layer 22, DoNotSet, trigger box, kinematic Rigidbody, header Type-05, range 1-18, at {V(scan.localPosition)}");
        }

        private static void CheckDormant(GameObject prefab)
        {
            Transform root = prefab.transform;
            Check(prefab.name == "Type05DormantBody" && prefab.layer == EnemiesLayer, "dormant root Type05DormantBody on layer 19");
            foreach (Transform t in prefab.GetComponentsInChildren<Transform>(true))
            {
                Component[] components = t.GetComponents<Component>();
                Check(components.All(c => c != null), "no missing script on " + t.name);
                string path = t == root ? root.name : root.name + "/" + AnimationUtility.CalculateTransformPath(t, root);
                Log($"DORMANT {path} components={string.Join(",", components.Select(c => c.GetType().Name))}");
                Check(components.All(c => !(c is Animator) && !(c is EnemyAI) && !(c is EnemyAICollisionDetect) && !c.GetType().Name.Contains("NetworkTransform")),
                    "dormant " + t.name + " has no Animator, EnemyAI, EnemyAICollisionDetect or NetworkTransform");
            }

            Check(prefab.GetComponent(FindType("Unity.Netcode.NetworkObject")) != null && prefab.GetComponent<Rigidbody>() == null && prefab.GetComponentInChildren<AudioSource>(true) == null,
                "dormant root has a NetworkObject, no Rigidbody, no AudioSource");
            NavMeshObstacle obstacle = prefab.GetComponent<NavMeshObstacle>();
            Check(obstacle != null, "dormant root has a NavMeshObstacle");
            // The obstacle's height getter returns the half extent, so its capsule height is checked through the centre
            // and the Blocker capsule it mirrors.
            Log($"OBSTACLE enabled={obstacle.enabled} shape={obstacle.shape} carving={obstacle.carving} carveOnlyStationary={obstacle.carveOnlyStationary} radius={F(obstacle.radius)} height={F(obstacle.height)} center={V(obstacle.center)}");
            Transform blocker = root.Find("Blocker");
            CapsuleCollider capsule = blocker != null ? blocker.GetComponent<CapsuleCollider>() : null;
            Check(capsule != null && !capsule.isTrigger && capsule.direction == 1 && blocker.gameObject.layer == CollidersLayer && Near(capsule.radius, BlockerRadius)
                && Near(capsule.center, new Vector3(0f, capsule.height / 2f, 0f)), "dormant Blocker: solid Y capsule on Colliders (11)");
            Check(obstacle.enabled && obstacle.shape == NavMeshObstacleShape.Capsule && obstacle.carving && obstacle.carveOnlyStationary
                && Near(obstacle.radius, ObstacleRadius) && Near(obstacle.center, capsule.center), "dormant NavMeshObstacle: capsule, carving, carve only stationary, centred on the Blocker capsule");
            CheckScanNode(root.Find("ScanNode"), root, "DormantScanNode");
            Transform model = root.Find("VisualRoot/Model");
            Check(model != null && model.GetComponent<Animator>() == null, "dormant VisualRoot/Model without an Animator");
            foreach (string name in RequiredNames)
                One(model, name);
            Part("DormantHead", One(root.Find("VisualRoot"), "Head").parent == One(model, "bone_head"), "child of bone_head, height " + F(capsule.height));
        }

        private static void CheckMaterials(GameObject prefab, string where)
        {
            foreach (Renderer renderer in prefab.GetComponentsInChildren<Renderer>(true))
            {
                foreach (Material material in renderer.sharedMaterials.Distinct())
                {
                    Check(material != null, $"{where} {renderer.name} has no empty material slot");
                    Texture normal = material.GetTexture("_NormalMap");
                    Color color = material.GetColor("_BaseColor");
                    Log($"MATERIAL {material.name} shader={material.shader.name} baseColor={color} normal={(normal != null ? normal.name : "none")}");
                    foreach (string property in new[] { "_BaseColorMap", "_NormalMap", "_EmissiveColorMap" })
                    {
                        var texture = material.GetTexture(property) as Texture2D;
                        if (texture == null)
                            continue;
                        Log($"TEXTURE {material.name} {property} {texture.name} {texture.width}x{texture.height} format={texture.format}");
                        if (property != "_NormalMap" && (texture.name.EndsWith("_d", StringComparison.Ordinal) || texture.name.EndsWith("_glow", StringComparison.Ordinal)))
                            Check(texture.format == TextureFormat.BC7, $"{where} {texture.name} is stored as BC7 (found {texture.format})");
                    }
                    if (material.name == HeadSlot)
                    {
                        Texture glow = material.GetTexture("_EmissiveColorMap");
                        Color emissive = material.GetColor("_EmissiveColor");
                        Log($"HEAD_EMISSIVE {where} _EmissiveColor={emissive} _EmissiveColorMap={(glow != null ? glow.name : "none")} _UseEmissiveIntensity={material.GetFloat("_UseEmissiveIntensity")}");
                        Check(glow != null && emissive.maxColorComponent > 0f, $"{where} head material keeps its glow map and its emissive colour");
                    }
                    Check(material.shader.name == "HDRP/Lit" && color == Color.white, $"{where} material {material.name} is HDRP/Lit with a white base colour");
                }
            }
        }

        private static void CheckRuntimeController(GameObject model)
        {
            Animator animator = model.GetComponent<Animator>();
            animator.Rebind();
            animator.Update(0f);
            Check(animator.layerCount == 1 && animator.parameterCount == 0, "bundle controller has one layer and no parameters");
            foreach (ClipEntry entry in Clips)
                Check(animator.HasState(0, Animator.StringToHash("Base Layer." + entry.name)), "bundle state Base Layer." + entry.name);
            Check(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer." + IdleClip), "bundle default state " + IdleClip);
            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips.GroupBy(c => c.name).Select(g => g.First()).ToArray();
            Check(clips.Length == ExpectedClips && clips.All(c => Clips.Any(e => e.name == c.name)), $"bundle controller references the {ExpectedClips} clips");
            Log($"PART States ok {ExpectedClips} states Base Layer.<clip>, default Base Layer.{IdleClip}, controller {animator.runtimeAnimatorController.name}");
        }

        private static void CheckBundleClips(AssetBundle bundle)
        {
            foreach (ClipEntry entry in Clips)
            {
                AnimationClip[] clips = bundle.LoadAssetWithSubAssets<AnimationClip>(ClipPath(entry.name).ToLowerInvariant());
                Check(clips.Length == 1 && clips[0].name == entry.name, $"bundle {ClipPath(entry.name)} holds the clip {entry.name} (found {clips.Length})");
                AnimationClip clip = clips[0];
                Log($"BCLIP {clip.name} {F(clip.length)}");
                Check(Mathf.Abs(clip.length - entry.seconds) <= 1f / entry.fps && clip.isLooping == entry.loop, $"bundle clip {entry.name} length {F(clip.length)} s, loop {clip.isLooping}");
            }
        }

        private static void CheckBundleVictimClips(AssetBundle bundle)
        {
            foreach (VictimEntry entry in VictimTable)
            {
                var clip = Load<AnimationClip>(bundle, VictimGeneratedPath(entry.name));
                Log($"BVICTIM {clip.name} {F(clip.length)}");
                Check(clip.name == entry.name && !clip.legacy && !clip.isLooping && Mathf.Abs(clip.length - entry.duration_s) <= 0.5f / entry.fps,
                    $"bundle victim clip {entry.name}: not legacy, not looping, length {F(clip.length)} s within half a frame of {F(entry.duration_s)} s");
            }
        }

        private static void CheckInventory(AssetBundle bundle)
        {
            Object[] all = bundle.LoadAllAssets();
            foreach (var group in all.GroupBy(o => o.GetType().Name).OrderBy(g => g.Key, StringComparer.Ordinal))
                Log($"INVENTORY {group.Key} {group.Count()}");
            string[] clipNames = all.OfType<AnimationClip>().Select(c => c.name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(clipNames.Length == ExpectedClips + ExpectedVictimClips && clipNames.SequenceEqual(Clips.Select(c => c.name).Concat(VictimNames).OrderBy(n => n, StringComparer.Ordinal)),
                $"bundle holds {ExpectedClips} robot and {ExpectedVictimClips} victim AnimationClips by name");
            Check(all.OfType<AudioClip>().Count() == ExpectedAudio, $"bundle holds {ExpectedAudio} AudioClips");

            VideoClip[] videos = all.OfType<VideoClip>().OrderBy(v => v.name, StringComparer.Ordinal).ToArray();
            Check(videos.Select(v => v.name).SequenceEqual(VideoNames), "bundle holds the two scan videos");
            foreach (VideoClip video in videos)
            {
                Log($"VIDEO {video.name} {video.width} {video.height} {video.frameCount} {F((float)video.frameRate)} {F((float)video.length)}");
                Check(video.width == VideoSize && video.height == VideoSize && video.frameCount == VideoFrames && Math.Abs(video.frameRate - VideoFrameRate) <= VideoFrameRateTolerance,
                    $"bundle video {video.name} is {VideoSize}x{VideoSize}, {VideoFrames} frames");
            }

            TextAsset[] tables = all.OfType<TextAsset>().OrderBy(t => t.name, StringComparer.Ordinal).ToArray();
            Check(tables.Select(t => t.name).OrderBy(n => n, StringComparer.Ordinal).SequenceEqual(TableNames.OrderBy(n => n, StringComparer.Ordinal)), "bundle holds the events and cues tables");
            foreach (TextAsset table in tables)
            {
                Log($"TABLE {table.name} bytes={table.bytes.Length}");
                Check(table.bytes.Length > 2, "bundle table " + table.name + " is not empty");
            }

            string[] blood = StagedFiles(BloodDir, BloodSheetPattern).Select(Path.GetFileNameWithoutExtension).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            string[] foundBlood = all.OfType<Texture2D>().Select(t => t.name).Where(n => n.StartsWith("blood_", StringComparison.Ordinal)).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(blood.Length == ExpectedBlood && foundBlood.SequenceEqual(blood), $"bundle holds the {ExpectedBlood} blood textures by name");

            // Loaded by the paths, in their case, that Type05BloodAssets uses.
            foreach (string path in PrintFramePaths())
            {
                var frame = bundle.LoadAsset<Texture2D>(path);
                Check(frame != null, "bundle Texture2D " + path);
                Log($"BLOOD_PRINT {path} {frame.width}x{frame.height} format={frame.format} mips={frame.mipmapCount} wrap={frame.wrapMode} readable={frame.isReadable}");
                Check(frame.wrapMode == TextureWrapMode.Clamp && frame.mipmapCount > 1 && !frame.isReadable, $"bundle print frame {path} is clamped, mipmapped and not readable");
            }

            CheckBloodMaterials("BLOOD_MATERIAL", bundle.LoadAsset<Material>);
            var mask = bundle.LoadAsset<Material>(DropMaterialPath).GetTexture("_BaseColorMap") as Texture2D;
            Check(mask != null, "the bundle drop material's map is a Texture2D");
            Log($"BLOOD_MASK {mask.name} {mask.width}x{mask.height} format={mask.format} mips={mask.mipmapCount} wrap={mask.wrapMode} readable={mask.isReadable}");
            Check(mask.width == DropMaskSize && mask.height == DropMaskSize && mask.wrapMode == TextureWrapMode.Clamp && mask.mipmapCount > 1 && !mask.isReadable,
                $"bundle drop mask is {DropMaskSize}x{DropMaskSize}, clamped, mipmapped and not readable");

            string[] props = all.OfType<GameObject>().Select(g => g.name).Where(n => PropModels.Contains(n)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Check(props.SequenceEqual(PropModels.OrderBy(n => n, StringComparer.Ordinal)), "bundle holds the four prop prefabs by name");

            CheckScanVfxAsset(bundle, ScanBeamPrefabPath, ScanBeamShaderName);
            CheckScanVfxAsset(bundle, ScanFlarePrefabPath, ScanFlareShaderName);
        }

        private static void CheckScanVfxAsset(AssetBundle bundle, string path, string expectedShader)
        {
            GameObject prefab = Load<GameObject>(bundle, path);
            MeshFilter filter = prefab.GetComponent<MeshFilter>();
            MeshRenderer renderer = prefab.GetComponent<MeshRenderer>();
            Check(filter != null && filter.sharedMesh != null && filter.sharedMesh.vertexCount > 0, $"bundle VFX {path} has a non-empty mesh");
            Check(renderer != null && renderer.sharedMaterial != null && renderer.sharedMaterial.shader != null, $"bundle VFX {path} has a material and shader");
            Check(renderer.sharedMaterial.shader.name == expectedShader && renderer.sharedMaterial.shader.isSupported,
                $"bundle VFX {path} uses supported shader {expectedShader} (found {renderer.sharedMaterial.shader.name}, supported={renderer.sharedMaterial.shader.isSupported})");
            Log($"SCAN_VFX {path} verts={filter.sharedMesh.vertexCount} shader={renderer.sharedMaterial.shader.name}");
        }

        // ---- helpers ---------------------------------------------------------------------------------------

        private static GameObject AddChild(GameObject parent, string name, Vector3 localPosition)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent.transform, false);
            child.transform.localPosition = localPosition;
            return child;
        }

        private static GameObject InstantiateModel(string path, Transform parent, string name)
        {
            var model = (GameObject)PrefabUtility.InstantiatePrefab(Require<GameObject>(path));
            PrefabUtility.UnpackPrefabInstance(model, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            model.transform.SetParent(parent, false);
            model.name = name;
            return model;
        }

        private static void AddKinematicBody(GameObject owner)
        {
            Rigidbody body = owner.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private static void SavePrefab(GameObject root, string path)
        {
            GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path, out bool success);
            Check(success && saved != null, "save " + path);
        }

        private static Component AddComponentByName(GameObject owner, string typeName)
        {
            Type type = FindType(typeName);
            Check(type != null, "type " + typeName);
            Component existing = owner.GetComponent(type);
            return existing != null ? existing : owner.AddComponent(type);
        }

        private static Type FindType(string typeName)
        {
            Type direct = Type.GetType(typeName);
            if (direct != null)
                return direct;
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type found = assembly.GetType(typeName);
                if (found != null)
                    return found;
            }

            Check(false, "type " + typeName);
            return null;
        }

        private static Transform One(Transform under, string name)
        {
            Transform[] matches = under.GetComponentsInChildren<Transform>(true).Where(t => t.name == name).ToArray();
            Check(matches.Length == 1, $"exactly one '{name}' under {under.name} (found {matches.Length})");
            return matches[0];
        }

        private static AnimationClip LoadClip(string name) => LoadClipAt(ClipPath(name), name);

        private static AnimationClip LoadClipAt(string path, string name)
        {
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal)).ToArray();
            Check(clips.Length == 1 && clips[0].name == name, $"one clip named {name} in {path}");
            return clips[0];
        }

        private static T Load<T>(AssetBundle bundle, string path) where T : Object
        {
            T asset = bundle.LoadAsset<T>(path.ToLowerInvariant());
            Check(asset != null, $"bundle {typeof(T).Name} {path}");
            return asset;
        }

        private static T Require<T>(string path) where T : Object
        {
            T asset = AssetDatabase.LoadAssetAtPath<T>(path);
            Check(asset != null, $"{typeof(T).Name} at {path}");
            return asset;
        }

        private static string CommandLineValue(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, name);
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        private static int Layer(string name)
        {
            int layer = LayerMask.NameToLayer(name);
            Check(layer >= 0, "layer " + name + " exists");
            return layer;
        }

        private static void EnsureFolder(string folder)
        {
            if (AssetDatabase.IsValidFolder(folder))
                return;
            string parent = Path.GetDirectoryName(folder).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(folder));
        }

        // The staged files of a folder as asset paths, ordinal-sorted.
        private static string[] StagedFiles(string folder, string pattern) =>
            Directory.GetFiles(ProjectFile(folder), pattern).Select(f => folder + "/" + Path.GetFileName(f)).OrderBy(p => p, StringComparer.Ordinal).ToArray();

        // The staged sounds: the addon's OGG files and the punch's authored WAV files, ordinal-sorted.
        private static string[] AudioFiles() =>
            StagedFiles(AudioDir, "*.ogg").Concat(StagedFiles(AudioDir, "*.wav")).OrderBy(p => p, StringComparer.Ordinal).ToArray();

        private static string ProjectFile(string assetPath) =>
            Path.Combine(Directory.GetParent(Application.dataPath).FullName, assetPath.Replace('/', Path.DirectorySeparatorChar));

        private static string ClipPath(string clip) => ClipDir + "/Type05@" + clip + ".fbx";

        private static string VictimFbxName(string name) => "Type05VictimLC@" + name + ".fbx";

        private static string VictimSourcePath(string name) => VictimDir + "/" + VictimFbxName(name);

        private static string VictimGeneratedPath(string name) => VictimGeneratedDir + "/" + name + ".anim";

        private static string RobotTexturePath(string name) => RobotTextureDir + "/" + name + ".png";

        private static string PropTexturePath(string name) => PropTextureDir + "/" + name + ".png";

        private static string PropModelPath(string name) => PropModelDir + "/" + name + ".fbx";

        private static string PropPrefabPath(string name) => PropPrefabDir + "/" + name + ".prefab";

        private static string VideoPath(string name) => VideoDir + "/" + name + ".webm";

        private static string TablePath(string name) => TableDir + "/" + name + ".json";

        private static string MaterialPath(string name) => MaterialDir + "/" + name + ".mat";

        private static string[] PrintFramePaths() => Enumerable.Range(0, ExpectedPrintFrames).Select(i => PrintFramePrefix + i + ".png").ToArray();

        private static bool Near(float a, float b) => Mathf.Abs(a - b) < 0.0001f;

        private static bool Near(Vector3 a, Vector3 b) => (a - b).magnitude < 0.0001f;

        private static void Check(bool condition, string message)
        {
            if (!condition)
                throw new InvalidOperationException(Tag + "FAILED: " + message);
        }

        private static void Log(string message) => Debug.Log(Tag + message);

        private static string F(float value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private static string K(float value) => value.ToString("0.0000000", CultureInfo.InvariantCulture);

        private static string V(Vector3 value) => $"({F(value.x)}, {F(value.y)}, {F(value.z)})";
    }
}
