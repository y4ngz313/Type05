using BepInEx.Logging;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// A creature's dot on the ship's radar monitor, for a creature whose bundle authors no
    /// MapDot child: a flat red unlit sphere on the MapRadar layer, the size and colour of
    /// the dots the TV Locust, Moder and Toy Zombies bundles author.
    /// <para>
    /// The dot is its own object, not a child. Each spawned creature builds it in Start,
    /// keeps it at its feet every frame and destroys it with itself. The creatures sweep
    /// their own renderers to hide, recolour and coat themselves, and vanilla's
    /// EnableEnemyMesh moves every untagged renderer off its layer; none of that reaches an
    /// object outside the hierarchy, so the dot stays on the radar while the body is hidden,
    /// as a vanilla enemy's does.
    /// </para>
    /// <para>
    /// Local to each machine: nothing is replicated, and every machine builds the same dot
    /// from the same prefab component.
    /// </para>
    /// </summary>
    internal sealed class RadarDot : MonoBehaviour
    {
        private const string ObjectName = "MapDot";
        private const string LayerName = "MapRadar";
        // Vanilla's index for MapRadar, for a load where the name lookup returns -1.
        private const int FallbackLayer = 14;
        private const string ShaderName = "HDRP/Unlit";

        /// <summary>
        /// Metres above the floor under the creature, where vanilla enemies carry their dot:
        /// 0 to 0.8 m above the root (Forest Giant and Jester 0, Thumper 0.1, Coil-Head 0.2,
        /// Nutcracker 0.4, Eyeless Dog 0.5, Bracken 0.6, Baboon Hawk 0.8; read in game, #620).
        /// <para>
        /// The radar camera sits 3.6 m above the watched player and draws only 0.96 m above
        /// itself while that player is in the ship (2.47 m inside the facility). A dot above
        /// the creature's head therefore leaves the monitor as soon as the creature stands on
        /// ground about 2 m higher than the player; one at its feet stays as long as a
        /// vanilla enemy's would.
        /// </para>
        /// </summary>
        internal const float HeightAboveFloor = 0.5f;

        private static readonly Vector3 Size = new Vector3(1.2f, 0.2f, 1.2f);
        private static readonly Color Red = new Color(0.9f, 0.1f, 0.1f, 1f);

        // Per DLL and for the session: every dot of this plugin shares one mesh and material.
        private static Mesh _sphere;
        private static Material _material;
        private static bool _unavailableLogged;
        private static ManualLogSource _log;

        private Transform _dot;
        private NavMeshAgent _agent;

        /// <summary>Gives <paramref name="prefab"/> the component, so every instance shows a dot at its feet.</summary>
        internal static void AddTo(GameObject prefab, ManualLogSource log)
        {
            _log = log;
            PrefabPrep.GetOrAddComponent<RadarDot>(prefab);
        }

        /// <summary>
        /// Moves the MapDot child a bundle authors above the creature's head down to the same
        /// height. Does nothing for a prefab without that child.
        /// </summary>
        internal static void LowerAuthored(GameObject prefab)
        {
            Transform authored = prefab.transform.Find(ObjectName);
            if (authored == null)
                return;

            float scale = prefab.transform.lossyScale.y;
            Vector3 local = authored.localPosition;
            local.y = HeightAboveFloor / (scale > 0f ? scale : 1f);
            authored.localPosition = local;
        }

        /// <summary>
        /// Takes a spawned creature's dot off the radar for good, for a body that is hidden
        /// and never shown again. Before Start it also keeps the dot from being built.
        /// </summary>
        internal static void Hide(GameObject creature)
        {
            RadarDot dot = creature.GetComponent<RadarDot>();
            if (dot != null)
                dot.enabled = false;
        }

        private void Start()
        {
            // A bundle that authors its own rendered MapDot child keeps that one.
            Transform authored = transform.Find(ObjectName);
            Material material = authored != null && authored.GetComponent<Renderer>() != null ? null : DotMaterial();
            if (material == null)
            {
                enabled = false;
                return;
            }

            _agent = GetComponent<NavMeshAgent>();

            int layer = LayerMask.NameToLayer(LayerName);
            var dotObject = new GameObject(ObjectName) { layer = layer >= 0 ? layer : FallbackLayer };
            dotObject.AddComponent<MeshFilter>().sharedMesh = SphereMesh();
            MeshRenderer dotRenderer = dotObject.AddComponent<MeshRenderer>();
            dotRenderer.sharedMaterial = material;
            dotRenderer.shadowCastingMode = ShadowCastingMode.Off;
            dotRenderer.receiveShadows = false;

            _dot = dotObject.transform;
            _dot.localScale = Size;
            Follow();
        }

        private void LateUpdate()
        {
            if (_dot != null)
                Follow();
        }

        private void OnEnable()
        {
            if (_dot != null)
                _dot.gameObject.SetActive(true);
        }

        private void OnDisable()
        {
            if (_dot != null)
                _dot.gameObject.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_dot != null)
                Destroy(_dot.gameObject);
        }

        // A creature that rides above the NavMesh on its agent's base offset (the Warden
        // hovers 1.9 m up, Simon Says 0.9 m) has its root that far above the floor.
        private void Follow()
        {
            float lift = _agent != null ? _agent.baseOffset : 0f;
            _dot.position = transform.position + Vector3.up * (HeightAboveFloor - lift);
        }

        // Built on first use, in a running round: the shader lookup needs the game's shaders
        // loaded, which a plugin's Awake does not guarantee. Without the shader there is no
        // dot rather than a magenta one.
        private static Material DotMaterial()
        {
            if (_material != null)
                return _material;

            Shader shader = Shader.Find(ShaderName) ?? LoadedShader();
            if (shader == null)
            {
                if (!_unavailableLogged)
                {
                    _unavailableLogged = true;
                    _log?.LogWarning($"[RadarDot] Shader '{ShaderName}' was not found; this creature shows no radar dot.");
                }

                return null;
            }

            // HideAndDontSave keeps UnloadUnusedAssets from freeing it between rounds.
            _material = new Material(shader) { name = "Y4NGZRadarDot", hideFlags = HideFlags.HideAndDontSave };
            _material.SetColor("_UnlitColor", Red);
            if (_material.HasProperty("_Color"))
                _material.SetColor("_Color", Red);
            return _material;
        }

        // Shader.Find only knows the shaders the game's own build lists. A copy another
        // bundle brought in, such as the one the Toy Zombies dot uses, is loaded but not
        // listed, so the loaded shaders are searched by name before giving up.
        private static Shader LoadedShader()
        {
            Shader[] loaded = Resources.FindObjectsOfTypeAll<Shader>();
            for (int i = 0; i < loaded.Length; i++)
            {
                if (loaded[i] != null && loaded[i].name == ShaderName)
                    return loaded[i];
            }

            return null;
        }

        // Unity's built-in sphere, read off a primitive that is switched off at once and
        // destroyed, so its collider is gone before physics next steps.
        private static Mesh SphereMesh()
        {
            if (_sphere != null)
                return _sphere;

            GameObject primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            primitive.SetActive(false);
            _sphere = primitive.GetComponent<MeshFilter>().sharedMesh;
            Destroy(primitive);
            return _sphere;
        }
    }
}
