using System;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>
    /// The Type-05 robot. On spawn the host makes it the mind, waking at a dormant body, standing in a held
    /// body's place or rising where it spawned, or a declined spawn that removes itself (Type05AI.Bodies);
    /// its whole state is one host-written NetworkVariable (Type05AI.State). Awake, the host walks it through
    /// a work loop of stops with its NavMeshAgent (Type05AI.Motion), the host's position sends and vanilla's yaw
    /// sends carry the movement, and every machine poses it from the state and its own movement (Type05AI.Presentation).
    /// Awake, its host sight glimpses and verifies players and leads it to investigate (Type05AI.Senses), to hunt a
    /// player along their trail (Type05AI.Hunt) and to search where it lost them (Type05AI.Search), under its head lamp
    /// (Type05AI.Lamp); the hunted player's own machine raises their fear. A host director paces it: it sends the working
    /// robot to search near a quiet player, draws it away from a player it pressed long enough and has it revisit
    /// searches that ran out (Type05AI.Director). In reach of the hunted player the host catches
    /// them: a slap, or a grab that holds them in the robot's hand, turns to a clear lane and throws them, the flight
    /// flown by the victim's own machine (Type05AI.Catch, Type05VictimHold). The host takes hits on its chest plate and
    /// reactor, and it flinches, shuts down and reboots in place or, Destructible, falls and dies (Type05AI.Damage);
    /// every machine shows the plate, the loose plate and the sparks (Type05AI.DamagePresentation). The doors it welds
    /// shut or cuts open are host-written records every machine applies (Type05AI.DoorLedger, Type05WeldHold), on the
    /// host's map of the round's doors (Type05DoorMap); the torch shows in its right hand while it works a door.
    /// </summary>
    public sealed partial class Type05AI : EnemyAI
    {
        // Vanilla's Update counts its interval down by the frame time and runs DoAIInterval below zero; held here, no
        // frame reaches it.
        private const float HeldInterval = float.MaxValue;

        private readonly ServerOwnershipGuard _ownership = new ServerOwnershipGuard();
        // Host: the rule time of the next position send.
        private double _positionSendAt;

        /// <summary>True when verbose diagnostic logging (per-footstep, cue, leg, state, light) is enabled in config.</summary>
        internal static bool VerboseLog => Plugin.ModConfig != null && Plugin.ModConfig.DebugLogging.Value;

        public override void Awake()
        {
            base.Awake();
            AwakeDoorLedger();
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            OnNetworkSpawnBodies();
            // A declined forced spawn despawns in Start(); skip heavy lamp/scan/torch/audio/blood allocations.
            if (_declined)
                return;
            OnNetworkSpawnDamage();
            OnNetworkSpawnBlood();
            OnNetworkSpawnPersonality();
            OnNetworkSpawnLamp();
            OnNetworkSpawnScan();
            OnNetworkSpawnTorch();
            OnNetworkSpawnDoorLedger();
            OnNetworkSpawnState();
            OnNetworkSpawnAudio();
            OnNetworkSpawnCatch();
            if (IsServer)
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] motion interval robot {NetworkObjectId} at {RuleNow:F3} vanilla interval off; position sent every {AIIntervalTime:F2} s"));
        }

        public override void OnNetworkDespawn()
        {
            ReleaseCatchHere("despawn");
            DisposeScan("despawn");
            OnNetworkDespawnDoors();
            OnNetworkDespawnDoorLedger();
            OnNetworkDespawnTorch();
            DropDirector();
            OnNetworkDespawnHandover();
            OnNetworkDespawnPossession();
            OnNetworkDespawnDamage();
            ReleaseBlood("despawn");
            OnNetworkDespawnAudio();
            OnNetworkDespawnState();
            OnNetworkDespawnSenses();
            OnNetworkDespawnPersonality();
            OnNetworkDespawnLamp();
            OnNetworkDespawnBodies();
            // Out of this machine's robots now, so every feed on its eye goes back to its body's Head before the object dies.
            Type05CctvBridge.OnRobotChanged();
            base.OnNetworkDespawn();
        }

        // A destroy without a despawn (a scene unload) still releases the scan's player, light and texture, this
        // machine's held victim, the welds and seal guards it shows, the torch and weld materials, and the blood's
        // textures, prints and drops, and drops the director.
        public override void OnDestroy()
        {
            ReleaseCatchHere("destroy");
            DisposeScan("destroy");
            ReleaseDoorsHere("destroy");
            OnNetworkDespawnTorch();
            DropDirector();
            CleanupLoosePlates(log: false);
            ReleaseBlood("destroy");
            OnNetworkDespawnPossession();
            base.OnDestroy();
        }

        public override void Start()
        {
            base.Start();
            // The host never runs vanilla's interval (Update); a client that owns the robot until the host takes it back
            // runs it, and sets no destination.
            moveTowardsDestination = false;
            movingTowardsTargetPlayer = false;
            StartPresentation();
            StartBodies();
        }

        public override void Update()
        {
            _ownership.Ensure(this, Plugin.Log);
            // The host holds vanilla's interval off for the robot's whole spawned life, dormant included: no DoAIInterval
            // and no patch on it steers the robot.
            if (IsServer)
                VanillaInterval(this) = HeldInterval;
            // On the host a change of vanilla's previous yaw across base.Update is one rotation message it sent.
            float previousYaw = VanillaEnemyYaw.Previous(this);
            base.Update();
            if (IsServer)
            {
                SendPosition();
                if (VanillaEnemyYaw.Previous(this) != previousYaw)
                    CountRotationMessage();
                if (!IsAfterlifePossessed)
                    UpdateDirector();
            }

            UpdateVoice();
            UpdateMotion();
            UpdatePresentation();
            UpdateBlood();
            UpdateDamagePresentation();
            UpdateAudio();
            UpdateDoorLedger();
            UpdateFear();
        }

        // Host: the position send vanilla's interval made, every AIIntervalTime under its gates (the owner, alive, out of
        // a special animation); SyncPositionToClients sends only past updatePositionThreshold.
        private void SendPosition()
        {
            double ruleNow = RuleNow;
            if (IsAfterlifePossessed || !IsOwner || isEnemyDead || inSpecialAnimation || ruleNow < _positionSendAt)
                return;

            _positionSendAt = ruleNow + AIIntervalTime;
            SyncPositionToClients();
        }
    }
}
