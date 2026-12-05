using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZType05
{
    /// <summary>
    /// The blood's assets from the bundle and the coat composites made from them. A composite is a material's base map
    /// with a part's sheet laid over it by the sheet's alpha, drawn once with Graphics.Blit at the base map's own size
    /// and shared, reference-counted, by every coat that shows that base map, part and level. The blit writes colour
    /// only, so a composite keeps its base map's alpha. While any render texture made here lives, a composite that lost
    /// its contents is drawn again about once a second before a frame renders, whichever robots or bodies hold it. A
    /// missing sheet leaves its coat off; missing print or drop assets leave the prints or the drip off.
    /// </summary>
    internal static class Type05BloodAssets
    {
        private const string PrintFramePrefix = "Assets/Y4NGZ/Type05/Source/Blood/mechanical_blood_footprint_";
        private const string PrintMaterialPath = "Assets/Y4NGZ/Type05/Blood/Type05_BloodFootprint.mat";
        private const string DropMaterialPath = "Assets/Y4NGZ/Type05/Blood/Type05_BloodDrop.mat";
        private const string BlitShaderName = "UI/Default";

        // RGB of UnityEngine.Rendering.ColorWriteMask: the overlay passes never write alpha.
        private const float ColorMaskRgb = 14f;

        // The composites are checked for lost contents this often, in unscaled seconds.
        private const float LiveCheckSeconds = 1f;

        private const int PartCount = (int)Type05BloodPart.RightLegInnards;

        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static readonly int ColorMaskId = Shader.PropertyToID("_ColorMask");
        private static readonly int TextureSampleAddId = Shader.PropertyToID("_TextureSampleAdd");
        private static readonly int UnlitColorMapId = Shader.PropertyToID("_UnlitColorMap");
        private static readonly int UnlitColorId = Shader.PropertyToID("_UnlitColor");
        private static readonly int BaseColorMapId = Shader.PropertyToID("_BaseColorMap");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        // Indexed by (part - 1) * MaxLevel + (level - 1); null where the bundle lacks the sheet.
        private static readonly Texture2D[] Sheets = new Texture2D[PartCount * Type05BloodTuning.MaxLevel];
        private static readonly Texture2D[] PrintFrames = new Texture2D[Type05BloodTuning.PrintFrames];
        private static readonly List<Composite> Composites = new List<Composite>(PartCount * Type05BloodTuning.MaxLevel);
        private static readonly System.Action<ScriptableRenderContext, List<Camera>> LiveCheck = CheckLive;

        private static Shader _blitShader;
        private static bool _blitSearched;
        private static Material _blit;
        // Every render texture made here and not yet destroyed: the composites and the coats' fade targets. The live check
        // runs while it is above 0.
        private static int _targets;
        private static float _liveAt;

        private sealed class Composite
        {
            public Texture BaseMap;
            public Type05BloodPart Part;
            public int Level;
            public RenderTexture Target;
            public int References;
        }

        /// <summary>The footprint frames and their material are loaded.</summary>
        internal static bool PrintsReady { get; private set; }

        /// <summary>The drop material is loaded.</summary>
        internal static bool DripReady { get; private set; }

        internal static Material PrintMaterial { get; private set; }

        internal static Material DropMaterial { get; private set; }

        /// <summary>The print material's frame texture property: _UnlitColorMap when it has one, else _BaseColorMap.</summary>
        internal static int PrintMapId { get; private set; } = BaseColorMapId;

        /// <summary>The print material's colour property, paired with PrintMapId.</summary>
        internal static int PrintColorId { get; private set; } = BaseColorId;

        /// <summary>The print material's own colour; a print takes its RGB.</summary>
        internal static Color PrintTint { get; private set; } = Color.white;

        /// <summary>The shared composites alive.</summary>
        internal static int CompositeCount => Composites.Count;

        internal static void Load(AssetBundle bundle)
        {
            StringBuilder missing = new StringBuilder();
            int missingSheets = 0;
            for (int part = 1; part <= PartCount; part++)
            {
                for (int level = 1; level <= Type05BloodTuning.MaxLevel; level++)
                {
                    string path = Type05BloodRules.SheetPath((Type05BloodPart)part, level);
                    Texture2D sheet = bundle.LoadAsset<Texture2D>(path);
                    Sheets[SheetIndex((Type05BloodPart)part, level)] = sheet;
                    if (sheet == null)
                        missing.Append(missingSheets++ == 0 ? string.Empty : ", ").Append(path);
                }
            }

            if (missingSheets > 0)
                Plugin.Log.LogWarning($"[Type05] blood coat: {missingSheets} of {Sheets.Length} sheets missing from the bundle, those coats stay off: {missing}");

            missing.Clear();
            for (int frame = 0; frame < PrintFrames.Length; frame++)
            {
                string path = PrintFramePrefix + frame + ".png";
                PrintFrames[frame] = bundle.LoadAsset<Texture2D>(path);
                if (PrintFrames[frame] == null)
                    missing.Append(missing.Length == 0 ? string.Empty : ", ").Append(path);
            }

            PrintMaterial = bundle.LoadAsset<Material>(PrintMaterialPath);
            if (PrintMaterial == null)
                missing.Append(missing.Length == 0 ? string.Empty : ", ").Append(PrintMaterialPath);
            PrintsReady = missing.Length == 0;
            if (PrintsReady)
            {
                bool unlit = PrintMaterial.HasProperty(UnlitColorMapId);
                PrintMapId = unlit ? UnlitColorMapId : BaseColorMapId;
                PrintColorId = unlit ? UnlitColorId : BaseColorId;
                if (PrintMaterial.HasProperty(PrintColorId))
                    PrintTint = PrintMaterial.GetColor(PrintColorId);
            }
            else
            {
                Plugin.Log.LogInfo($"[Type05] blood prints off: {missing}");
            }

            DropMaterial = bundle.LoadAsset<Material>(DropMaterialPath);
            DripReady = DropMaterial != null;
            if (!DripReady)
                Plugin.Log.LogInfo($"[Type05] blood drip off: {DropMaterialPath}");

            Plugin.Log.LogInfo(
                $"[Type05] blood assets: {Sheets.Length - missingSheets} of {Sheets.Length} sheets, prints {(PrintsReady ? "on" : "off")}, drip {(DripReady ? "on" : "off")}");
        }

        /// <summary>A part's sheet at a level; null for level 0, any other part or level, and a sheet the bundle lacks.</summary>
        internal static Texture2D Sheet(Type05BloodPart part, int level) =>
            part > Type05BloodPart.None && (int)part <= PartCount && level >= 1 && level <= Type05BloodTuning.MaxLevel
                ? Sheets[SheetIndex(part, level)]
                : null;

        /// <summary>A footprint frame, 0 to PrintFrames - 1.</summary>
        internal static Texture2D PrintFrame(int frame) => PrintFrames[frame];

        /// <summary>
        /// The shared composite of baseMap, part and level, made on its first use; every call takes one reference, which
        /// Release gives back. Null when the sheet is missing or no blit shader exists.
        /// </summary>
        internal static RenderTexture Acquire(Texture baseMap, Type05BloodPart part, int level)
        {
            Texture2D sheet = Sheet(part, level);
            if (baseMap == null || sheet == null)
                return null;

            for (int i = 0; i < Composites.Count; i++)
            {
                Composite composite = Composites[i];
                if (ReferenceEquals(composite.BaseMap, baseMap) && composite.Part == part && composite.Level == level)
                {
                    composite.References++;
                    return composite.Target;
                }
            }

            RenderTexture target = CreateTarget(baseMap, $"Type05BloodCoat_{baseMap.name}_{part}_{level}");
            if (target == null)
                return null;

            Compose(target, baseMap, null, 0f, sheet, 1f);
            Composites.Add(new Composite { BaseMap = baseMap, Part = part, Level = level, Target = target, References = 1 });
            return target;
        }

        /// <summary>Gives back one reference of a composite; the last destroys it.</summary>
        internal static void Release(RenderTexture target)
        {
            for (int i = 0; i < Composites.Count; i++)
            {
                Composite composite = Composites[i];
                if (!ReferenceEquals(composite.Target, target))
                    continue;

                if (--composite.References > 0)
                    return;

                int last = Composites.Count - 1;
                Composites[i] = Composites[last];
                Composites.RemoveAt(last);
                DestroyTarget(target);
                return;
            }
        }

        /// <summary>
        /// A render texture at baseMap's own size with its wrap, filter and anisotropy: ARGB32, sRGB, mipmapped. Null when
        /// no blit shader exists. DestroyTarget ends it.
        /// </summary>
        internal static RenderTexture CreateTarget(Texture baseMap, string name)
        {
            if (!EnsureBlit())
                return null;

            RenderTexture target = new RenderTexture(baseMap.width, baseMap.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB)
            {
                name = name,
                useMipMap = true,
                autoGenerateMips = true,
                wrapModeU = baseMap.wrapModeU,
                wrapModeV = baseMap.wrapModeV,
                filterMode = baseMap.filterMode,
                anisoLevel = baseMap.anisoLevel,
            };
            target.Create();
            if (++_targets == 1)
                RenderPipelineManager.beginContextRendering += LiveCheck;
            return target;
        }

        /// <summary>Destroys a render texture CreateTarget made; the last one alive takes the blit material and the live check with it.</summary>
        internal static void DestroyTarget(RenderTexture target)
        {
            if (target != null)
            {
                target.Release();
                Object.Destroy(target);
            }

            if (--_targets > 0)
                return;

            _targets = 0;
            RenderPipelineManager.beginContextRendering -= LiveCheck;
            if (_blit != null)
                Object.Destroy(_blit);
            _blit = null;
        }

        /// <summary>
        /// Draws baseMap into target, then under at underAlpha and over at overAlpha over it by their own alpha, colour
        /// only, with sRGB writes on for the sRGB target; a null or fully transparent overlay is skipped.
        /// RenderTexture.active and GL.sRGBWrite are left as they were, whatever happens.
        /// </summary>
        internal static void Compose(RenderTexture target, Texture baseMap, Texture under, float underAlpha, Texture over, float overAlpha)
        {
            RenderTexture active = RenderTexture.active;
            bool sRGBWrite = GL.sRGBWrite;
            GL.sRGBWrite = true;
            try
            {
                Graphics.Blit(baseMap, target);
                Overlay(target, under, underAlpha);
                Overlay(target, over, overAlpha);
            }
            finally
            {
                GL.sRGBWrite = sRGBWrite;
                RenderTexture.active = active;
            }
        }

        // Before a frame renders, about once a second while any render texture made here lives: every composite whose
        // render texture lost its contents is drawn again.
        private static void CheckLive(ScriptableRenderContext context, List<Camera> cameras)
        {
            float now = Time.unscaledTime;
            if (now < _liveAt)
                return;

            _liveAt = now + LiveCheckSeconds;
            for (int i = 0; i < Composites.Count; i++)
            {
                Composite composite = Composites[i];
                if (composite.Target.IsCreated() || composite.BaseMap == null)
                    continue;

                composite.Target.Create();
                Compose(composite.Target, composite.BaseMap, null, 0f, Sheet(composite.Part, composite.Level), 1f);
            }
        }

        private static int SheetIndex(Type05BloodPart part, int level) => ((int)part - 1) * Type05BloodTuning.MaxLevel + level - 1;

        private static void Overlay(RenderTexture target, Texture sheet, float alpha)
        {
            if (sheet == null || alpha <= 0f || _blit == null)
                return;

            _blit.SetColor(ColorId, new Color(1f, 1f, 1f, alpha));
            Graphics.Blit(sheet, target, _blit);
        }

        // UGUI's UI/Default blends by source alpha times _Color's alpha and writes the channels _ColorMask names.
        private static bool EnsureBlit()
        {
            if (_blit != null)
                return true;

            if (!_blitSearched)
            {
                _blitSearched = true;
                _blitShader = Shader.Find(BlitShaderName);
                if (_blitShader == null)
                    Plugin.Log.LogWarning($"[Type05] blood coat off: no {BlitShaderName} shader to draw the composites with");
            }

            if (_blitShader == null)
                return false;

            _blit = new Material(_blitShader) { name = "Type05BloodBlit" };
            _blit.SetFloat(ColorMaskId, ColorMaskRgb);
            _blit.SetVector(TextureSampleAddId, Vector4.zero);
            return true;
        }
    }
}
