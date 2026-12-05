using System;
using System.Collections.Generic;

namespace Y4NGZType05
{
    /// <summary>The clips the robot plays; Type05State.Clip and FromClip hold (int)Type05Clip or Type05State.NoClip.</summary>
    internal enum Type05Clip : int
    {
        Sleep = 0,
        Wake = 1,
        Idle = 2,
        Walk = 3,
        WalkDeep1 = 4,
        WalkDeep2 = 5,
        WalkChase1 = 6,
        WalkChase2 = 7,
        WalkLeft = 8,
        WalkRight = 9,
        RotateLeft = 10,
        RotateRight = 11,
        Work1 = 12,
        Work2 = 13,
        Work3 = 14,
        HitBodyCenter = 15,
        HitBodyLeft = 16,
        HitBodyRight = 17,
        HitHead = 18,
        HitLeg = 19,
        HitStumbleIdle = 20,
        HitStumbleWalk = 21,
        HitStumbleWalk1 = 22,
        HitStumbleWalk2 = 23,
        Shutdown = 24,
        FallStart = 25,
        FallEnd = 26,
        ChaseStart1 = 27,
        ChaseStart2 = 28,
        GrabThrow = 29,
        GrabLow = 30,
        SlapLeft = 31,
        SlapRight = 32,
        Inspect1 = 33,
        Inspect2 = 34,
        Inspect3 = 35,
        KillGrab = 36,
        Unweld = 37,
        WakeReverse = 38,
    }

    /// <summary>The pose to show: one clip, or a blend From into To, each at its own time in seconds. Not blending, From and To are the one clip at one time.</summary>
    internal readonly struct Type05ClipSample
    {
        public readonly Type05Clip From;
        public readonly float FromTime;
        public readonly Type05Clip To;
        public readonly float ToTime;
        public readonly float BlendSeconds;

        /// <summary>0 to 1 through the blend; 0 when not blending.</summary>
        public readonly float BlendProgress;

        public readonly bool Blending;

        public Type05ClipSample(Type05Clip from, float fromTime, Type05Clip to, float toTime, float blendSeconds, float blendProgress, bool blending)
        {
            From = from;
            FromTime = fromTime;
            To = to;
            ToTime = toTime;
            BlendSeconds = blendSeconds;
            BlendProgress = blendProgress;
            Blending = blending;
        }
    }

    /// <summary>
    /// The walk this machine showed when the phase starting at PhaseStart replaced it: the walk clip and the phase in
    /// cycles it showed last. The default is no walk shown.
    /// </summary>
    internal readonly struct Type05WalkExit
    {
        public readonly double PhaseStart;
        public readonly int Clip;
        public readonly float WalkPhase;

        public Type05WalkExit(double phaseStart, int clip, float walkPhase)
        {
            PhaseStart = phaseStart;
            Clip = clip;
            WalkPhase = walkPhase;
        }
    }

    /// <summary>
    /// What each phase plays and how its state moves between clips; it reads no clock, the caller passes the time in.
    /// Each builder returns a new state. One that starts at a clip's end takes the exact boundary ClipStartTime + length
    /// as start, so repeated frames never drift; one that starts a phase other than Walking or Inspecting clears the look
    /// target.
    /// </summary>
    internal static class Type05ClipPlan
    {
        /// <summary>The number of clips; a clip length table indexed by Type05Clip has this many entries.</summary>
        public const int ClipCount = 39;

        /// <summary>The blend from sleep_01 into the wake clip.</summary>
        public const float WakeBlendSeconds = 0.2f;

        /// <summary>The blend into idle_01.</summary>
        public const float IdleBlendSeconds = 0.25f;

        /// <summary>The blend into a walk or turn clip.</summary>
        public const float MoveBlendSeconds = 0.2f;

        /// <summary>The blend into a work or inspect clip.</summary>
        public const float WorkBlendSeconds = 0.25f;

        /// <summary>The blend into a flinch, the shutdown or a fall clip.</summary>
        public const float DamageBlendSeconds = 0.2f;

        /// <summary>The blend into an attack clip.</summary>
        public const float AttackBlendSeconds = 0.2f;

