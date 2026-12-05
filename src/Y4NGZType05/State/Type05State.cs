using System;

namespace Y4NGZType05
{
    /// <summary>
    /// Dormant: the mind stands inert in a body's place. Waking: plays the wake clip. Idle: stands. Walking: walks a
    /// leg to a stop. Turning: turns in place with a turn clip. Working: plays a work clip at a stop. Hurt: plays a
    /// flinch clip. Shutdown: plays the shutdown clip and holds its last frame while offline. Dying: plays the two fall
    /// clips. Dead: holds the last fall frame. Attacking: plays one catch clip (a slap, or a grab, hold and throw) and
    /// holds its last frame until the host leaves the phase. Inspecting: plays an inspect clip at a search stop and holds
    /// its last frame. Welding: plays the unweld clip across a door operation's work, forward for a cut and reversed
    /// for a seal.
    /// </summary>
    internal enum Type05Phase : byte
    {
        Dormant = 0,
        Waking = 1,
        Idle = 2,
        Walking = 3,
        Turning = 4,
        Working = 5,
        Hurt = 6,
        Shutdown = 7,
        Dying = 8,
        Dead = 9,
        Attacking = 10,
        Inspecting = 11,
        Welding = 12,
    }

    /// <summary>
    /// The sense the host runs beside the phase: None, Investigating a clue (holding, turning or walking to it),
    /// Verifying a seen player (standing, looking at the player's eyes), Hunting a player (TargetSlot) or Searching
    /// round the last place it knew of one.
    /// </summary>
    internal enum Type05SensePhase : byte
    {
        None = 0,
        Investigating = 1,
        Verifying = 2,
        Hunting = 3,
        Searching = 4,
    }

    /// <summary>The kind of door operation: None, Seal a one-exit room's door shut with a weld, or Cut a locked or welded door open.</summary>
    internal enum Type05DoorMode : byte
    {
        None = 0,
        Seal = 1,
        Cut = 2,
    }

    /// <summary>The part of the Type-05's state every machine needs; the network wrapper serializes every field in this order.</summary>
    internal struct Type05State : IEquatable<Type05State>
    {
        public const int NoTarget = -1;
        public const int NoBody = -1;
        public const int NoClip = -1;

        // Phase and the clip playing, with the time it started.
        public Type05Phase Phase;
        public int Clip;
        public double ClipStartTime;

        // The clip and its time the phase blends from at its start, or NoClip for no blend.
        public int FromClip;
        public float FromTime;

        // The walk anchor: the walk phase in cycles at WalkAnchorTime and its rate in cycles per second.
        public float WalkPhase;
        public double WalkAnchorTime;
        public float WalkRate;

        // The turn: the yaw at its start and its signed degrees.
        public float TurnYaw;
        public float TurnStep;

        // Where the head looks, when it looks at something.
        public bool HasLookTarget;
        public float LookX;
        public float LookY;
        public float LookZ;

        // The verified player's slot, or NoTarget.
        public int TargetSlot;

        // The dormant body this mind stands in or woke from, or NoBody.
        public int BodyIndex;

        public Type05SensePhase SensePhase;

        // The server time (the clip clock) the verify began at; 0 outside a verify.
        public double VerifyStartTime;

        // The head lamp: lit, its range in metres and its full beam width in degrees.
        public bool HeadLampOn;
        public float HeadLampRange;
        public float HeadLampBeamWidth;

        // The scan's movie (0 none, 1 or 2) and the host's brightness at its start (0 outside a scan), for the verify's
        // scan and for a search inspect's.
        public byte ScanMovie;
        public float ScanBrightness;
        // The chest plate's integrity, fractional and host-owned; 0 once the plate is off.
        public float PlateHealth;
        // The reactor's integrity, fractional and host-owned; 0 while it is shut down or dead.
        public float ReactorHealth;
        // The host's ElectricalFault setting, which every machine's sparks read.
        public bool ElectricalFault;
        // The host's PlateDebris setting, which every machine's loose plate reads.
        public bool PlateDebris;
        // The robot's catch: its serial (rises per catch, kept after the catch ends), the victim's slot and actual
        // client id, and its stage; None with NoTarget and client 0 outside a catch.
        public int CatchSerial;
        public int CatchSlot;
        public ulong CatchClientId;
        public Type05CatchStage CatchStage;
        // The server time (the clip clock) a search inspect's scan starts at; 0 when the search has none.
        public double SearchScanStartTime;
        // The door operation the host runs: the primary door's network object id (0 none), its epoch (rises per
        // operation, kept after it ends), its mode, the server time (the clip clock) its work began at (0 before the
        // work) and its work length in seconds.
        public ulong DoorOpDoor;
        public int DoorOpEpoch;
        public Type05DoorMode DoorOpMode;
        public double DoorOpStartTime;
        public float DoorOpDuration;
        // The transfers committed since the first wake (0 at the first wake) and the pose the actor last took a body or
        // rebooted at.
        public int TransferGeneration;
        public float TransferX;
        public float TransferY;
        public float TransferZ;
        public float TransferYaw;
        // The coat level (0 to Type05BloodTuning.MaxLevel) of the body the mind stands in, and the server time (the clip
        // clock) of the last kill credited on this body; 0 for none.
        public byte BloodLevel;
        public double BloodKillAt;

