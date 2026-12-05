using System.Collections.Generic;
using UnityEngine;

namespace Y4NGZType05
{
    /// <summary>
    /// The blood coat on one set of renderers, the awake robot's or a dormant body's: every material slot that shows a
    /// blood material takes the shared composite of its base map at the shown level through its own property block,
    /// every other value in that block kept. The robot fades a new level in over CoatFadeSeconds through one temporary
    /// render texture per base map and part, drawn each frame; a body only snaps.
    /// </summary>
    internal sealed class Type05BloodCoat
    {
        private static readonly int BaseColorMapId = Shader.PropertyToID("_BaseColorMap");
        private static MaterialPropertyBlock _scratch;

        private struct Slot
        {
            public Renderer Renderer;
            public int Index;
            public Type05BloodPart Part;
            public Texture BaseMap;
            // The slot's base map and part among the fade's groups.
            public int Group;
            // The shared composite the slot holds a reference to; null at level 0, a missing sheet or while fading.
            public RenderTexture Composite;
            // The slot's block names a texture other than its own base map.
            public bool Coated;
        }

        private readonly Slot[] _slots;
        private readonly Texture[] _groupMaps;
        private readonly Type05BloodPart[] _groupParts;
        private readonly RenderTexture[] _fadeTargets;
        // The slot of the plate renderer's first material; -1 without one.
        private readonly int _plateSlot = -1;
        private double _fadeStart;
        private bool _applied;

        /// <summary>The level shown, or faded towards while Fading.</summary>
        public byte Shown { get; private set; }

        public bool Fading { get; private set; }

        public Type05BloodCoat(Renderer[] renderers)
        {
            List<Slot> slots = new List<Slot>();
            List<Texture> groupMaps = new List<Texture>();
            List<Type05BloodPart> groupParts = new List<Type05BloodPart>();
            for (int r = 0; r < renderers.Length; r++)
            {
                Renderer renderer = renderers[r];
                if (renderer == null)
                    continue;

                bool plate = renderer.name == Plugin.PlateName;
                Material[] materials = renderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material material = materials[i];
                    Type05BloodPart part = material != null ? Type05BloodRules.PartFor(material.name) : Type05BloodPart.None;
                    Texture baseMap = part != Type05BloodPart.None && material.HasProperty(BaseColorMapId) ? material.GetTexture(BaseColorMapId) : null;
                    if (baseMap == null)
                        continue;

                    int group = 0;
                    while (group < groupMaps.Count && !(ReferenceEquals(groupMaps[group], baseMap) && groupParts[group] == part))
                        group++;
                    if (group == groupMaps.Count)
                    {
                        groupMaps.Add(baseMap);
                        groupParts.Add(part);
                    }

                    if (plate && i == 0)
                        _plateSlot = slots.Count;
                    slots.Add(new Slot { Renderer = renderer, Index = i, Part = part, BaseMap = baseMap, Group = group });
                }
            }

            _slots = slots.ToArray();
            _groupMaps = groupMaps.ToArray();
            _groupParts = groupParts.ToArray();
            _fadeTargets = new RenderTexture[_groupMaps.Length];
            if (_slots.Length == 0)
                Plugin.Log.LogWarning($"[Type05] blood coat: none of {renderers.Length} renderers shows a blood material; no coat");
        }

        /// <summary>Writes map as the base map of a renderer's material index, every other value of its block kept.</summary>
        internal static void SetBaseMap(Renderer renderer, int index, Texture map)
        {
            if (_scratch == null)
                _scratch = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(_scratch, index);
            _scratch.SetTexture(BaseColorMapId, map);
            renderer.SetPropertyBlock(_scratch, index);
        }

