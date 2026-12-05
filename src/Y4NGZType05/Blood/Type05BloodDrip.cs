using UnityEngine;
using UnityEngine.Rendering;

namespace Y4NGZType05
{
    /// <summary>
    /// One robot's blood drip on this machine: a world-space ParticleSystem with no emission of its own, fed one drop at
    /// a time from the two left-hand attachments in turn while the drip runs. A drop falls, shrinks and dies on the floor.
    /// </summary>
    internal sealed class Type05BloodDrip
    {
        private const int MaxDrops = 64;

        private static readonly Color32 DropColor = new Color32(120, 7, 5, 245);

        private readonly ulong _robot;
        private GameObject _object;
        private ParticleSystem _system;
        private ParticleSystem.EmitParams _emit;
        private double _next;
        private bool _live;
        private bool _second;

        /// <summary>The drops falling.</summary>
        public int ActiveDrops => _system != null ? _system.particleCount : 0;

        public Type05BloodDrip(ulong robot)
        {
            _robot = robot;
            _object = new GameObject("Type05BloodDrops");
            _object.SetActive(false);
            _system = _object.AddComponent<ParticleSystem>();

            ParticleSystem.MainModule main = _system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = MaxDrops;
            main.startLifetime = Type05BloodTuning.DropLifetime;
            float gravity = -Physics.gravity.y;
            main.gravityModifier = gravity > 0f ? Type05BloodTuning.DropGravity / gravity : 0f;

            ParticleSystem.EmissionModule emission = _system.emission;
            emission.enabled = false;

            ParticleSystem.SizeOverLifetimeModule size = _system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f,
                AnimationCurve.Linear(0f, 1f, 1f, Type05BloodTuning.DropEndSize / Type05BloodTuning.DropStartSize));

            ParticleSystem.CollisionModule collision = _system.collision;
            collision.enabled = true;
            collision.type = ParticleSystemCollisionType.World;
            collision.mode = ParticleSystemCollisionMode.Collision3D;
            collision.quality = ParticleSystemCollisionQuality.Low;
            collision.lifetimeLoss = 1f;
            collision.bounce = 0f;
            if (StartOfRound.Instance != null)
                collision.collidesWith = StartOfRound.Instance.collidersAndRoomMaskAndDefault;

            ParticleSystemRenderer renderer = _object.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.sharedMaterial = Type05BloodAssets.DropMaterial;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            _object.SetActive(true);
        }

        /// <summary>
        /// While the drip runs at now, one drop each interval from a, then b, in turn, falling with part of velocity;
        /// logs the drip's start and stop.
        /// </summary>
        public void Tick(double now, double killAt, bool awake, Vector3 velocity, Transform a, Transform b)
        {
            if (_system == null)
                return;

            bool live = Type05BloodRules.DripLive(killAt, now, awake);
            if (live != _live)
            {
                _live = live;
                _next = now;
                Plugin.Log.LogInfo($"[Type05] blood-drip robot={_robot} {(live ? "start" : "stop")}");
            }

            if (!live || now < _next)
                return;

            _emit.position = (_second ? b : a).position;
            _emit.velocity = velocity * Type05BloodTuning.DropInheritVelocity + Vector3.down * Type05BloodTuning.DropFallSpeed;
            _emit.startSize = Type05BloodTuning.DropStartSize;
            _emit.startColor = DropColor;
            _second = !_second;
            if (!_system.isPlaying)
                _system.Play(false);
            _system.Emit(_emit, 1);
            _next = now + Type05BloodRules.DripInterval(now - killAt);
        }

        /// <summary>Destroys the drop system; a second call does nothing.</summary>
        public void Release()
        {
            if (_object != null)
                Object.Destroy(_object);
            _object = null;
            _system = null;
        }
    }
}
