namespace AfterHours
{
    internal enum Act : byte
    {
        None, Idle, Play, Stall, Scan, Burst, Held, Glitch, Down, Windup, Strike, Return,
        Closed, Peek, Ready, Exit, Approach, Impact, Lane, Retreat, Reenter, Rush,
        Stalk, Drop, Listen, Hidden, Reveal, Dead, Warning, Rehearse, Cue, StepOff, Blinded, Rejoin,
        Walk, Alert, Chase,
        // Values cross the wire, so new ones go last. Rehearse is retired and only keeps its slot.
        // Dormant is the powered-down figure standing on the deck before the encounter starts.
        Dormant
    }

    // A server timestamp keeps the visible climb, eye target and collision volume on one arc.
    internal struct Perch
    {
        internal float Height, Start, Target;
        internal double Since;
        internal float Amount(double now)
        {
            float t = (float)System.Math.Clamp((now - Since) / (Target == 0 ? .55 : .68), 0, 1);
            return Start + (Target - Start) * (t * t * (3 - 2 * t));
        }

        internal void Set(float height, double now, double delay = 0)
        {
            float target = height > 0 ? 1 : 0;
            // A stun during the warning cancels its delay. Never restart a descent already in flight.
            if (target != Target || (target == 0 && now + delay < Since))
            {
                Start = Amount(now);
                Since = now + delay;
                Target = target;
            }
            // Preserve the last roof height until the feet touch the ground.
            if (height > 0) Height = height;
        }
    }

    internal enum CallDecision { Wait, Room, Stop }

    // Server-only search intent. The visible actor states remain walk and scan.
    internal struct RoomCall
    {
        private double expiry;
        private bool directed;
        internal bool Pending => expiry > 0;

        internal void Begin(double now)
        {
            expiry = now + Rules.Cooldown;
            directed = false;
        }

        internal CallDecision Update(double now, Act state, bool arrived)
        {
            if (!Pending) return CallDecision.Wait;
            if (!Rules.Recallable(state) || now >= expiry || arrived)
            {
                this = default;
                return CallDecision.Stop;
            }
            if (directed || state != Act.Walk && state != Act.Scan) return CallDecision.Wait;
            directed = true;
            return CallDecision.Room;
        }
    }

    internal static class Rules
    {
        // The band powers up for Boot seconds, then plays the song. Show is the whole opening.
        internal const double Song = 18, Boot = 1, Show = Boot + Song, Cooldown = 90;
        internal static bool OpeningMusic(int role, Act state, double elapsed) =>
            role >= 0 && role < 3 && state == Act.Play && elapsed >= Boot && elapsed < Show;
        internal const float Exposure = .5f;

        internal static bool CanWatch(Act state) =>
            state == Act.Stall || state == Act.Scan || state == Act.Walk || state == Act.Alert ||
            state == Act.Chase || state == Act.Held || state == Act.Cue || state == Act.StepOff;

        internal static bool Stunned(Act state) => state == Act.Glitch || state == Act.Blinded;
        // A performer that has seen someone no longer answers the button.
        internal static bool Recallable(Act state) =>
            state != Act.Alert && state != Act.Chase && (CanWatch(state) || Stunned(state));

        internal static bool CanSee(float distance, bool moving, float forward, bool clear) =>
            clear && (distance <= 1.85f || (distance <= 19 && moving && forward >= .38f));

        internal static bool AttackLands(bool alive, bool sameSide, float distance, float facing, bool clear) =>
            alive && sameSide && distance <= 2.1f && facing >= .4f && clear;

        // A living player the game's own rule lets an enemy target. An absent or dead player is refused unasked.
        internal static bool MayTarget<TEnemy, TPlayer>(bool alive, TEnemy self, TPlayer player,
            System.Func<TEnemy, TPlayer, bool> vanilla) => alive && vanilla(self, player);

        // Leave room for the forward reach of the classic clips, especially at the foot of the deck.
        internal const float CatchDistance = 1.4f;
        internal static bool FinishCatch(Act state, double elapsed, bool alive, ulong caught, ulong current,
            double contact = .55) => state == Act.Strike && elapsed >= contact && alive && caught == current;
        internal static bool FinishCatch(Act state, double elapsed, bool alive, ulong caughtSlot, ulong currentSlot,
            ulong caughtOwner, ulong currentOwner, double contact = .55) =>
            FinishCatch(state, elapsed, alive, caughtSlot, currentSlot, contact) && caughtOwner == currentOwner;

        internal static bool CanHit(Act state) =>
            !Stunned(state) && state != Act.Down && state != Act.Hidden && state != Act.Dead && state != Act.Strike && state != Act.Rejoin;

        internal static bool Curtain(Act state) => state == Act.Closed || state == Act.Peek || state == Act.Ready;
        internal static Act NextCurtain(Act state) => state == Act.Closed ? Act.Peek : Act.Ready;
        // Travel budgets allow for the slowest pace a run was ever tuned to, so a sprint never times out early.
        internal const float ShipSpeed = 5.45f;
        internal const float LaneLength = 16;
        internal const double WarningSeconds = 6;
        internal static double ApproachBudget => 80 * 11 / ShipSpeed;
        internal static double ExitBudget => 75 * 9 / ShipSpeed;
        internal static double RetreatBudget => 35 * 7.5 / ShipSpeed;
        internal static bool ResolveDoor(bool atPorch, Act state, double elapsed) =>
            atPorch && state == Act.Warning && elapsed >= WarningSeconds;

        // Commit to one straight pass. A passenger at the far end can lengthen it, never steer it.
        internal static float ShipRunLength(float middle, float furthest) =>
            System.Math.Clamp(System.Math.Max(middle + 2.6f, furthest + .65f), 1, 18);

        internal static Act Door(bool closed) => closed ? Act.Impact : Act.Lane;
        internal static bool Running(Act state) =>
            state == Act.Exit || state == Act.Approach || state == Act.Warning ||
            state == Act.Lane || state == Act.Rush ||
            state == Act.Retreat || state == Act.Reenter;

        internal static bool DelayCurtain(bool watched, bool flash, bool alreadyDelayed) =>
            !alreadyDelayed && (watched || flash);

        internal static bool InLane(float forward, float lateral, float height, bool clear) =>
            InLane(forward, lateral, lateral, height, clear);

        internal static bool InLane(float forward, float lateral, float fromAxis, float height, bool clear) =>
            forward >= -.65f && forward <= 1.1f && lateral <= .78f && fromAxis <= .78f && height <= 1.45f && clear;

        internal static bool InShipJumpRange(Act state, bool outdoors, bool inShip,
            float forward, float lateral, float fromAxis, float height, bool clear) =>
            state == Act.Lane && outdoors && inShip &&
            forward > 1.1f && forward <= 2.12f &&
            System.Math.Abs(lateral) <= .78f && System.Math.Abs(fromAxis) <= .78f &&
            System.Math.Abs(height) <= .6f && clear;
    }
}