        /// <summary>
        /// Snaps the coat to level, ending a fade. A slot with no composite at that level shows its own base map again;
        /// level 0 at the first apply touches nothing.
        /// </summary>
        public void Show(byte level)
        {
            if (!_applied && level == 0)
            {
                _applied = true;
                Shown = 0;
                return;
            }

            _applied = true;
            for (int i = 0; i < _slots.Length; i++)
            {
                ref Slot slot = ref _slots[i];
                RenderTexture next = level > 0 ? Type05BloodAssets.Acquire(slot.BaseMap, slot.Part, level) : null;
                RenderTexture old = slot.Composite;
                slot.Composite = next;
                if (next != null)
                    Write(ref slot, next);
                else if (slot.Coated)
                    Write(ref slot, slot.BaseMap);
                if (!ReferenceEquals(old, null))
                    Type05BloodAssets.Release(old);
            }

            DropFade();
            Shown = level;
        }

        /// <summary>
        /// Fades from level - 1 to level, starting at start on the clock Tick is given; a running fade finishes first.
        /// Without the render textures it snaps.
        /// </summary>
        public void FadeTo(byte level, double start)
        {
            if (Fading)
                Show(Shown);
            if (level == 0 || _slots.Length == 0)
            {
                Show(level);
                return;
            }

            for (int g = 0; g < _fadeTargets.Length; g++)
            {
                _fadeTargets[g] = Type05BloodAssets.CreateTarget(_groupMaps[g], $"Type05BloodFade_{_groupParts[g]}");
                if (_fadeTargets[g] == null)
                {
                    DropFade();
                    Show(level);
                    return;
                }
            }

            _applied = true;
            Fading = true;
            Shown = level;
            _fadeStart = start;
            ComposeFade(0f);
            for (int i = 0; i < _slots.Length; i++)
            {
                ref Slot slot = ref _slots[i];
                RenderTexture old = slot.Composite;
                slot.Composite = null;
                Write(ref slot, _fadeTargets[slot.Group]);
                if (!ReferenceEquals(old, null))
                    Type05BloodAssets.Release(old);
            }
        }

        /// <summary>While fading: draws the fade at now, and at its end snaps to the shared composites.</summary>
        public void Tick(double now)
        {
            if (!Fading)
                return;

            float fade = Type05BloodRules.CoatFade(_fadeStart, now);
            if (fade >= 1f)
                Show(Shown);
            else
                ComposeFade(fade);
        }

        /// <summary>
        /// A loose plate's own reference to the composite of the plate's first material at level, which Release on
        /// Type05BloodAssets gives back; baseMap is that material's base map. Null at level 0 or without a plate slot.
        /// </summary>
        public RenderTexture AcquirePlate(byte level, out Texture baseMap)
        {
            baseMap = _plateSlot >= 0 ? _slots[_plateSlot].BaseMap : null;
            return level > 0 && baseMap != null ? Type05BloodAssets.Acquire(baseMap, _slots[_plateSlot].Part, level) : null;
        }

        /// <summary>Gives back every composite and fade texture and shows the base maps again; a second call does nothing.</summary>
        public void Release()
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                ref Slot slot = ref _slots[i];
                if (slot.Coated)
                    Write(ref slot, slot.BaseMap);
                if (!ReferenceEquals(slot.Composite, null))
                    Type05BloodAssets.Release(slot.Composite);
                slot.Composite = null;
            }

            DropFade();
            Shown = 0;
            _applied = false;
        }

        // Base, then level - 1 at 1 - fade, then level at fade, so both ends match the shared composites.
        private void ComposeFade(float fade)
        {
            for (int g = 0; g < _fadeTargets.Length; g++)
            {
                Type05BloodPart part = _groupParts[g];
                Type05BloodAssets.Compose(_fadeTargets[g], _groupMaps[g], Type05BloodAssets.Sheet(part, Shown - 1), 1f - fade,
                    Type05BloodAssets.Sheet(part, Shown), fade);
            }
        }

        private void DropFade()
        {
            for (int g = 0; g < _fadeTargets.Length; g++)
            {
                if (ReferenceEquals(_fadeTargets[g], null))
                    continue;

                Type05BloodAssets.DestroyTarget(_fadeTargets[g]);
                _fadeTargets[g] = null;
            }

            Fading = false;
        }

        private static void Write(ref Slot slot, Texture map)
        {
            slot.Coated = !ReferenceEquals(map, slot.BaseMap);
            if (slot.Renderer != null)
                SetBaseMap(slot.Renderer, slot.Index, map);
        }
    }
}
