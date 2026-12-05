using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // When the look first enables, the tracked point starts this many metres ahead of the eye.
        private const float LookStartReach = 5f;

        // Below this squared length the eye already faces the look point, and the turn has no axis.
        private const float MinLookAxis = 1e-8f;

        // Animator state hashes, indexed by Type05Clip; the dormant bodies pose with them too.
        internal static readonly int[] ClipStates = ClipStateHashes();

        private Transform _headBone;

        // This machine's walk phase in cycles and the server time it was last advanced to.
        private float _walkPhase;
        private double _walkPhaseTime;

        // The walk leg this machine shows, or NoClip once it shows none; a Walking state with another clip or start
        // time is a new leg.
        private int _shownLegClip = Type05State.NoClip;
        private double _shownLegStart;

        // The last walk this machine showed, which the phase that replaced it blends out of.
        private Type05WalkExit _walkExit;

        // The transform as the last frame left it.
        private Vector3 _lastPosition;
        private float _lastYaw;

        private float _lookWeight;
        private Type05LookTrack _lookTrack;

        // Every machine: the plasma torch in the right palm, focused wrist flame jet, tight door-contact hotspot & arc
        // light, fine molten spark ParticleSystem emitting at the door contact point, and a visible growing burn/weld
        // seam strip on the door face while welding (with brief cool-down fade after welding completes).
        private GameObject _torch;
        private Transform _torchTip;
        private GameObject _torchFlame;
        private Renderer _torchFlameRenderer;
        private GameObject _torchHotspot;
        private Renderer _torchHotspotRenderer;
        private Light _torchLight;
        private HDAdditionalLightData _torchLightData;
        private GameObject _torchSparksObj;
        private ParticleSystem _torchSparks;
        private Material _torchSparkMaterial;
        private GameObject _weldBurnRoot;
        private Transform _weldBurnScorch;
        private Transform _weldBurnGlow;
        private Renderer _weldBurnGlowRenderer;
        private Material _weldScorchMaterial;
        private Material _weldGlowMaterial;
        private bool _weldBurnActive;
        private double _weldBurnFadeStart;
        private Vector3 _weldBurnAnchor;
        private Vector3 _weldBurnNormal;
        private float _weldBurnMinY;
        private float _weldBurnMaxY;

        private static readonly int FlareIntensityId = Shader.PropertyToID("_Intensity");
        private static readonly int FlareStreakId = Shader.PropertyToID("_StreakStrength");
        private static readonly int UnlitColorPropId = Shader.PropertyToID("_UnlitColor");
        private static readonly int BaseColorPropId = Shader.PropertyToID("_BaseColor");
        private static readonly Color TorchFlameColor = new Color(0.55f, 0.88f, 1.55f, 1f);
        private static readonly Color TorchHotspotColor = new Color(1.0f, 0.56f, 0.16f, 1f);
        private static readonly Color TorchArcColor = new Color(1.0f, 0.58f, 0.20f);
        private static readonly Color TorchArcHotColor = new Color(1.0f, 0.80f, 0.45f);
        private static readonly Color TorchSparkColor = new Color(1.0f, 0.48f, 0.08f, 1f);
        private static readonly Color WeldBurnGlowColor = new Color(3.2f, 0.85f, 0.12f, 1f);
        private const float WeldBurnFadeSeconds = 3.5f;

        private static int[] ClipStateHashes()
        {
            int[] hashes = new int[Type05ClipPlan.ClipCount];
            for (int clip = 0; clip < hashes.Length; clip++)
                hashes[clip] = Animator.StringToHash(Type05ClipPlan.StateName((Type05Clip)clip));
            return hashes;
        }

        internal static Type05Point ToPoint(Vector3 position) => new Type05Point(position.x, position.y, position.z);

        private static Vector3 ToVector(Type05Point point) => new Vector3(point.X, point.Y, point.Z);

        // The length of a vector seen from above.
        private static float Planar(Vector3 vector) => Mathf.Sqrt(vector.x * vector.x + vector.z * vector.z);

        // The animator stays frozen; every frame poses it where the state and the server clock have it.
        private void StartPresentation()
        {
            if (creatureAnimator != null)
                creatureAnimator.speed = 0f;
            _headBone = PrefabPrep.FindChildRecursive(transform, Plugin.HeadBoneName);
            ResetPresentation();
        }

        /// <summary>
        /// Every machine: forgets what this machine showed before the robot moved to another body, so nothing carries
        /// over from the old place: the last frame's transform is the current one, no walk leg, walk exit or walk phase
        /// is shown, and the head look starts again from no weight.
        /// </summary>
        internal void ResetPresentation()
        {
            _lastPosition = transform.position;
            _lastYaw = transform.eulerAngles.y;
            _walkPhase = 0f;
            _walkPhaseTime = 0.0;
            _shownLegClip = Type05State.NoClip;
            _shownLegStart = 0.0;
            _walkExit = default;
            _lookWeight = 0f;
            _lookTrack = default;
        }

        // Every machine: the torch's grip on the right palm at the model's scale, hidden until a state shows Welding.
        private void OnNetworkSpawnTorch()
        {
            GameObject prefab = Plugin.PlasmaTorchPrefab;
            Transform palm = prefab != null ? PrefabPrep.FindChildRecursive(transform, Plugin.TorchBoneName) : null;
            if (palm == null)
                return;

            Transform visualRoot = transform.Find("VisualRoot");
            Vector3 model = visualRoot != null ? visualRoot.lossyScale : Vector3.one;
            Vector3 bone = palm.lossyScale;
            Vector3 authored = prefab.transform.localScale;
            _torch = Instantiate(prefab, palm, false);
            _torch.name = "Type05PlasmaTorch";
            Transform torch = _torch.transform;
            torch.localPosition = Vector3.zero;
            torch.localRotation = Quaternion.identity;
            torch.localScale = new Vector3(authored.x * model.x / bone.x, authored.y * model.y / bone.y, authored.z * model.z / bone.z);

            GameObject tip = new GameObject("Type05TorchTip");
            tip.transform.SetParent(torch, false);
            tip.transform.localPosition = EstimateTorchTipLocal(_torch);
            _torchTip = tip.transform;

            LoadScanVfxPrefabs();
            if (_scanMpb == null)
                _scanMpb = new MaterialPropertyBlock();

            // Focused blue-white plasma flame jet stretched from the wrist/torch tip onto the door contact point.
            if (_scanBeamPrefab != null)
            {
                _torchFlame = Instantiate(_scanBeamPrefab, transform, false);
                _torchFlame.name = "Type05TorchFlame";
                _torchFlameRenderer = _torchFlame.GetComponent<Renderer>();
                if (_torchFlameRenderer != null)
                {
                    _torchFlameRenderer.GetPropertyBlock(_scanMpb);
                    _scanMpb.SetColor(ScanColorId, TorchFlameColor);
                    _scanMpb.SetFloat(ScanAlphaScaleId, 1.0f);
                    _torchFlameRenderer.SetPropertyBlock(_scanMpb);
                }

                _torchFlame.SetActive(false);
            }

            // Tight incandescent hotspot right where the plasma flame meets the door (small & crisp, never blown out).
            if (_scanFlarePrefab != null)
            {
                _torchHotspot = Instantiate(_scanFlarePrefab, transform, false);
                _torchHotspot.name = "Type05TorchHotspot";
                _torchHotspotRenderer = _torchHotspot.GetComponent<Renderer>();
                if (_torchHotspotRenderer != null)
                {
                    _torchHotspotRenderer.GetPropertyBlock(_scanMpb);
                    _scanMpb.SetColor(ScanColorId, TorchHotspotColor);
                    _scanMpb.SetFloat(FlareIntensityId, 1.15f);
                    _scanMpb.SetFloat(FlareStreakId, 0.15f);
                    _torchHotspotRenderer.SetPropertyBlock(_scanMpb);
                }

                _torchHotspot.SetActive(false);
            }

            // Soft local flickering welding-arc light pulled slightly off the door contact point (no volumetrics).
            GameObject arc = new GameObject("Type05TorchArcLight");
            arc.transform.SetParent(transform, false);
            _torchLight = arc.AddComponent<Light>();
            _torchLight.type = LightType.Point;
            _torchLight.color = TorchArcColor;
            _torchLight.shadows = LightShadows.None;
            _torchLight.enabled = false;
            _torchLightData = arc.AddComponent<HDAdditionalLightData>();
            _torchLightData.SetColor(TorchArcColor);
            _torchLightData.SetRange(2.8f);
            _torchLightData.SetIntensity(30f, LightUnit.Lumen);
            _torchLightData.EnableShadows(false);
            _torchLightData.affectsVolumetric = false;
            _torchLightData.volumetricDimmer = 0f;

            CreateWeldSparkSystem();
            CreateWeldBurnVisual();
            _torch.SetActive(false);
        }

        private void CreateWeldSparkSystem()
        {
            _torchSparksObj = new GameObject("Type05WeldSparks");
            _torchSparksObj.transform.SetParent(transform, false);
            _torchSparks = _torchSparksObj.AddComponent<ParticleSystem>();
            _torchSparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            ParticleSystem.MainModule main = _torchSparks.main;
            main.playOnAwake = false;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.22f, 0.52f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.6f, 3.6f);
            // ScanFlare's tight Gaussian core lights the inner ~18% of each quad, so 0.045..0.085 m yields crisp
            // ~8..15 mm fine molten spark streaks clearly visible at 720p/1080p without cartoon bloat.
            main.startSize = new ParticleSystem.MinMaxCurve(0.045f, 0.085f);
            main.gravityModifier = 1.2f;
            main.maxParticles = 200;

            ParticleSystem.EmissionModule emission = _torchSparks.emission;
            emission.enabled = true;
            emission.rateOverTime = 90f;

            ParticleSystem.ShapeModule shape = _torchSparks.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 44f;
            shape.radius = 0.015f;

            ParticleSystem.SizeOverLifetimeModule sizeOverLife = _torchSparks.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(
                new Keyframe(0f, 1f),
                new Keyframe(0.7f, 0.55f),
                new Keyframe(1f, 0f)));

            ParticleSystem.CollisionModule collision = _torchSparks.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Low;
            collision.dampen = 0.45f;
            collision.bounce = 0.25f;
            collision.lifetimeLoss = 0.35f;

            ParticleSystemRenderer renderer = _torchSparksObj.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.lengthScale = 4.0f;
            renderer.velocityScale = 0.045f;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Renderer flareSrc = _scanFlarePrefab != null ? _scanFlarePrefab.GetComponent<Renderer>() : null;
            if (flareSrc != null && flareSrc.sharedMaterial != null)
            {
                _torchSparkMaterial = new Material(flareSrc.sharedMaterial) { name = "Type05WeldSparkMat" };
                _torchSparkMaterial.SetColor(ScanColorId, TorchSparkColor);
                _torchSparkMaterial.SetFloat(FlareIntensityId, 2.4f);
                _torchSparkMaterial.SetFloat(FlareStreakId, 0f);
                renderer.sharedMaterial = _torchSparkMaterial;
            }
        }

        private void CreateWeldBurnVisual()
        {
            _weldBurnRoot = new GameObject("Type05WeldBurn");
            _weldBurnRoot.SetActive(false);

            Shader unlit = Shader.Find("HDRP/Unlit") ?? Shader.Find("HDRP/Lit");
            GameObject scorch = GameObject.CreatePrimitive(PrimitiveType.Quad);
            scorch.name = "Scorch";
            Collider scorchCol = scorch.GetComponent<Collider>();
            if (scorchCol != null)
                Destroy(scorchCol);
            scorch.transform.SetParent(_weldBurnRoot.transform, false);
            scorch.transform.localPosition = Vector3.zero;
            Renderer scorchRenderer = scorch.GetComponent<Renderer>();
            if (unlit != null)
            {
                _weldScorchMaterial = new Material(unlit) { name = "Type05WeldScorchMat" };
                Color soot = new Color(0.03f, 0.02f, 0.02f, 1f);
                if (_weldScorchMaterial.HasProperty(UnlitColorPropId))
                    _weldScorchMaterial.SetColor(UnlitColorPropId, soot);
                if (_weldScorchMaterial.HasProperty(BaseColorPropId))
                    _weldScorchMaterial.SetColor(BaseColorPropId, soot);
                scorchRenderer.sharedMaterial = _weldScorchMaterial;
            }
            scorchRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _weldBurnScorch = scorch.transform;

            // Use solid HDRP/Unlit for the inner molten weld bead so the full vertical weld line glows hot orange-red
            // along the door edge (instead of a circular radial dot).
            GameObject glow = GameObject.CreatePrimitive(PrimitiveType.Quad);
            glow.name = "MoltenBead";
            Collider glowCol = glow.GetComponent<Collider>();
            if (glowCol != null)
                Destroy(glowCol);
            glow.transform.SetParent(_weldBurnRoot.transform, false);
            glow.transform.localPosition = new Vector3(0f, 0f, -0.004f);
            _weldBurnGlowRenderer = glow.GetComponent<Renderer>();
            if (unlit != null)
            {
                _weldGlowMaterial = new Material(unlit) { name = "Type05WeldGlowMat" };
                if (_weldGlowMaterial.HasProperty(UnlitColorPropId))
                    _weldGlowMaterial.SetColor(UnlitColorPropId, WeldBurnGlowColor);
                if (_weldGlowMaterial.HasProperty(BaseColorPropId))
                    _weldGlowMaterial.SetColor(BaseColorPropId, WeldBurnGlowColor);
                _weldBurnGlowRenderer.sharedMaterial = _weldGlowMaterial;
            }
            _weldBurnGlowRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _weldBurnGlow = glow.transform;
        }

        // Estimates the nozzle tip in torch-local space as the far end of its mesh bounds away from the palm grip.
        private static Vector3 EstimateTorchTipLocal(GameObject torchObject)
        {
            MeshFilter filter = torchObject.GetComponentInChildren<MeshFilter>(true);
            if (filter == null || filter.sharedMesh == null)
                return new Vector3(0f, 0f, 0.2f);

            Bounds b = filter.sharedMesh.bounds;
            Vector3 c = b.center;
            Vector3 e = b.extents;
            return new Vector3(
                c.x + (c.x >= 0f ? e.x : -e.x) * 0.75f,
                c.y + (c.y >= 0f ? e.y : -e.y) * 0.75f,
                c.z + (c.z >= 0f ? e.z : -e.z) * 0.75f);
        }

        private void ApplyTorch(in Type05State state)
        {
            bool shown = state.Phase == Type05Phase.Welding;
            bool wasShown = _torch != null && _torch.activeSelf;
            if (_torch != null && wasShown != shown)
                _torch.SetActive(shown);
            if (_torchFlame != null && _torchFlame.activeSelf != shown)
                _torchFlame.SetActive(shown);
            if (_torchHotspot != null && _torchHotspot.activeSelf != shown)
                _torchHotspot.SetActive(shown);
            if (_torchLight != null && _torchLight.enabled != shown)
                _torchLight.enabled = shown;

            if (_torchSparks != null)
            {
                if (shown && !_torchSparks.isEmitting)
                    _torchSparks.Play();
                else if (!shown && _torchSparks.isEmitting)
                    _torchSparks.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            }

            if (shown && !wasShown)
            {
                _weldBurnActive = false;
                _weldBurnFadeStart = 0.0;
                if (_weldBurnRoot != null)
                    _weldBurnRoot.SetActive(false);
            }
            else if (!shown && wasShown && _weldBurnActive)
            {
                _weldBurnFadeStart = Time.timeAsDouble;
            }
        }

        private void UpdateTorchVfx(in Type05State state)
        {
            if (state.Phase != Type05Phase.Welding)
            {
                UpdateWeldBurnCooldown();
                return;
            }

            if (_torchTip == null || _torch == null || !_torch.activeInHierarchy)
                return;

            Vector3 tipPos = _torchTip.position;
            Vector3 forward = transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < MinLookAxis)
                forward = Vector3.forward;
            else
                forward.Normalize();

            // Compute the exact weld contact point ON the target door's latch/seam face so the flame jet, sparks, and
            // burn seam always land squarely on the door leaf (never on an adjacent wall beside the outstretched hand).
            float progress = state.DoorOpDuration > 0.01f
                ? Mathf.Clamp01((float)((ServerNow - state.DoorOpStartTime) / state.DoorOpDuration))
                : 0.5f;
            if (!TryResolveDoorWeldContact(state, tipPos, progress, out Vector3 contactPos, out Vector3 contactNormal))
            {
                contactPos = tipPos + forward * 0.35f;
                contactNormal = -forward;
                StartOfRound round = StartOfRound.Instance;
                int mask = round != null ? round.collidersAndRoomMaskAndDefault : ~0;
                Vector3 rayOrigin = tipPos - forward * 0.12f;
                if (Physics.Raycast(rayOrigin, forward, out RaycastHit hit, 1.4f, mask, QueryTriggerInteraction.Ignore))
                {
                    contactPos = hit.point;
                    contactNormal = hit.normal.sqrMagnitude > MinLookAxis ? hit.normal.normalized : -forward;
                }
            }

            float t = Time.time;
            float flicker = 0.5f + 0.3f * Mathf.Sin(t * 53f) + 0.2f * Mathf.Sin(t * 127f + 1.1f);

            // 1. Focused blue-white plasma flame jet from wrist/torch tip onto the door contact point.
            if (_torchFlame != null)
            {
                Vector3 toContact = contactPos - tipPos;
                float dist = toContact.magnitude;
                Vector3 flameDir = dist > 0.02f ? toContact / dist : forward;
                float length = Mathf.Clamp(dist + 0.03f, 0.12f, 1.1f);
                float radius = Mathf.Lerp(0.030f, 0.044f, flicker);
                _torchFlame.transform.position = tipPos;
                _torchFlame.transform.rotation = Quaternion.LookRotation(flameDir, Vector3.up);
                _torchFlame.transform.localScale = new Vector3(radius, radius, length);
            }

            // 2. Tight hotspot glow right where the flame hits the door.
            if (_torchHotspot != null)
            {
                _torchHotspot.transform.position = contactPos + contactNormal * 0.018f;
                Camera activeCam = Camera.main;
                Transform cam = activeCam != null ? activeCam.transform : null;
                if (cam == null)
                {
                    GameNetcodeStuff.PlayerControllerB local = GameNetworkManager.Instance != null
                        ? GameNetworkManager.Instance.localPlayerController
                        : null;
                    cam = local != null && local.gameplayCamera != null ? local.gameplayCamera.transform : null;
                }

                if (cam != null)
                {
                    Vector3 toCam = cam.position - _torchHotspot.transform.position;
                    if (toCam.sqrMagnitude > MinScanAimSqr)
                        _torchHotspot.transform.rotation = Quaternion.LookRotation(toCam, cam.up);
                }

                float hotspotSize = Mathf.Lerp(0.085f, 0.125f, flicker);
                _torchHotspot.transform.localScale = Vector3.one * hotspotSize;
            }

            // 3. Soft flickering orange arc light pulled slightly off the door surface (never blows out the door).
            if (_torchLight != null && _torchLightData != null)
            {
                _torchLight.transform.position = contactPos + contactNormal * 0.14f;
                _torchLightData.SetIntensity(Mathf.Lerp(26f, 56f, flicker), LightUnit.Lumen);
                Color arcColor = Color.Lerp(TorchArcColor, TorchArcHotColor, flicker);
                _torchLight.color = arcColor;
                _torchLightData.SetColor(arcColor);
            }

            // 4. Fine molten welding sparks emitting directly from where the flame meets the door.
            if (_torchSparksObj != null)
            {
                _torchSparksObj.transform.position = contactPos + contactNormal * 0.025f;
                Vector3 sprayDir = (contactNormal * 0.85f + Vector3.down * 0.15f).normalized;
                _torchSparksObj.transform.rotation = Quaternion.LookRotation(sprayDir, Vector3.up);
            }

            // 5. Visible charred + glowing molten weld/burn strip growing along the door contact path.
            UpdateWeldBurnActive(progress, contactPos, contactNormal, flicker);
        }

        // Resolves the exact contact point on the door face being welded (available on both host and clients via
        // DoorOpDoor's NetworkObjectId -> Type05WeldHold). Sweeps vertically down/up the latch edge as the weld runs.
        private bool TryResolveDoorWeldContact(in Type05State state, Vector3 tipPos, float progress,
            out Vector3 contactPos, out Vector3 contactNormal)
        {
            contactPos = default;
            contactNormal = default;
            if (state.DoorOpDoor == 0UL || NetworkManager.Singleton == null || NetworkManager.Singleton.SpawnManager == null)
                return false;
            if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(state.DoorOpDoor, out NetworkObject doorObj) || doorObj == null)
                return false;

            Type05WeldHold hold = doorObj.GetComponentInChildren<Type05WeldHold>(true);
            if (hold == null || !hold.HasLeafBox || hold.Frame == null)
                return false;

            Bounds box = hold.LeafBox;
            int thick = hold.ThicknessAxis;
            int across = 2 - thick;
            Vector3 local = box.center;
            if (!hold.PairedLeaves)
            {
                // Latch edge, inset slightly onto the actual door leaf so the weld sits squarely on the door.
                float hinge = hold.Hinge[across];
                bool minIsLatch = Mathf.Abs(box.min[across] - hinge) > Mathf.Abs(box.max[across] - hinge);
                float inset = Mathf.Min(0.06f, box.extents[across] * 0.2f);
                local[across] = minIsLatch ? box.min[across] + inset : box.max[across] - inset;
            }

            // Pick the face facing the robot.
            Vector3 axis = Vector3.zero;
            axis[thick] = 1f;
            Vector3 worldNormal = hold.Frame.TransformDirection(axis);
            worldNormal.y = 0f;
            if (worldNormal.sqrMagnitude < MinLookAxis)
                return false;
            worldNormal.Normalize();

            Vector3 worldCenter = hold.Frame.TransformPoint(box.center);
            float side = Vector3.Dot(transform.position - worldCenter, worldNormal) >= 0f ? 1f : -1f;
            local[thick] = box.center[thick] + side * box.extents[thick];
            contactNormal = worldNormal * side;

            Vector3 bottomWorld = hold.Frame.TransformPoint(new Vector3(local.x, box.min.y, local.z));
            Vector3 topWorld = hold.Frame.TransformPoint(new Vector3(local.x, box.max.y, local.z));
            float lowY = bottomWorld.y + 0.55f;
            float highY = Mathf.Max(lowY + 0.25f, Mathf.Min(topWorld.y - 0.45f, transform.position.y + 1.85f));
            // Seal sweeps downward along the latch edge; Cut sweeps upward.
            float sweep = state.DoorOpMode == Type05DoorMode.Seal ? 1f - progress : progress;
            float targetY = Mathf.Lerp(lowY, highY, sweep);

            Vector3 facePoint = hold.Frame.TransformPoint(local);
            contactPos = new Vector3(facePoint.x, targetY, facePoint.z);
            return true;
        }

        private void UpdateWeldBurnActive(float progress, Vector3 contactPos, Vector3 contactNormal, float flicker)
        {
            if (_weldBurnRoot == null)
                return;

            Vector3 flatNormal = new Vector3(contactNormal.x, 0f, contactNormal.z);
            if (flatNormal.sqrMagnitude < MinLookAxis)
                return;
            flatNormal.Normalize();

            if (!_weldBurnActive)
            {
                _weldBurnActive = true;
                _weldBurnAnchor = contactPos;
                _weldBurnNormal = flatNormal;
                _weldBurnMinY = contactPos.y - 0.06f;
                _weldBurnMaxY = contactPos.y + 0.06f;
                _weldBurnRoot.SetActive(true);
            }
            else
            {
                _weldBurnMinY = Mathf.Min(_weldBurnMinY, contactPos.y - 0.04f);
                _weldBurnMaxY = Mathf.Max(_weldBurnMaxY, contactPos.y + 0.04f);
            }

            float minHeight = Mathf.Lerp(0.16f, 0.85f, progress);
            float trackedHeight = _weldBurnMaxY - _weldBurnMinY;
            float height = Mathf.Max(trackedHeight, minHeight);
            float centerY = 0.5f * (_weldBurnMinY + _weldBurnMaxY);

            _weldBurnRoot.transform.position = new Vector3(_weldBurnAnchor.x, centerY, _weldBurnAnchor.z) + _weldBurnNormal * 0.016f;
            // Unity's Quad faces -Z by default, so LookRotation(-normal) points the quad face outward toward the room.
            _weldBurnRoot.transform.rotation = Quaternion.LookRotation(-_weldBurnNormal, Vector3.up);
            if (_weldBurnScorch != null)
                _weldBurnScorch.localScale = new Vector3(0.085f, height + 0.05f, 1f);
            if (_weldBurnGlow != null)
                _weldBurnGlow.localScale = new Vector3(0.026f, height, 1f);
            if (_weldBurnGlowRenderer != null)
            {
                if (_scanMpb == null)
                    _scanMpb = new MaterialPropertyBlock();
                _weldBurnGlowRenderer.GetPropertyBlock(_scanMpb);
                Color hot = WeldBurnGlowColor * Mathf.Lerp(0.85f, 1.25f, flicker);
                hot.a = 1f;
                _scanMpb.SetColor(UnlitColorPropId, hot);
                _scanMpb.SetColor(BaseColorPropId, hot);
                _weldBurnGlowRenderer.SetPropertyBlock(_scanMpb);
            }
        }

        private void UpdateWeldBurnCooldown()
        {
            if (!_weldBurnActive || _weldBurnRoot == null || _weldBurnFadeStart <= 0.0)
                return;

            double elapsed = Time.timeAsDouble - _weldBurnFadeStart;
            if (elapsed >= WeldBurnFadeSeconds)
            {
                _weldBurnActive = false;
                _weldBurnFadeStart = 0.0;
                _weldBurnRoot.SetActive(false);
                return;
            }

            float heat = 1f - Mathf.Clamp01((float)(elapsed / WeldBurnFadeSeconds));
            if (_weldBurnGlowRenderer != null)
            {
                if (_scanMpb == null)
                    _scanMpb = new MaterialPropertyBlock();
                _weldBurnGlowRenderer.GetPropertyBlock(_scanMpb);
                Color cool = WeldBurnGlowColor * (heat * heat);
                cool.a = 1f;
                _scanMpb.SetColor(UnlitColorPropId, cool);
                _scanMpb.SetColor(BaseColorPropId, cool);
                _weldBurnGlowRenderer.SetPropertyBlock(_scanMpb);
            }
        }

        private void OnNetworkDespawnTorch()
        {
            if (_torch != null)
                Destroy(_torch);
            if (_torchFlame != null)
                Destroy(_torchFlame);
            if (_torchHotspot != null)
                Destroy(_torchHotspot);
            if (_torchLight != null)
                Destroy(_torchLight.gameObject);
            if (_torchSparksObj != null)
                Destroy(_torchSparksObj);
            if (_weldBurnRoot != null)
                Destroy(_weldBurnRoot);
            if (_torchSparkMaterial != null)
                Destroy(_torchSparkMaterial);
            if (_weldScorchMaterial != null)
                Destroy(_weldScorchMaterial);
            if (_weldGlowMaterial != null)
                Destroy(_weldGlowMaterial);
            _torch = null;
            _torchTip = null;
            _torchFlame = null;
            _torchFlameRenderer = null;
            _torchHotspot = null;
            _torchHotspotRenderer = null;
            _torchLight = null;
            _torchLightData = null;
            _torchSparksObj = null;
            _torchSparks = null;
            _torchSparkMaterial = null;
            _weldBurnRoot = null;
            _weldBurnScorch = null;
            _weldBurnGlow = null;
            _weldBurnGlowRenderer = null;
            _weldScorchMaterial = null;
            _weldGlowMaterial = null;
            _weldBurnActive = false;
            _weldBurnFadeStart = 0.0;
        }

        // Every machine, after base.Update and the host's loop: the turn's yaw, the walk phase from the distance this
        // machine's transform covered, then the pose.
        private void UpdatePresentation()
        {
            Type05State state = State;
            double now = ServerNow;
            if (state.Phase == Type05Phase.Turning)
                HoldTurnYaw(state, now);

            Vector3 position = transform.position;
            float yaw = transform.eulerAngles.y;
            float moved = Planar(position - _lastPosition);
            float turned = Mathf.DeltaAngle(_lastYaw, yaw);
            _lastPosition = position;
            _lastYaw = yaw;
            if (_shownLegClip != Type05State.NoClip
                && (state.Phase != Type05Phase.Walking || state.Clip != _shownLegClip || state.ClipStartTime != _shownLegStart))
            {
                // The walk this machine showed has ended; _walkPhase is still the phase it showed last frame.
                _walkExit = new Type05WalkExit(state.ClipStartTime, _shownLegClip, _walkPhase);
                _shownLegClip = Type05State.NoClip;
            }

            if (state.Phase == Type05Phase.Walking)
                AdvanceWalkPhase(state, now, moved, turned);

            PoseAnimator(state, now);
            UpdateTorchVfx(state);
        }

        // The turn clips do not keep the turn, so the transform turns over the clip; vanilla's yaw lerp holds the yaw.
        // On the owner vanilla's previous yaw follows too, so it sends no yaw every 6 degrees of the clip, except while
        // a forced send still waits for base.Update to send it. Vanilla compares the previous yaw with the transform's
        // 0-to-360 yaw without wrapping, so the yaw handed to it is wrapped the same way.
        private void HoldTurnYaw(in Type05State state, double now)
        {
            float elapsed = (float)Math.Max(0.0, now - state.ClipStartTime);
            float yaw = Type05TurnPlan.YawAt(state.TurnYaw, state.TurnStep, elapsed, Plugin.ClipLengths[state.Clip]);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            VanillaEnemyYaw.Target(this) = yaw;
            if (IsOwner && !_yawSendForced)
                VanillaEnemyYaw.Previous(this) = yaw;
        }

        // A looping walk wraps its phase; a chase start, played once, holds at its last frame and its sound events end
        // with it.
        private void AdvanceWalkPhase(in Type05State state, double now, float moved, float turned)
        {
            bool loops = !Type05ClipPlan.IsChaseStart((Type05Clip)state.Clip);
            if (state.Clip != _shownLegClip || state.ClipStartTime != _shownLegStart)
            {
                // A new leg, or a machine that joined mid-leg: start where the host's anchor has the phase now. An
                // anchor rewrite of the same leg leaves this machine's own count alone.
                _shownLegClip = state.Clip;
                _shownLegStart = state.ClipStartTime;
                _walkPhase = Type05WalkPhase.Predict(state.WalkPhase, state.WalkAnchorTime, state.WalkRate, now, loops);
                BeginWalkAudio(state, _walkPhase);
            }
            else
            {
                float step = Type05WalkPhase.Step(moved, Plugin.WalkStrides[state.Clip], turned, Time.deltaTime, Plugin.ClipLengths[state.Clip]);
                float advanced = Type05WalkPhase.Advance(_walkPhase, step, loops);
                AdvanceWalkAudio(loops ? step : advanced - _walkPhase);
                _walkPhase = advanced;
            }

            _walkPhaseTime = now;
        }

        // Frozen playback: one clip at its time, or the From clip at its time crossfaded into the target clip at the
        // blend's progress, so a machine that joins mid-blend shows the host's pose and one that showed the walk being
        // left blends out of its own walk pose. The animator rests at speed 0 so its own update never advances the pose;
        // at speed 0 a state's length is infinite and a fixed time resolves to normalized 0, so each request runs at
        // speed 1 and is evaluated here with Update(0): once for one clip; twice in a blend, which restarts its
        // crossfade every frame at the blend's progress, one evaluate committing the From clip at its time and the next
        // applying the crossfade from there.
        private void PoseAnimator(in Type05State state, double now)
        {
            if (creatureAnimator == null)
                return;

            Type05ClipSample sample = Type05ClipPlan.Sample(state, now, _walkPhase, Plugin.ClipLengths, _walkExit);
            creatureAnimator.speed = 1f;
            if (sample.Blending)
            {
                creatureAnimator.PlayInFixedTime(ClipStates[(int)sample.From], 0, sample.FromTime);
                creatureAnimator.Update(0f);
                creatureAnimator.CrossFadeInFixedTime(ClipStates[(int)sample.To], sample.BlendSeconds, 0, sample.ToTime, sample.BlendProgress);
            }
            else
            {
                creatureAnimator.PlayInFixedTime(ClipStates[(int)sample.To], 0, sample.ToTime);
            }

            creatureAnimator.Update(0f);
            creatureAnimator.speed = 0f;
        }

        // Every machine, after the animator has posed the clip: the head look, then the scan from the posed scanner.
        private void LateUpdate()
        {
            LookAtTarget();
            UpdateScan();
        }

        // Turns bone_head toward the look target on top of the clip's head. At weight 0 the clip's head stays as it is.
        private void LookAtTarget()
        {
            if (_headBone == null || eye == null)
                return;

            Type05State state = State;
            bool look = state.HasLookTarget && Type05HeadLook.ClipAllowsLook((Type05Clip)state.Clip);
            _lookWeight = Type05HeadLook.StepWeight(_lookWeight, look, Time.deltaTime);
            if (_lookWeight <= 0f)
            {
                _lookTrack = default;
                return;
            }

            double now = Time.timeAsDouble;
            Vector3 origin = eye.position;
            Vector3 forward = eye.forward;
            if (look)
            {
                Type05Point current = _lookTrack.HasTarget ? _lookTrack.Point(now) : ToPoint(origin + forward * LookStartReach);
                _lookTrack.Retarget(new Type05Point(state.LookX, state.LookY, state.LookZ), current, now);
            }

            // A weight above 0 means the look was enabled since the track was last cleared, so the track has a target.
            Vector3 toPoint = ToVector(_lookTrack.Point(now)) - origin;
            Vector3 axis = Vector3.Cross(forward, toPoint);
            if (axis.sqrMagnitude < MinLookAxis)
                return;

            float correction = Type05HeadLook.CorrectionAngle(Vector3.Angle(forward, toPoint), _lookWeight);
            _headBone.rotation = Quaternion.AngleAxis(correction, axis.normalized) * _headBone.rotation;
        }
    }
}
