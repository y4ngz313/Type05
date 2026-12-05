namespace Y4NGZType05
{
    /// <summary>
    /// The damage's authored numbers and the defaults and bounds of its config keys. Distances and speeds are the
    /// addon's units (u) converted at 0.0254 m per unit; health and damage are the addon's divided by 10, one Lethal
    /// Company force per 10 addon damage. Times are seconds.
    /// </summary>
    internal static class Type05DamageTuning
    {
        /// <summary>ReactorHealth: the addon's 160 reactor health.</summary>
        public const float DefaultReactorHealth = 16f;
        public const float MinReactorHealth = 0.1f;
        public const float MaxReactorHealth = 1000f;

        /// <summary>PlateHealth: the addon's 60 chest plate health; 0 is no plate.</summary>
        public const float DefaultPlateHealth = 6f;
        public const float MinPlateHealth = 0f;
        public const float MaxPlateHealth = 1000f;

        /// <summary>Armour: the share, 0.08, of a hit off the chest that reaches the reactor.</summary>
        public const float DefaultArmour = 0.08f;
        public const float MinArmour = 0f;
        public const float MaxArmour = 1f;

        /// <summary>PlateDebris: the broken plate drops as a loose part.</summary>
        public const bool DefaultPlateDebris = true;

        /// <summary>HurtAnimations: a hit can make it flinch.</summary>
        public const bool DefaultHurtAnimations = true;

        /// <summary>ElectricalFault: the core sparks while it shuts down or dies.</summary>
        public const bool DefaultElectricalFault = true;

        /// <summary>RecoverySeconds: 8 s from the reactor running out to the reboot, the shutdown clip included.</summary>
        public const float DefaultRecoverySeconds = 8f;
        public const float MinRecoverySeconds = 2f;
        public const float MaxRecoverySeconds = 60f;

        /// <summary>Destructible: off, so it shuts down and reboots rather than dying.</summary>
        public const bool DefaultDestructible = false;

        /// <summary>CorpseLifetimeSeconds: 120 s before a dead body is removed; 0 keeps it.</summary>
        public const float DefaultCorpseLifetimeSeconds = 120f;
        public const float MinCorpseLifetimeSeconds = 0f;
        public const float MaxCorpseLifetimeSeconds = 600f;

        /// <summary>MovementVariants: a stumble while walking cycles the three stumble walks.</summary>
        public const bool DefaultMovementVariants = true;

        /// <summary>A hit ray passing nearer than this to the core hits the chest: the addon's 13 u, strict.</summary>
        public const float CoreRadius = 0.3302f;

        /// <summary>A hit point nearer than this to the head bone flinches the head: the addon's 14 u, strict.</summary>
        public const float HeadRadius = 0.3556f;

        /// <summary>A hit point farther than this from the body centre flinches the body centre: the addon's 160 u.</summary>
        public const float RemoteDistance = 4.064f;

        /// <summary>A hit point below this share of the body height flinches the leg: the addon's 0.42.</summary>
        public const float LegHeightShare = 0.42f;

        /// <summary>A hit point less than this to either side of the body's centre line flinches the body centre: the addon's 3 u.</summary>
        public const float CenterHalfWidth = 0.0762f;

        /// <summary>Faster than this planar speed the robot is moving: the addon's 5 u/s, strict.</summary>
        public const float MovingSpeed = 0.127f;

        /// <summary>A stumble walk carries on at this share of the speed it had: the addon's 0.5.</summary>
        public const float StumbleSpeedShare = 0.5f;

        /// <summary>After a flinch clip ends no new flinch starts for this long: the addon's 3 s.</summary>
        public const float HurtCooldownSeconds = 3f;

        /// <summary>The loose plate leaves forward at the addon's 25 u/s.</summary>
        public const float PlateLaunchForward = 0.635f;

        /// <summary>The loose plate leaves downward at the addon's 15 u/s.</summary>
        public const float PlateLaunchDown = 0.381f;

        /// <summary>The loose plate spins up to the addon's 45 degrees per second on each axis, in radians per second.</summary>
        public const float PlateSpin = 0.7853982f;

        /// <summary>The loose plate's layer: PhysicsObject.</summary>
        public const int LoosePlateLayer = 12;

        /// <summary>The loose plate also collides with MiscLevelGeometry, Terrain, Railing and DecalStickableSurface.</summary>
        public const int LoosePlateIncludeMask = (1 << 24) | (1 << 25) | (1 << 28) | (1 << 29);

        /// <summary>The loose plate never collides with InteractableObject, PlayerRagdoll or Vehicle.</summary>
        public const int LoosePlateExcludeMask = (1 << 9) | (1 << 20) | (1 << 30);

        /// <summary>Spark bursts in shutdown_01, clip seconds inside the addon's electrical window of 0 to 6.228 s.</summary>
        public static readonly float[] ShutdownSparks = { 0f, 1.5f, 3f, 4.5f, 6f };

        /// <summary>Spark bursts in cin_lq_fall_start, clip seconds inside the addon's electrical window of 0.028 to 2.468 s.</summary>
        public static readonly float[] FallStartSparks = { 0.03f, 1.2f, 2.4f };

        /// <summary>Spark bursts in cin_lq_fall_end, clip seconds inside the addon's electrical window of 0 to 0.673 s.</summary>
        public static readonly float[] FallEndSparks = { 0f, 0.6f };
    }
}