        // The animator controller state names, which are the clip names, indexed by Type05Clip.
        private static readonly string[] StateNames =
        {
            "sleep_01",
            "wake_agressive",
            "idle_01",
            "walk_01",
            "walk_deep_01",
            "walk_deep_02",
            "walk_chase_01",
            "walk_chase_02",
            "walk_left",
            "walk_right",
            "rotate_left_90_01",
            "rotate_right_90_01",
            "work_01",
            "work_02",
            "work_03",
            "hit_body_center",
            "hit_body_left",
            "hit_body_right",
            "hit_head",
            "hit_leg",
            "hit_stumble_idle",
            "hit_stumble_walk",
            "hit_stumble_walk_01",
            "hit_stumble_walk_02",
            "shutdown_01",
            "cin_lq_fall_start",
            "cin_lq_fall_end",
            "chase_start_01",
            "chase_start_02",
            "attack_grab_throw",
            "attack_grab_vent_01",
            "attack_slap_l",
            "attack_slap_r",
            "inspect_01",
            "inspect_02",
            "inspect_03",
            "attack_kill_grab",
            "unweld_01",
            "wake_01",
        };

        /// <summary>The animator controller state name of a clip.</summary>
        public static string StateName(Type05Clip clip) => StateNames[(int)clip];

        /// <summary>walk_01, every walk variant and the chase starts, each played at a phase that follows the robot's movement.</summary>
        public static bool IsWalk(Type05Clip clip) => (clip >= Type05Clip.Walk && clip <= Type05Clip.WalkRight) || IsChaseStart(clip);

        /// <summary>A chase start: the lunge before a chase gait, played once.</summary>
        public static bool IsChaseStart(Type05Clip clip) => clip == Type05Clip.ChaseStart1 || clip == Type05Clip.ChaseStart2;

        /// <summary>An inspect clip: one of the three a search inspects a place with.</summary>
        public static bool IsInspect(Type05Clip clip) => clip >= Type05Clip.Inspect1 && clip <= Type05Clip.Inspect3;

        /// <summary>
        /// The pose now. Dormant: sleep at 0. Idle: idle looping. Walking: the walk clip at walkPhase of its length.
        /// Waking, Turning, Working, Hurt, Shutdown, Dying, Dead, Attacking and Inspecting: the clip, holding its last
        /// frame. Welding: the unweld clip at UnweldClipTime, which follows the door operation's work clock. A phase
        /// blends from (FromClip, FromTime) over its blend seconds when FromClip is set. Each machine counts
        /// its walk phase from its own movement, so a phase that blends out of the walk this machine showed (walkExit)
        /// starts from that walk's pose as shown here; on the host that is the FromTime it wrote. A machine that did not
        /// show it, such as one that joined mid-blend, takes FromTime. lengths is indexed by Type05Clip.
        /// </summary>
        public static Type05ClipSample Sample(in Type05State state, double now, float walkPhase, IReadOnlyList<float> lengths, in Type05WalkExit walkExit = default)
        {
            Pose(state, now, walkPhase, lengths, out Type05Clip clip, out float time);
            float elapsed = Elapsed(state, now);
            float blend = BlendSeconds(state.Phase);
            if (state.FromClip != Type05State.NoClip && elapsed < blend)
            {
                bool ownWalk = walkExit.Clip == state.FromClip && IsWalk((Type05Clip)walkExit.Clip) && walkExit.PhaseStart == state.ClipStartTime;
                float fromTime = ownWalk ? walkExit.WalkPhase * lengths[walkExit.Clip] : state.FromTime;
                return new Type05ClipSample((Type05Clip)state.FromClip, fromTime, clip, time, blend, elapsed / blend, true);
            }

            return new Type05ClipSample(clip, time, clip, time, 0f, 0f, false);
        }

