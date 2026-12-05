namespace Y4NGZType05
{
    /// <summary>Where a door operation is: walking to its stand, closing an open door, turning to face it, working, or (a cut) backing away.</summary>
    internal enum Type05DoorStage : byte
    {
        None,
        Approach,
        Close,
        Position,
        Work,
        Retreat,
    }

    /// <summary>Why the robot works a door: sealing a room, cutting a locked or a welded door on its route, or cutting its own expired trap.</summary>
    internal enum Type05DoorCause : byte
    {
        None = 0,
        Room = 1,
        LockedRoute = 2,
        WeldedRoute = 3,
        ExpiredTrap = 4,
    }

    /// <summary>
    /// The host's door operation: what it works, and the clock of its stages, each with a deadline from the moment it is
    /// entered (Approach ApproachLimit, Close CloseLimit, Position PositionLimit, Work its duration plus WorkMargin,
    /// Retreat RetreatLimit). Complete and Cancel leave nothing running; the commit it guards belongs to the caller.
    /// </summary>
    internal struct Type05DoorOperation
    {
        public Type05DoorMode Mode;
        public Type05DoorCause Cause;
        public Type05DoorStage Stage;
        public int Epoch;

        /// <summary>The primary door's network object id.</summary>
        public ulong Door;

        public double StageDeadline;

        /// <summary>The time the work began; 0 before it.</summary>
        public double WorkStart;

        /// <summary>The work's length in seconds, held to the configured bounds.</summary>
        public double Duration;

        /// <summary>The weld cue has been handed out.</summary>
        public bool CueSent;

        /// <summary>An operation runs: it has begun and neither completed nor been cancelled.</summary>
        public readonly bool Active => Stage != Type05DoorStage.None;

        /// <summary>Starts an operation at the Approach stage at now; workSeconds is held to WorkSecondsMin to WorkSecondsMax.</summary>
        public void Begin(Type05DoorMode mode, Type05DoorCause cause, ulong door, int epoch, double workSeconds, double now)
        {
            Mode = mode;
            Cause = cause;
            Epoch = epoch;
            Door = door;
            Duration = Type05DoorRules.ClampWorkSeconds(workSeconds);
            WorkStart = 0.0;
            CueSent = false;
            Enter(Type05DoorStage.Approach, now);
        }

        /// <summary>Enters stage at now with its deadline; Work also starts the work clock and re-arms the cue.</summary>
        public void Enter(Type05DoorStage stage, double now)
        {
            Stage = stage;
            switch (stage)
            {
                case Type05DoorStage.Approach:
                    StageDeadline = now + Type05DoorTuning.ApproachLimit;
                    break;
                case Type05DoorStage.Close:
                    StageDeadline = now + Type05DoorTuning.CloseLimit;
                    break;
                case Type05DoorStage.Position:
                    StageDeadline = now + Type05DoorTuning.PositionLimit;
                    break;
                case Type05DoorStage.Work:
                    WorkStart = now;
                    CueSent = false;
                    StageDeadline = now + Duration + Type05DoorTuning.WorkMargin;
                    break;
                case Type05DoorStage.Retreat:
                    StageDeadline = now + Type05DoorTuning.RetreatLimit;
                    break;
                default:
                    StageDeadline = 0.0;
                    break;
            }
        }

        /// <summary>
        /// In the Approach stage, the deadline moves to walkSeconds after now when that is later: a stand whose walk is
        /// given longer than ApproachLimit keeps the stage until the walk's own deadline.
        /// A departure from the addon: a route cut starts where the route fails, often far from the door, not at the door.
        /// </summary>
        public void AllowApproachWalk(double walkSeconds, double now)
        {
            if (Stage == Type05DoorStage.Approach && now + walkSeconds > StageDeadline)
                StageDeadline = now + walkSeconds;
        }

        /// <summary>The stage has run past its deadline: strictly after it.</summary>
        public readonly bool Expired(double now) => Stage != Type05DoorStage.None && now > StageDeadline;

        /// <summary>In the Work stage, the work's duration has passed.</summary>
        public readonly bool WorkDone(double now) => Stage == Type05DoorStage.Work && now >= WorkStart + Duration;

        /// <summary>True once, in the Work stage, when the weld cue's time has come.</summary>
        public bool CueDue(double now)
        {
            if (Stage != Type05DoorStage.Work || CueSent || now < Type05DoorRules.WeldCueAt(WorkStart, Duration))
                return false;
            CueSent = true;
            return true;
        }

        /// <summary>
        /// Ends the operation as done: true once, while it runs; any further call is false. Mode, cause, door and epoch
        /// stay readable for the commit until the next Begin or Cancel.
        /// </summary>
        public bool Complete()
        {
            if (Stage == Type05DoorStage.None)
                return false;
            Stage = Type05DoorStage.None;
            return true;
        }

        /// <summary>Ends the operation and forgets everything of it.</summary>
        public void Cancel()
        {
            this = default;
        }
    }
}