        public static Type05State Initial => new Type05State
        {
            Phase = Type05Phase.Dormant,
            Clip = NoClip,
            ClipStartTime = 0,
            FromClip = NoClip,
            FromTime = 0f,
            WalkPhase = 0f,
            WalkAnchorTime = 0,
            WalkRate = 0f,
            TurnYaw = 0f,
            TurnStep = 0f,
            HasLookTarget = false,
            LookX = 0f,
            LookY = 0f,
            LookZ = 0f,
            TargetSlot = NoTarget,
            BodyIndex = NoBody,
            SensePhase = Type05SensePhase.None,
            VerifyStartTime = 0,
            HeadLampOn = false,
            HeadLampRange = 0f,
            HeadLampBeamWidth = 0f,
            ScanMovie = 0,
            ScanBrightness = 0f,
            PlateHealth = 0f,
            ReactorHealth = 0f,
            ElectricalFault = false,
            PlateDebris = false,
            CatchSerial = 0,
            CatchSlot = NoTarget,
            CatchClientId = 0,
            CatchStage = Type05CatchStage.None,
            SearchScanStartTime = 0,
            DoorOpDoor = 0,
            DoorOpEpoch = 0,
            DoorOpMode = Type05DoorMode.None,
            DoorOpStartTime = 0,
            DoorOpDuration = 0f,
            TransferGeneration = 0,
            TransferX = 0f,
            TransferY = 0f,
            TransferZ = 0f,
            TransferYaw = 0f,
            BloodLevel = 0,
            BloodKillAt = 0,
        };

        public readonly bool Equals(Type05State other) => Phase == other.Phase
            && Clip == other.Clip
            && ClipStartTime.Equals(other.ClipStartTime)
            && FromClip == other.FromClip
            && FromTime.Equals(other.FromTime)
            && WalkPhase.Equals(other.WalkPhase)
            && WalkAnchorTime.Equals(other.WalkAnchorTime)
            && WalkRate.Equals(other.WalkRate)
            && TurnYaw.Equals(other.TurnYaw)
            && TurnStep.Equals(other.TurnStep)
            && HasLookTarget == other.HasLookTarget
            && LookX.Equals(other.LookX)
            && LookY.Equals(other.LookY)
            && LookZ.Equals(other.LookZ)
            && TargetSlot == other.TargetSlot
            && BodyIndex == other.BodyIndex
            && SensePhase == other.SensePhase
            && VerifyStartTime.Equals(other.VerifyStartTime)
            && HeadLampOn == other.HeadLampOn
            && HeadLampRange.Equals(other.HeadLampRange)
            && HeadLampBeamWidth.Equals(other.HeadLampBeamWidth)
            && ScanMovie == other.ScanMovie
            && ScanBrightness.Equals(other.ScanBrightness)
            && PlateHealth.Equals(other.PlateHealth)
            && ReactorHealth.Equals(other.ReactorHealth)
            && ElectricalFault == other.ElectricalFault
            && PlateDebris == other.PlateDebris
            && CatchSerial == other.CatchSerial
            && CatchSlot == other.CatchSlot
            && CatchClientId == other.CatchClientId
            && CatchStage == other.CatchStage
            && SearchScanStartTime.Equals(other.SearchScanStartTime)
            && DoorOpDoor == other.DoorOpDoor
            && DoorOpEpoch == other.DoorOpEpoch
            && DoorOpMode == other.DoorOpMode
            && DoorOpStartTime.Equals(other.DoorOpStartTime)
            && DoorOpDuration.Equals(other.DoorOpDuration)
            && TransferGeneration == other.TransferGeneration
            && TransferX.Equals(other.TransferX)
            && TransferY.Equals(other.TransferY)
            && TransferZ.Equals(other.TransferZ)
            && TransferYaw.Equals(other.TransferYaw)
            && BloodLevel == other.BloodLevel
            && BloodKillAt.Equals(other.BloodKillAt);

        public override readonly bool Equals(object obj) => obj is Type05State other && Equals(other);

        public override readonly int GetHashCode()
        {
            HashCode hash = new HashCode();
            hash.Add(Phase);
            hash.Add(Clip);
            hash.Add(ClipStartTime);
            hash.Add(FromClip);
            hash.Add(FromTime);
            hash.Add(WalkPhase);
            hash.Add(WalkAnchorTime);
            hash.Add(WalkRate);
            hash.Add(TurnYaw);
            hash.Add(TurnStep);
            hash.Add(HasLookTarget);
            hash.Add(LookX);
            hash.Add(LookY);
            hash.Add(LookZ);
            hash.Add(TargetSlot);
            hash.Add(BodyIndex);
            hash.Add(SensePhase);
            hash.Add(VerifyStartTime);
            hash.Add(HeadLampOn);
            hash.Add(HeadLampRange);
            hash.Add(HeadLampBeamWidth);
            hash.Add(ScanMovie);
            hash.Add(ScanBrightness);
            hash.Add(PlateHealth);
            hash.Add(ReactorHealth);
            hash.Add(ElectricalFault);
            hash.Add(PlateDebris);
            hash.Add(CatchSerial);
            hash.Add(CatchSlot);
            hash.Add(CatchClientId);
            hash.Add(CatchStage);
            hash.Add(SearchScanStartTime);
            hash.Add(DoorOpDoor);
            hash.Add(DoorOpEpoch);
            hash.Add(DoorOpMode);
            hash.Add(DoorOpStartTime);
            hash.Add(DoorOpDuration);
            hash.Add(TransferGeneration);
            hash.Add(TransferX);
            hash.Add(TransferY);
            hash.Add(TransferZ);
            hash.Add(TransferYaw);
            hash.Add(BloodLevel);
            hash.Add(BloodKillAt);
            return hash.ToHashCode();
        }
    }
}
