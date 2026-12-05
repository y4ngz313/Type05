using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;

namespace Y4NGZType05
{
    /// <summary>
    /// Modulates the head eye material's _EmissiveColor via MaterialPropertyBlock (read-modify-write so
    /// Type05BloodCoat's _BaseColorMap stays intact). Used by both awake Type05AI and dormant Type05Body.
    /// </summary>
    internal sealed class Type05EyeEmissive
    {
        private const string HeadMaterialToken = "Head_Default";
        private static readonly int EmissiveColorId = Shader.PropertyToID("_EmissiveColor");
        private static MaterialPropertyBlock _scratch;

        private struct Slot
        {
            public Renderer Renderer;
            public int Index;
            public Color BaseEmissive;
        }

        private readonly Slot[] _slots;
        private float _appliedScale = -1f;

        public Type05EyeEmissive(Renderer[] renderers)
        {
            List<Slot> found = new List<Slot>(2);
            if (renderers != null)
            {
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer renderer = renderers[r];
                    if (renderer == null)
                        continue;

                    Material[] materials = renderer.sharedMaterials;
                    for (int i = 0; i < materials.Length; i++)
                    {
                        Material material = materials[i];
                        if (material == null || !material.HasProperty(EmissiveColorId))
                            continue;
                        if (material.name.IndexOf(HeadMaterialToken, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;

                        found.Add(new Slot
                        {
                            Renderer = renderer,
                            Index = i,
                            BaseEmissive = material.GetColor(EmissiveColorId),
                        });
                    }
                }
            }

            _slots = found.ToArray();
        }

        public void Apply(float scale)
        {
            if (_slots.Length == 0 || scale.Equals(_appliedScale))
                return;

            _appliedScale = scale;
            if (_scratch == null)
                _scratch = new MaterialPropertyBlock();

            for (int i = 0; i < _slots.Length; i++)
            {
                Slot slot = _slots[i];
                if (slot.Renderer == null)
                    continue;

                slot.Renderer.GetPropertyBlock(_scratch, slot.Index);
                Color c = slot.BaseEmissive * scale;
                c.a = slot.BaseEmissive.a;
                _scratch.SetColor(EmissiveColorId, c);
                slot.Renderer.SetPropertyBlock(_scratch, slot.Index);
            }
        }
    }

    public sealed partial class Type05AI
    {
        // The lamp's normal output; its range and beam come from the host's LampRange and LampBeamWidth through the state.
        private const float LampLumens = 2500f;

        // Normal volumetric fog scatter while awake (subtle beam without washing out close encounters).
        private const float LampVolumetricDimmer = 0.75f;

        // During a held catch (execution or throw grab/hold), dim the head lamp dramatically and kill volumetrics so the
        // victim looking straight into the eyes isn't blinded by fog scatter or bloom.
        private const float HoldDimLampLumens = 18f;

        // Subtle local unshadowed fill light placed in front of Type-05's upper chest/face during held catches so the
        // robot stays clearly readable even in pitch-black rooms without washing out white armour under dark HDRP exposure.
        private const float HoldFillLumens = 28f;
        private const float HoldFillRange = 3.0f;
        private static readonly Vector3 HoldFillLocalPosition = new Vector3(0f, 2.05f, 0.85f);
        private static readonly Color HoldFillColor = new Color(0.95f, 0.92f, 0.88f);

        // The inner cone's share of the beam, in percent.
        private const float LampInnerPercent = 70f;

        // The lamp's shadows start this many metres from the eye, past the head's own mesh.
        private const float LampShadowNearPlane = 0.2f;

        private static readonly Color LampColor = new Color(1f, 0.95f, 0.85f);

        private Light _lamp;
        private HDAdditionalLightData _lampData;
        private Light _holdFillLight;
        private HDAdditionalLightData _holdFillData;
        private Type05EyeEmissive _eyeEmissive;

        // Every machine: the head lamp, a shadowed spot on the Head marker at its origin and with its rotation, so it
        // shines from the eye along the gaze the host's lamp rule reads. Also sets up the soft hold fill light and
        // eye emissive controller. None are tagged PoweredLight, so the host's ambient light never counts them.
        private void OnNetworkSpawnLamp()
        {
            _eyeEmissive = new Type05EyeEmissive(GetComponentsInChildren<Renderer>(true));

            if (eye != null)
            {
                GameObject lamp = new GameObject("Type05HeadLamp");
                lamp.transform.SetParent(eye, false);
                _lamp = lamp.AddComponent<Light>();
                _lamp.type = LightType.Spot;
                _lamp.color = LampColor;
                _lamp.shadows = LightShadows.Soft;
                _lamp.enabled = false;
                _lampData = lamp.AddComponent<HDAdditionalLightData>();
                _lampData.enableSpotReflector = true;
                _lampData.SetColor(LampColor);
                _lampData.EnableShadows(true);
                _lampData.shadowNearPlane = LampShadowNearPlane;
                _lampData.volumetricDimmer = LampVolumetricDimmer;
            }

            GameObject fill = new GameObject("Type05HoldFillLight");
            fill.transform.SetParent(transform, false);
            fill.transform.localPosition = HoldFillLocalPosition;
            _holdFillLight = fill.AddComponent<Light>();
            _holdFillLight.type = LightType.Point;
            _holdFillLight.color = HoldFillColor;
            _holdFillLight.shadows = LightShadows.None;
            _holdFillLight.enabled = false;
            _holdFillData = fill.AddComponent<HDAdditionalLightData>();
            _holdFillData.SetColor(HoldFillColor);
            _holdFillData.SetRange(HoldFillRange);
            _holdFillData.SetIntensity(HoldFillLumens, LightUnit.Lumen);
            _holdFillData.EnableShadows(false);
            _holdFillData.affectsVolumetric = false;
            _holdFillData.volumetricDimmer = 0f;
        }

        // The state's lamp, hold fill light and eye emissive: lit at full output when HeadLampOn and not holding a
        // victim; dimmed with zero volumetrics + soft fill light during all held catches (execution & throws).
        private void ApplyLamp(in Type05State state)
        {
            bool holdDimmed = Type05LampRule.IsHoldDimmed(state.Phase, state.CatchStage);
            if (_lamp != null)
            {
                bool on = state.HeadLampOn && state.HeadLampRange > 0f;
                if (on)
                {
                    _lampData.SetRange(state.HeadLampRange);
                    _lampData.SetSpotAngle(state.HeadLampBeamWidth, LampInnerPercent);
                    _lampData.SetIntensity(holdDimmed ? HoldDimLampLumens : LampLumens, LightUnit.Lumen);
                    _lampData.affectsVolumetric = !holdDimmed;
                    _lampData.volumetricDimmer = holdDimmed ? 0f : LampVolumetricDimmer;
                }

                _lamp.enabled = on;
            }

            if (_holdFillLight != null)
                _holdFillLight.enabled = holdDimmed;

            if (_eyeEmissive != null)
            {
                Type05EyeVisualMode mode = Type05LampRule.EyeMode(state.Phase, state.CatchStage, state.HeadLampOn);
                _eyeEmissive.Apply(Type05LampRule.EmissiveScale(mode));
            }
        }

        private void OnNetworkDespawnLamp()
        {
            if (_lamp != null)
                Destroy(_lamp.gameObject);
            if (_holdFillLight != null)
                Destroy(_holdFillLight.gameObject);
            _lamp = null;
            _lampData = null;
            _holdFillLight = null;
            _holdFillData = null;
            _eyeEmissive = null;
        }
    }
}
