using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZType05
{
    /// <summary>
    /// One robot's bloody footprints on this machine: a ring of PrintPoolSize quads under one unparented container, the
    /// oldest reused, each with its own property block for its frame and alpha. Prints fade on an 8 Hz tick over the end
    /// of their life and hide at PrintLifetime. Local time drives them; no network object or message is involved.
    /// </summary>
    internal sealed class Type05FootprintPool
    {
        private sealed class Mark
        {
            public Transform Transform;
            public MeshRenderer Renderer;
            public MaterialPropertyBlock Block;
            public float PlacedAt;
            public int BudgetBefore;
            public float Pressure;
            public float Alpha;
            public bool Live;
        }

        private readonly Mark[] _marks = new Mark[Type05BloodTuning.PrintPoolSize];
        private GameObject _container;
        private Mesh _mesh;
        private int _slot = Type05BloodTuning.PrintPoolSize - 1;
        private float _nextFade;

        /// <summary>The prints shown.</summary>
        public int Active { get; private set; }

        public Type05FootprintPool()
        {
            _container = new GameObject("Type05BloodFootprints");
            _mesh = BuildQuad();
            for (int i = 0; i < _marks.Length; i++)
            {
                GameObject mark = new GameObject($"Footprint_{i:00}");
                mark.transform.SetParent(_container.transform, false);
                mark.AddComponent<MeshFilter>().sharedMesh = _mesh;
                MeshRenderer renderer = mark.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = Type05BloodAssets.PrintMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.enabled = false;
                _marks[i] = new Mark { Transform = mark.transform, Renderer = renderer, Block = new MaterialPropertyBlock() };
            }
        }

        /// <summary>
        /// Shows frame at point, lifted off the floor along normal and turned to forward on the floor's plane, in the
        /// next ring slot; its alpha starts at PrintAlpha for budgetBefore and pressure.
        /// </summary>
        public void Place(Vector3 point, Vector3 normal, Vector3 forward, int frame, int budgetBefore, float pressure, float now)
        {
            if (_container == null)
                return;

            _slot = Type05BloodRules.NextSlot(_slot);
            Mark mark = _marks[_slot];
            Vector3 along = Vector3.ProjectOnPlane(forward, normal);
            if (along.sqrMagnitude < 1e-6f)
                along = Vector3.ProjectOnPlane(Vector3.forward, normal);
            mark.Transform.SetPositionAndRotation(point + normal * Type05BloodTuning.PrintLift, Quaternion.LookRotation(along, normal));
            mark.PlacedAt = now;
            mark.BudgetBefore = budgetBefore;
            mark.Pressure = pressure;
            mark.Block.SetTexture(Type05BloodAssets.PrintMapId, Type05BloodAssets.PrintFrame(frame));
            SetAlpha(mark, Type05BloodRules.PrintAlpha(budgetBefore, pressure, 0f));
            mark.Renderer.enabled = true;
            if (mark.Live)
                return;

            mark.Live = true;
            Active++;
        }

        /// <summary>Every PrintFadeInterval: each print's alpha at its age, and a print at PrintLifetime hides.</summary>
        public void Tick(float now)
        {
            if (Active == 0 || now < _nextFade || _container == null)
                return;

            _nextFade = now + Type05BloodTuning.PrintFadeInterval;
            for (int i = 0; i < _marks.Length; i++)
            {
                Mark mark = _marks[i];
                if (!mark.Live)
                    continue;

                float age = now - mark.PlacedAt;
                if (age >= Type05BloodTuning.PrintLifetime)
                {
                    mark.Live = false;
                    mark.Renderer.enabled = false;
                    Active--;
                    continue;
                }

                float alpha = Type05BloodRules.PrintAlpha(mark.BudgetBefore, mark.Pressure, age);
                if (alpha != mark.Alpha)
                    SetAlpha(mark, alpha);
            }
        }

        /// <summary>Destroys the container with every print and the quad mesh; a second call does nothing.</summary>
        public void Release()
        {
            if (_container != null)
                Object.Destroy(_container);
            if (_mesh != null)
                Object.Destroy(_mesh);
            _container = null;
            _mesh = null;
            Active = 0;
        }

        // The block is this mark's own, so it is written without reading it back.
        private static void SetAlpha(Mark mark, float alpha)
        {
            mark.Alpha = alpha;
            Color color = Type05BloodAssets.PrintTint;
            color.a = alpha;
            mark.Block.SetColor(Type05BloodAssets.PrintColorId, color);
            mark.Renderer.SetPropertyBlock(mark.Block);
        }

        // A PrintWidth square in the XZ plane, centred, facing +Y: its +Z edge is the image's top and its -X edge the
        // image's left.
        private static Mesh BuildQuad()
        {
            float half = Type05BloodTuning.PrintWidth * 0.5f;
            Mesh mesh = new Mesh { name = "Type05BloodFootprint" };
            mesh.vertices = new[]
            {
                new Vector3(-half, 0f, -half), new Vector3(half, 0f, -half), new Vector3(half, 0f, half), new Vector3(-half, 0f, half),
            };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f) };
            mesh.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            mesh.triangles = new[] { 0, 3, 2, 0, 2, 1 };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