        /// <summary>The clip and time Sample blends into now; the host passes it on as the next phase's From.</summary>
        public static void Pose(in Type05State state, double now, float walkPhase, IReadOnlyList<float> lengths, out Type05Clip clip, out float time)
        {
            float elapsed = Elapsed(state, now);
            switch (state.Phase)
            {
                case Type05Phase.Waking:
                    clip = Type05Clip.Wake;
                    time = Math.Min(elapsed, lengths[(int)clip]);
                    return;
                case Type05Phase.Idle:
                    clip = Type05Clip.Idle;
                    float idleLength = lengths[(int)clip];
                    time = idleLength > 0f ? elapsed % idleLength : 0f;
                    return;
                case Type05Phase.Walking:
                    clip = (Type05Clip)state.Clip;
                    time = walkPhase * lengths[(int)clip];
                    return;
                case Type05Phase.Turning:
                case Type05Phase.Working:
                case Type05Phase.Inspecting:
                case Type05Phase.Hurt:
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                case Type05Phase.Dead:
                case Type05Phase.Attacking:
                    clip = (Type05Clip)state.Clip;
                    time = Math.Min(elapsed, lengths[(int)clip]);
                    return;
                case Type05Phase.Welding:
                    clip = Type05Clip.Unweld;
                    time = (float)Type05DoorRules.UnweldClipTime(now - state.DoorOpStartTime, state.DoorOpDuration, lengths[(int)clip], state.DoorOpMode);
                    return;
                default:
                    clip = Type05Clip.Sleep;
                    time = 0f;
                    return;
            }
        }

        /// <summary>Sleep at 0 in body's place from now, with no blend.</summary>
        public static Type05State Dormant(Type05State state, double now, int body)
        {
            state.Phase = Type05Phase.Dormant;
            state.Clip = (int)Type05Clip.Sleep;
            state.ClipStartTime = now;
            state.FromClip = Type05State.NoClip;
            state.FromTime = 0f;
            state.BodyIndex = body;
            return ClearLook(state);
        }

        /// <summary>The wake clip from now, blending from sleep_01 at 0.</summary>
        public static Type05State BeginWaking(Type05State state, double now, int body)
        {
            state.Phase = Type05Phase.Waking;
            state.Clip = (int)Type05Clip.Wake;
            state.ClipStartTime = now;
            state.FromClip = (int)Type05Clip.Sleep;
            state.FromTime = 0f;
            state.BodyIndex = body;
            return ClearLook(state);
        }

        /// <summary>The wake clip has played to its end.</summary>
        public static bool WakeDone(in Type05State state, double now, float wakeLength)
        {
            return state.Phase == Type05Phase.Waking && now - state.ClipStartTime >= wakeLength;
        }

        /// <summary>Idle from start, blending from fromClip at fromTime.</summary>
        public static Type05State BeginIdle(Type05State state, double start, Type05Clip fromClip, float fromTime)
        {
            state = Begin(state, Type05Phase.Idle, Type05Clip.Idle, start, fromClip, fromTime);
            return ClearLook(state);
        }

        /// <summary>A walk leg from start, its anchor at phase and rate cycles per second at start.</summary>
        public static Type05State BeginWalking(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime, float phase, float rate)
        {
            state = Begin(state, Type05Phase.Walking, clip, start, fromClip, fromTime);
            return Reanchor(state, start, phase, rate);
        }

        /// <summary>Moves the walk anchor only.</summary>
        public static Type05State Reanchor(Type05State state, double now, float phase, float rate)
        {
            state.WalkPhase = phase;
            state.WalkAnchorTime = now;
            state.WalkRate = rate;
            return state;
        }

        /// <summary>A turn clip from start that turns step degrees from yaw.</summary>
        public static Type05State BeginTurning(Type05State state, double start, Type05Clip clip, float yaw, float step, Type05Clip fromClip, float fromTime)
        {
            state = Begin(state, Type05Phase.Turning, clip, start, fromClip, fromTime);
            state.TurnYaw = yaw;
            state.TurnStep = step;
            return ClearLook(state);
        }

        /// <summary>A work clip from start.</summary>
        public static Type05State BeginWorking(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime)
        {
            state = Begin(state, Type05Phase.Working, clip, start, fromClip, fromTime);
            return ClearLook(state);
        }

        /// <summary>An inspect clip from start, holding its last frame; the sense, its scan and the look stay.</summary>
        public static Type05State BeginInspecting(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime)
        {
            return Begin(state, Type05Phase.Inspecting, clip, start, fromClip, fromTime);
        }

