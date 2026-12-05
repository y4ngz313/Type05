using System;
using UnityEngine;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.Video;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // This machine's scan: none, the decoder preparing, its one seek in flight, or playing.
        private enum ScanStage : byte
        {
            None,
            Preparing,
            Seeking,
            Playing,
        }

        private const string ScannerName = "scanner";

        // The texture the decoder draws and the light projects: square, as the movies are.
        private const int ScanTextureSize = 512;

        // Below this squared distance in metres the aim point sits on the scanner and gives the light no direction.
        private const float MinScanAimSqr = 1e-6f;

        private static readonly string[] ScanMoviePaths =
        {
            "Assets/Y4NGZ/Type05/Source/Video/scan_movie_1.webm",
            "Assets/Y4NGZ/Type05/Source/Video/scan_movie_2.webm",
        };

        private const string ScanBeamPrefabPath = "Assets/Y4NGZ/Type05/Prefabs/Vfx/Type05_ScanBeam.prefab";
        private const string ScanFlarePrefabPath = "Assets/Y4NGZ/Type05/Prefabs/Vfx/Type05_ScanFlare.prefab";

        private static readonly int ScanColorId = Shader.PropertyToID("_Color");
        private static readonly int ScanAlphaScaleId = Shader.PropertyToID("_AlphaScale");
        private static MaterialPropertyBlock _scanMpb;

        private static readonly Color ScanColor = new Color32(Type05ScanPlan.Red, Type05ScanPlan.Green, Type05ScanPlan.Blue, 255);
        private static readonly Color SearchScanColor = new Color32(Type05ScanPlan.SearchRed, Type05ScanPlan.SearchGreen, Type05ScanPlan.SearchBlue, 255);

        // The movies and VFX prefabs, loaded once from the bundle; entries stay null when the bundle lacks them.
        private static VideoClip[] _scanClips;
        private static GameObject _scanBeamPrefab;
        private static GameObject _scanFlarePrefab;
        private static bool _scanVfxLoaded;

        // Every machine, from spawn to despawn, when both movies and the scanner exist.
        private Transform _scanner;
        private Light _scanLight;
        private HDAdditionalLightData _scanLightData;
        private Light _scanSourceLight;
        private HDAdditionalLightData _scanSourceLightData;
        private GameObject _scanBeam;
        private Renderer _scanBeamRenderer;
        private GameObject _scanFlare;
        private Renderer _scanFlareRenderer;
        private RenderTexture _scanTexture;
        private float _scanCurrentRange;
        private float _scanCurrentAngle;
        private float _scanCurrentFlareScale;

        // The shown scan's decoder, one per scan on the light's object, from its begin to its stop. A stopped scan's
        // decoder loses its handlers before it stops, so no late callback of it reaches a later scan.
        private VideoPlayer _scanPlayer;

        // The scan this machine saw last, begun or passed over; while a stage runs, the one it shows.
        private Type05ScanKey _scan;
        private ScanStage _scanStage;

        // The shown scan's last decoded frame (-1 before one), its cookie refreshes, its visible line and its samples.
        private long _scanFrame;
        private int _scanCookieUpdates;
        private bool _scanVisibleLogged;
        private int _scanSamples;

        // Every machine: the projector, a square spot light at the scanner whose cookie is the texture each scan's
        // decoder draws into; each scan sets its mode's colour, angle, reach and brightness. It starts off; the state and
        // the server clock light it (UpdateScan). It is untagged, so it is never one of RoundManager.allPoweredLights,
        // which vanilla fills from objects tagged PoweredLight, and the host's ambient light never counts it.
        private void OnNetworkSpawnScan()
        {
            VideoClip[] clips = ScanClips();
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] == null)
                {
                    LogScanFailure(Type05ScanPlan.Key(State), "assets", "missing " + ScanMoviePaths[i]);
                    return;
                }
            }

            Transform scanner = PrefabPrep.FindChildRecursive(transform, ScannerName);
            if (scanner == null)
            {
                LogScanFailure(Type05ScanPlan.Key(State), "attachment", "no " + ScannerName + " under the robot");
                return;
            }

            _scanTexture = new RenderTexture(ScanTextureSize, ScanTextureSize, 0, RenderTextureFormat.ARGB32)
            {
                name = "Type05ScanCookie",
                useMipMap = false,
                wrapMode = TextureWrapMode.Clamp,
            };
            _scanTexture.Create();

            GameObject projector = new GameObject("Type05ScanLight");
            projector.transform.SetParent(scanner, false);
            _scanLight = projector.AddComponent<Light>();
            _scanLight.type = LightType.Spot;
            _scanLight.shadows = LightShadows.Soft;
            _scanLight.enabled = false;
            _scanLightData = projector.AddComponent<HDAdditionalLightData>();
            _scanLightData.spotLightShape = SpotLightShape.Pyramid;
            _scanLightData.aspectRatio = 1f;
            _scanLightData.enableSpotReflector = true;
            _scanLightData.EnableShadows(true);
            _scanLightData.shadowNearPlane = Type05ScanPlan.ShadowNearPlaneMetres;
            _scanLightData.volumetricDimmer = Type05ScanPlan.VerifyVolumetricDimmer;
            _scanLightData.SetCookie(_scanTexture);

            GameObject emitter = new GameObject("Type05ScanEmitterLight");
            emitter.transform.SetParent(projector.transform, false);
            emitter.transform.localPosition = new Vector3(0f, 0f, 0.08f);
            _scanSourceLight = emitter.AddComponent<Light>();
            _scanSourceLight.type = LightType.Point;
            _scanSourceLight.color = ScanColor;
            _scanSourceLight.shadows = LightShadows.None;
            _scanSourceLight.enabled = false;
            _scanSourceLightData = emitter.AddComponent<HDAdditionalLightData>();
            _scanSourceLightData.SetColor(ScanColor);
            _scanSourceLightData.SetRange(Type05ScanPlan.SourceLightRangeMetres);
            _scanSourceLightData.SetIntensity(Type05ScanPlan.VerifySourceLumens, LightUnit.Lumen);
            _scanSourceLightData.EnableShadows(false);
            _scanSourceLightData.volumetricDimmer = 0f;

            LoadScanVfxPrefabs();
            if (_scanBeamPrefab != null)
            {
                _scanBeam = Instantiate(_scanBeamPrefab, projector.transform, false);
                _scanBeam.name = "Type05ScanBeam";
                _scanBeam.transform.localPosition = Vector3.zero;
                _scanBeam.transform.localRotation = Quaternion.identity;
                _scanBeamRenderer = _scanBeam.GetComponent<Renderer>();
                _scanBeam.SetActive(false);
            }

            if (_scanFlarePrefab != null)
            {
                _scanFlare = Instantiate(_scanFlarePrefab, projector.transform, false);
                _scanFlare.name = "Type05ScanFlare";
                _scanFlare.transform.localPosition = new Vector3(0f, 0f, 0.04f);
                _scanFlare.transform.localRotation = Quaternion.identity;
                _scanFlareRenderer = _scanFlare.GetComponent<Renderer>();
                _scanFlare.SetActive(false);
            }

            _scanner = scanner;
        }

        private static void LoadScanVfxPrefabs()
        {
            if (_scanVfxLoaded)
                return;

            _scanVfxLoaded = true;
            if (Plugin.ModAssets == null)
                return;

            _scanBeamPrefab = Plugin.ModAssets.LoadAsset<GameObject>(ScanBeamPrefabPath);
            _scanFlarePrefab = Plugin.ModAssets.LoadAsset<GameObject>(ScanFlarePrefabPath);
            if (_scanBeamPrefab == null || _scanFlarePrefab == null)
                Plugin.Log.LogWarning($"[Type05] scan VFX prefabs missing in bundle: beam={_scanBeamPrefab != null}, flare={_scanFlarePrefab != null}");
        }

        // The two movies, loaded from the bundle at the first robot's spawn; each one found logs its properties.
        private static VideoClip[] ScanClips()
        {
            if (_scanClips != null)
                return _scanClips;

            _scanClips = new VideoClip[Type05ScanPlan.MovieCount];
            for (int i = 0; i < _scanClips.Length; i++)
            {
                VideoClip clip = Plugin.ModAssets != null ? Plugin.ModAssets.LoadAsset<VideoClip>(ScanMoviePaths[i]) : null;
                _scanClips[i] = clip;
                if (clip != null)
                {
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] scan assets movie {i + 1} name {clip.name} size {clip.width}x{clip.height} frames {clip.frameCount} fps {clip.frameRate:F6} length {clip.length:F6} audio tracks {clip.audioTrackCount}"));
                }
            }

            return _scanClips;
        }

        // Every machine, after the head look: a new scan the state holds begins while it shows (a machine that joins
        // mid-scan begins at its first frame), the shown one follows the server clock, and one that no longer shows
        // stops. A scan ends at its mode's window by this clock check: no state write marks it.
        private void UpdateScan()
        {
            if (_scanLight == null)
                return;

            Type05State state = State;
            if (_scanStage == ScanStage.None && Type05ScanPlan.Mode(state) == Type05ScanMode.None)
                return;

            double now = ServerNow;
            bool spawned = IsSpawned;
            bool shows = Type05ScanPlan.MovieTime(state, spawned, now, out double movieTime);
            bool same = Type05ScanPlan.SameScan(state, _scan);
            if (_scanStage != ScanStage.None)
            {
                if (same && shows)
                {
                    ShowScan(state, now, movieTime);
                    return;
                }

                StopScan(Type05ScanPlan.EndReason(state, spawned, now, _scan), now);
            }

            // A scan is begun at most once. One whose start this machine's clock has not reached waits for it; one past
            // its window is passed over, so no movie that cannot show is prepared.
            if (same || Type05ScanPlan.Ahead(state, spawned, now))
                return;

            _scan = Type05ScanPlan.Key(state);
            if (shows)
                BeginScan(state, now, movieTime);
        }

        // A decoder of its own for the scan, drawing its movie into the robot's texture, silent and on the external
        // clock, and the light set to the scan's mode.
        private void BeginScan(in Type05State state, double now, double movieTime)
        {
            _scanPlayer = _scanLight.gameObject.AddComponent<VideoPlayer>();
            _scanPlayer.playOnAwake = false;
            _scanPlayer.source = VideoSource.VideoClip;
            _scanPlayer.clip = _scanClips[_scan.Movie - 1];
            _scanPlayer.renderMode = VideoRenderMode.RenderTexture;
            _scanPlayer.targetTexture = _scanTexture;
            _scanPlayer.audioOutputMode = VideoAudioOutputMode.None;
            _scanPlayer.isLooping = false;
            _scanPlayer.skipOnDrop = true;
            _scanPlayer.waitForFirstFrame = true;
            _scanPlayer.sendFrameReadyEvents = true;
            _scanPlayer.timeReference = VideoTimeReference.ExternalTime;
            _scanPlayer.aspectRatio = VideoAspectRatio.Stretch;
            _scanPlayer.prepareCompleted += OnScanPrepared;
            _scanPlayer.seekCompleted += OnScanSeeked;
            _scanPlayer.frameReady += OnScanFrame;
            _scanPlayer.errorReceived += OnScanError;
            bool search = _scan.Mode == Type05ScanMode.Search;
            Color color = search ? SearchScanColor : ScanColor;
            float angle = search ? Type05ScanPlan.SearchSpotAngle : Type05ScanPlan.SpotAngle;
            float range = search ? Type05ScanPlan.SearchRangeMetres : Type05ScanPlan.RangeMetres;
            _scanCurrentAngle = angle;
            _scanCurrentRange = range;
            _scanCurrentFlareScale = search ? Type05ScanPlan.SearchFlareScale : Type05ScanPlan.VerifyFlareScale;

            _scanLight.color = color;
            _scanLightData.SetColor(color);
            _scanLightData.SetSpotAngle(angle);
            _scanLightData.SetRange(range);
            _scanLightData.SetIntensity(state.ScanBrightness * Type05ScanPlan.LumensPerBrightness, LightUnit.Lumen);
            _scanLightData.volumetricDimmer = search ? Type05ScanPlan.SearchVolumetricDimmer : Type05ScanPlan.VerifyVolumetricDimmer;

            if (_scanSourceLight != null && _scanSourceLightData != null)
            {
                _scanSourceLight.color = color;
                _scanSourceLightData.SetColor(color);
                _scanSourceLightData.SetIntensity(search ? Type05ScanPlan.SearchSourceLumens : Type05ScanPlan.VerifySourceLumens, LightUnit.Lumen);
            }

            ApplyScanVfxStyle(color, state.ScanBrightness, search);
            _scanFrame = -1;
            _scanCookieUpdates = 0;
            _scanVisibleLogged = false;
            _scanSamples = Type05ScanPlan.SamplesDue(movieTime);
            _scanStage = ScanStage.Preparing;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] scan begin robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {movieTime:F3} movie {_scan.Movie} aim ({state.LookX:F3}, {state.LookY:F3}, {state.LookZ:F3}) origin scanner brightness {state.ScanBrightness:F3}"));
            _scanPlayer.Prepare();
        }

        // The shown scan this frame: the decoder's clock once it plays, then the light on the scanner facing the aim
        // point, lit only on a decoded frame in step with the clock. Its direction comes from the aim point, never from
        // the scanner's own axes.
        private void ShowScan(in Type05State state, double now, double movieTime)
        {
            if (_scanStage != ScanStage.Preparing)
                _scanPlayer.externalReferenceTime = movieTime;

            Vector3 aim = new Vector3(state.LookX, state.LookY, state.LookZ) - _scanner.position;
            bool aimed = aim.sqrMagnitude >= MinScanAimSqr;
            if (aimed)
                _scanLight.transform.rotation = Quaternion.LookRotation(aim, transform.up);
            bool visible = aimed && Type05ScanPlan.InStep(_scanFrame, movieTime);
            if (_scanLight.enabled != visible)
                SetScanVisualsActive(visible);
            if (visible)
                UpdateScanBeamAndFlare();

            long desired = Type05ScanPlan.Frame(movieTime);
            if (visible && !_scanVisibleLogged)
            {
                _scanVisibleLogged = true;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] scan visible robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {movieTime:F3} desired frame {desired} actual frame {_scanFrame} video time {_scanPlayer.time:F6}"));
            }

            int due = Type05ScanPlan.SamplesDue(movieTime);
            if (due > _scanSamples)
            {
                _scanSamples = due;
                bool lamp = _lamp != null && _lamp.enabled;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] scan sample robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {movieTime:F3} movie {_scan.Movie} desired frame {desired} actual frame {_scanFrame} error {_scanPlayer.time - movieTime:F6} cookie updates {_scanCookieUpdates} aim ({state.LookX:F3}, {state.LookY:F3}, {state.LookZ:F3}) lamp {(lamp ? "on" : "off")}"));
            }
        }

        // Ends the shown scan: the light goes off and its decoder is retired, handlers first, then stopped, off the
        // texture and destroyed; the texture stays the robot's.
        private void StopScan(string reason, double now)
        {
            if (_scanStage == ScanStage.None)
                return;

            _scanStage = ScanStage.None;
            SetScanVisualsActive(false);
            VideoPlayer player = _scanPlayer;
            if (player != null)
            {
                player.prepareCompleted -= OnScanPrepared;
                player.seekCompleted -= OnScanSeeked;
                player.frameReady -= OnScanFrame;
                player.errorReceived -= OnScanError;
                player.Stop();
                player.targetTexture = null;
                Destroy(player);
            }

            _scanPlayer = null;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] scan off robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {now - _scan.Start:F3} reason {reason}"));
        }

        // The decoder is ready: one seek to the movie time now, not the time the prepare began, then play on the clock.
        private void OnScanPrepared(VideoPlayer source)
        {
            if (source != _scanPlayer || _scanStage != ScanStage.Preparing)
                return;

            double now = ServerNow;
            if (!ScanProceeds(now, out double movieTime))
            {
                ExpireScan("prepare", now);
                return;
            }

            bool canSeek = source.canSetTime;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] scan prepared robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {movieTime:F3} canSeek {Flag(canSeek)}"));
            if (!canSeek)
            {
                FailScan("seek", "the decoder cannot set its time", now);
                return;
            }

            _scanStage = ScanStage.Seeking;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] scan seek robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {movieTime:F3} requested {movieTime:F6}"));
            source.time = movieTime;
            source.externalReferenceTime = movieTime;
            source.Play();
        }

        // The one seek landed; later drift is the external clock's to correct, so the time is never written again.
        private void OnScanSeeked(VideoPlayer source)
        {
            if (source != _scanPlayer || _scanStage != ScanStage.Seeking)
                return;

            double now = ServerNow;
            if (!ScanProceeds(now, out _))
            {
                ExpireScan("seek", now);
                return;
            }

            _scanStage = ScanStage.Playing;
        }

        // A decoded frame: the cookie takes it, since HDRP does not refresh a changed RenderTexture cookie on its own.
        private void OnScanFrame(VideoPlayer source, long frameIdx)
        {
            if (source != _scanPlayer || (_scanStage != ScanStage.Seeking && _scanStage != ScanStage.Playing))
                return;

            double now = ServerNow;
            if (!ScanProceeds(now, out _))
            {
                ExpireScan("frame", now);
                return;
            }

            _scanTexture.IncrementUpdateCount();
            _scanCookieUpdates++;
            _scanFrame = frameIdx;
        }

        private void OnScanError(VideoPlayer source, string message)
        {
            if (source != _scanPlayer || _scanStage == ScanStage.None)
                return;

            FailScan("decode", message, ServerNow);
        }

        // A decoder callback acts only for the scan this machine shows (its mode, start and movie), while the current
        // state still shows it.
        private bool ScanProceeds(double now, out double movieTime)
        {
            return Type05ScanPlan.Proceeds(State, IsSpawned, now, _scan, out movieTime);
        }

        private void ExpireScan(string stage, double now)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] scan expired robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(_scan.Mode)} start {_scan.Start:R} now {now:F3} elapsed {now - _scan.Start:F3} stage {stage}"));
            StopScan(Type05ScanPlan.EndReason(State, IsSpawned, now, _scan), now);
        }

        private void FailScan(string stage, string detail, double now)
        {
            LogScanFailure(_scan, stage, detail);
            StopScan("failure", now);
        }

        private void LogScanFailure(in Type05ScanKey scan, string stage, string detail)
        {
            Plugin.Log.LogWarning(FormattableString.Invariant(
                $"[Type05] scan failure robot {NetworkObjectId} mode {Type05ScanPlan.ModeName(scan.Mode)} start {scan.Start:R} stage {stage} detail {detail}"));
        }

        // Despawn and destroy, safe to run twice: a running scan stops and retires its decoder (its callbacks detached),
        // the light lets go of the texture and is destroyed, and the texture is released.
        private void DisposeScan(string reason)
        {
            bool stopped = _scanPlayer != null;
            if (_scanStage != ScanStage.None)
                StopScan(reason, ServerNow);

            bool lightDestroyed = _scanLight != null;
            if (lightDestroyed)
            {
                _scanLight.cookie = null;
                Destroy(_scanLight.gameObject);
            }

            bool released = _scanTexture != null;
            if (released)
            {
                _scanTexture.Release();
                Destroy(_scanTexture);
            }

            _scanner = null;
            _scanLight = null;
            _scanLightData = null;
            _scanSourceLight = null;
            _scanSourceLightData = null;
            _scanBeam = null;
            _scanBeamRenderer = null;
            _scanFlare = null;
            _scanFlareRenderer = null;
            _scanTexture = null;
            _scan = default;
            if (stopped || released || lightDestroyed)
            {
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] scan disposed robot {NetworkObjectId} player stopped {Flag(stopped)} callbacks detached {Flag(stopped)} render texture released {Flag(released)} light destroyed {Flag(lightDestroyed)}"));
            }
        }

        private void ApplyScanVfxStyle(Color color, float brightness, bool search)
        {
            if (_scanMpb == null)
                _scanMpb = new MaterialPropertyBlock();

            float hdrGain = Mathf.Clamp(brightness / (search ? 4.0f : 2.5f), 0.4f, 2.2f);
            Color beamColor = new Color(color.r * hdrGain, color.g * hdrGain, color.b * hdrGain, 1f);
            if (_scanBeamRenderer != null)
            {
                _scanBeamRenderer.GetPropertyBlock(_scanMpb);
                _scanMpb.SetColor(ScanColorId, beamColor);
                _scanMpb.SetFloat(ScanAlphaScaleId, search ? 0.58f : 0.75f);
                _scanBeamRenderer.SetPropertyBlock(_scanMpb);
            }

            if (_scanFlareRenderer != null)
            {
                _scanFlareRenderer.GetPropertyBlock(_scanMpb);
                _scanMpb.SetColor(ScanColorId, beamColor);
                _scanFlareRenderer.SetPropertyBlock(_scanMpb);
            }
        }

        private void SetScanVisualsActive(bool active)
        {
            if (_scanLight != null)
                _scanLight.enabled = active;
            if (_scanSourceLight != null)
                _scanSourceLight.enabled = active;
            if (_scanBeam != null && _scanBeam.activeSelf != active)
                _scanBeam.SetActive(active);
            if (_scanFlare != null && _scanFlare.activeSelf != active)
                _scanFlare.SetActive(active);
        }

        // Clips the volumetric beam frustum cleanly against level geometry along the scan axis and billboards the
        // emitter lens flare toward the local player's camera.
        private void UpdateScanBeamAndFlare()
        {
            if (_scanBeam != null && _scanLight != null)
            {
                float length = _scanCurrentRange;
                StartOfRound round = StartOfRound.Instance;
                if (round != null && Physics.Raycast(_scanLight.transform.position, _scanLight.transform.forward,
                        out RaycastHit hit, _scanCurrentRange, round.collidersAndRoomMaskAndDefault, QueryTriggerInteraction.Ignore))
                {
                    length = Mathf.Clamp(hit.distance + 0.05f, Type05ScanPlan.MinBeamLengthMetres, _scanCurrentRange);
                }

                float halfSpan = Type05ScanPlan.BeamHalfSpan(length, _scanCurrentAngle);
                _scanBeam.transform.localScale = new Vector3(halfSpan, halfSpan, length);
            }

            if (_scanFlare != null)
            {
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
                    Vector3 toCam = cam.position - _scanFlare.transform.position;
                    if (toCam.sqrMagnitude > MinScanAimSqr)
                        _scanFlare.transform.rotation = Quaternion.LookRotation(toCam, cam.up);
                }

                float pulse = 1f + 0.06f * Mathf.Sin(Time.time * 14f);
                _scanFlare.transform.localScale = Vector3.one * (_scanCurrentFlareScale * pulse);
            }
        }
    }
}