        /// <summary>
        /// The unweld clip from start across a door operation's work of duration seconds on the door (its network object
        /// id) and epoch in mode; the work starts at start. The sense and the head lamp stay and the look target clears.
        /// The phase that follows clears the operation with EndDoorOp.
        /// </summary>
        public static Type05State BeginWelding(Type05State state, double start, Type05DoorMode mode, ulong door, int epoch, float duration, Type05Clip fromClip, float fromTime)
        {
            return ClearLook(WithDoorOp(Begin(state, Type05Phase.Welding, Type05Clip.Unweld, start, fromClip, fromTime), mode, door, epoch, start, duration));
        }

        /// <summary>A flinch clip from start; the sense and the look end.</summary>
        public static Type05State BeginHurt(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime)
        {
            return EndSense(Begin(state, Type05Phase.Hurt, clip, start, fromClip, fromTime));
        }

        /// <summary>An attack clip from start, played once and held at its last frame; the sense and the look end.</summary>
        public static Type05State BeginAttacking(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime)
        {
            return EndSense(Begin(state, Type05Phase.Attacking, clip, start, fromClip, fromTime));
        }

        /// <summary>The shutdown clip from start, held at its last frame while offline; the sense, the look and the lamp end.</summary>
        public static Type05State BeginShutdown(Type05State state, double start, Type05Clip fromClip, float fromTime)
        {
            state = EndSense(Begin(state, Type05Phase.Shutdown, Type05Clip.Shutdown, start, fromClip, fromTime));
            state.HeadLampOn = false;
            return state;
        }

        /// <summary>A fall clip from start, FallStart or FallEnd; the sense, the look and the lamp end.</summary>
        public static Type05State BeginDying(Type05State state, double start, Type05Clip clip, Type05Clip fromClip, float fromTime)
        {
            state = EndSense(Begin(state, Type05Phase.Dying, clip, start, fromClip, fromTime));
            state.HeadLampOn = false;
            return state;
        }

        /// <summary>Holds the last fall frame: the phase only, the clip and its start kept.</summary>
        public static Type05State Dead(Type05State state)
        {
            state.Phase = Type05Phase.Dead;
            return state;
        }

        /// <summary>The reboot: the wake clip from start, blending from fromClip at fromTime, the shown shutdown pose; the look clears.</summary>
        public static Type05State BeginRebooting(Type05State state, double start, Type05Clip fromClip, float fromTime)
        {
            return ClearLook(Begin(state, Type05Phase.Waking, Type05Clip.Wake, start, fromClip, fromTime));
        }

        /// <summary>Sets the chest plate's and the reactor's integrity.</summary>
        public static Type05State WithPools(Type05State state, float plate, float reactor)
        {
            state.PlateHealth = plate;
            state.ReactorHealth = reactor;
            return state;
        }

        /// <summary>Sets the host's ElectricalFault and PlateDebris settings.</summary>
        public static Type05State WithDamagePolicy(Type05State state, bool electricalFault, bool plateDebris)
        {
            state.ElectricalFault = electricalFault;
            state.PlateDebris = plateDebris;
            return state;
        }

        /// <summary>Sets the look target; has false means none.</summary>
        public static Type05State WithLook(Type05State state, bool has, float x, float y, float z)
        {
            state.HasLookTarget = has;
            state.LookX = x;
            state.LookY = y;
            state.LookZ = z;
            return state;
        }

        /// <summary>
        /// Sets the sense: its phase, the verified player (or NoTarget) and the verify's server start time, with no scan.
        /// The verify start adds its scan with WithScan, a search inspect with WithSearchScan.
        /// </summary>
        public static Type05State WithSense(Type05State state, Type05SensePhase phase, int targetSlot, double verifyStartTime)
        {
            state.SensePhase = phase;
            state.TargetSlot = targetSlot;
            state.VerifyStartTime = verifyStartTime;
            state.ScanMovie = 0;
            state.ScanBrightness = 0f;
            state.SearchScanStartTime = 0;
            return state;
        }

        /// <summary>Ends the sense: no sense phase, NoTarget, verify time 0, no scan and no look target; the lamp stays.</summary>
        public static Type05State EndSense(Type05State state)
        {
            return ClearLook(WithSense(state, Type05SensePhase.None, Type05State.NoTarget, 0));
        }

        /// <summary>Sets the head lamp: lit, its range in metres and its full beam width in degrees.</summary>
        public static Type05State WithLamp(Type05State state, bool on, float range, float beamWidth)
        {
            state.HeadLampOn = on;
            state.HeadLampRange = range;
            state.HeadLampBeamWidth = beamWidth;
            return state;
        }

        /// <summary>Sets the verify's scan: its movie (1 or 2) and the host's brightness at its start.</summary>
        public static Type05State WithScan(Type05State state, byte movie, float brightness)
        {
            state.ScanMovie = movie;
            state.ScanBrightness = brightness;
            return state;
        }

        /// <summary>Sets the catch: its serial, the victim's slot and actual client id, and its stage.</summary>
        public static Type05State WithCatch(Type05State state, int serial, int slot, ulong clientId, Type05CatchStage stage)
        {
            state.CatchSerial = serial;
            state.CatchSlot = slot;
            state.CatchClientId = clientId;
            state.CatchStage = stage;
            return state;
        }

        /// <summary>Ends the catch: stage None, NoTarget and client 0; the serial stays.</summary>
        public static Type05State EndCatch(Type05State state)
        {
            return WithCatch(state, state.CatchSerial, Type05State.NoTarget, 0, Type05CatchStage.None);
        }

        /// <summary>
        /// Sets a search inspect's scan: its movie (1 or 2), the host's brightness and its server start time. Movie 0,
        /// brightness 0 and start 0 clear it.
        /// </summary>
        public static Type05State WithSearchScan(Type05State state, byte movie, float brightness, double start)
        {
            state.ScanMovie = movie;
            state.ScanBrightness = brightness;
            state.SearchScanStartTime = start;
            return state;
        }

        /// <summary>Sets the door operation: its mode, the door, its epoch, the server time its work began (0 before it) and its work seconds.</summary>
        public static Type05State WithDoorOp(Type05State state, Type05DoorMode mode, ulong door, int epoch, double startTime, float duration)
        {
            state.DoorOpMode = mode;
            state.DoorOpDoor = door;
            state.DoorOpEpoch = epoch;
            state.DoorOpStartTime = startTime;
            state.DoorOpDuration = duration;
            return state;
        }

        /// <summary>Ends the door operation: mode None, door 0, start 0 and duration 0; the epoch stays.</summary>
        public static Type05State EndDoorOp(Type05State state)
        {
            return WithDoorOp(state, Type05DoorMode.None, 0UL, state.DoorOpEpoch, 0, 0f);
        }

        /// <summary>One of the three work clips, uniformly.</summary>
        public static Type05Clip PickWork(Random random) => Type05Clip.Work1 + random.Next(3);

        /// <summary>One of the three inspect clips, uniformly.</summary>
        public static Type05Clip PickInspect(Random random) => Type05Clip.Inspect1 + random.Next(3);

        private static float Elapsed(in Type05State state, double now) => (float)Math.Max(0.0, now - state.ClipStartTime);

        private static float BlendSeconds(Type05Phase phase)
        {
            switch (phase)
            {
                case Type05Phase.Waking:
                    return WakeBlendSeconds;
                case Type05Phase.Idle:
                    return IdleBlendSeconds;
                case Type05Phase.Walking:
                case Type05Phase.Turning:
                    return MoveBlendSeconds;
                case Type05Phase.Working:
                case Type05Phase.Inspecting:
                case Type05Phase.Welding:
                    return WorkBlendSeconds;
                case Type05Phase.Hurt:
                case Type05Phase.Shutdown:
                case Type05Phase.Dying:
                    return DamageBlendSeconds;
                case Type05Phase.Attacking:
                    return AttackBlendSeconds;
                default:
                    return 0f;
            }
        }

        private static Type05State Begin(Type05State state, Type05Phase phase, Type05Clip clip, double start, Type05Clip fromClip, float fromTime)
        {
            state.Phase = phase;
            state.Clip = (int)clip;
            state.ClipStartTime = start;
            state.FromClip = (int)fromClip;
            state.FromTime = fromTime;
            return state;
        }

        private static Type05State ClearLook(Type05State state) => WithLook(state, false, 0f, 0f, 0f);
    }
}
