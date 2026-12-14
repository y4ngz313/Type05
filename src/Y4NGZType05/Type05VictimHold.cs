using System;
using System.Collections.Generic;
using GameNetcodeStuff;
using Unity.Netcode;
using UnityEngine;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    /// <summary>
    /// One robot's catch as this machine shows it and, for its own player, lives it. Every machine presents a held victim
    /// while the robot's state says Held: the victim's root hangs head first from the grab socket, facing the robot, with
    /// vanilla's special-animation flags naming the robot. The victim's own machine takes the hold when the host's control
    /// message reaches it: the input lock, the flags and the camera's pitch on the robot's eye. At the launch it flies the
    /// throw through its own controller. At the landing it reports it, takes the throw's damage unless a Damage message
    /// already did, lets go and walks hindered for LandedSlowSeconds; it also lets go at the launch cap, when the state goes
    /// stale or it loses the player. At an execution's kill it kills its own player, and a death that is refused
    /// lets go and reports it. Let go inside the level when the controller never moved them clear (never
    /// thrown, or thrown from inside it), the player goes back to where they stood when the hold began. A teleport that
    /// ends the hold places the player itself: the hold writes them nowhere after it. Every machine also plays the victim
    /// clips on the caught body from the robot's clock and the catch's stage (Type05VictimPlan) through a Type05VictimPose.
    /// Runs after the player's and the robot's frame.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(10000)]
    internal sealed class Type05VictimHold : MonoBehaviour
    {
        /// <summary>The input lock's holder for every robot's catch.</summary>
        internal const string LockHolder = "Type05Catch";

        // The bounded step to the host's origin, in metres: shorter than MinOriginStep needs none, longer than
        // MaxOriginStep is too far to trust.
        private const float MinOriginStep = 1e-3f;
        private const float MaxOriginStep = 1f;
        // A launch whose server time lies further ahead than this is refused.
        private const double LaunchLeadSeconds = 1.0;
        // The flight's frame is capped at FlightFrameSeconds and moved in substeps of at most FlightSubstepSeconds.
        private const float FlightFrameSeconds = 0.1f;
        private const float FlightSubstepSeconds = 0.075f;
        // Vanilla's death animation for the execution: the head-burst body.
        private const int HeadBurstAnimation = 1;
        // A dead posed player keeps the pose at most this many unscaled seconds while vanilla's dead body has not copied it.
        private const float DeathPoseCapSeconds = 0.5f;
        // A body thrown on another machine has landed when a ray down from this far above its root, this long, finds the floor.
        private const float LandRayRaise = 0.2f;
        private const float LandRayLength = 0.35f;

        // Every bound hold on this machine, for the round reset.
        private static readonly List<Type05VictimHold> Live = new List<Type05VictimHold>();
        // The local player's hold, whichever robot it is on: one lock holder serves every robot, so a new hold first lets
        // the previous one go.
        private static Type05VictimHold _activeHold;
        // The hold whose landing slow hinders the local player, whichever robot it is on.
        private static Type05VictimHold _slowHold;
        // The player vanilla's TeleportPlayer is moving now, on this machine, and the player this machine's own return to
        // the hold's start is moving, which is no teleport of anyone's hold.
        private static PlayerControllerB _teleporting;
        private static PlayerControllerB _returning;

        private Type05AI _robot;
        private ulong _robotId;
        private Transform _socket;

        // The presenter: the player it shows held and the serial, the head height (from before the victim clips posed the
        // body) and floor measured when it began, and the last serial it began or closed, which it never shows again.
        private PlayerControllerB _shown;
        private int _shownSerial;
        private float _shownHeadHeight;
        private float _shownFloor;

        // The local hold: the serial's effects applied here, the player, serial and client, where the player stood when
        // the hold began, the camera's local rotation and vanilla's cameraUp from before the hold, and the pitch it last
        // showed.
        private Type05CatchLedger _ledger;
        private bool _holding;
        private PlayerControllerB _local;
        private int _holdSerial;
        private ulong _holdClientId;
        private Vector3 _standFeet;
        private Quaternion _savedCameraRotation;
        private float _savedCameraYaw;
        private float _savedCameraRoll;
        private float _savedCameraUp;
        private bool _savedCameraUpValid;
        private bool _hasPitch;
        private float _pitch;
        private bool _yieldLogged;
        private int _cameraSampleFrame = -1;
        private Vector3 _cameraSample;

        // The flight: the launch's server time and the throw's damage it carried, where it started and whether that was
        // inside the level, its velocity, its time flown and the landing.
        private bool _launched;
        private bool _launchBlocked;
        private double _launchTime;
        private int _launchDamage;
        private float _launchSlowSeconds;
        private bool _launchAllowLethal = true;
        private Vector3 _flightOrigin;
        private Vector3 _flightHorizontal;
        private float _flightVertical;
        private float _flightTime;
        private bool _landed;
        private double _landedAt;

        // The post-catch movement slow: the player it hinders, their client, the serial, start time and duration;
        // a serial of 0 is none.
        private PlayerControllerB _slowed;
        private ulong _slowClientId;
        private int _slowSerial;
        private double _slowStart;
        private double _slowDuration;

        // The victim clips: the plan of this robot's catch on this machine, the overlay on the posed player's body, the posed
        // player, the unscaled time this machine first saw them dead (negative while they live) and when this machine knows
        // the posed body landed, on the robot's clip clock (negative before): the local hold's landing on the victim's
        // machine, the floor under the body elsewhere.
        private readonly Type05VictimPose _pose = new Type05VictimPose();
        private Type05VictimPlay _play;
        private PlayerControllerB _posed;
        private float _posedDeadAt = -1f;
        private double _posedLandedElapsed = -1.0;

        /// <summary>The height of the player's head over their root.</summary>
        internal static float HeadHeight(PlayerControllerB player) => player.playerGlobalHead.position.y - player.transform.position.y;

        /// <summary>A held player's root with the head at socket, never below floorY.</summary>
        internal static Vector3 HeldRoot(Vector3 socket, float headHeight, float floorY) =>
            new Vector3(socket.x, Math.Max(socket.y - headHeight, floorY), socket.z);

        /// <summary>Every machine, at the robot's spawn: the robot and the hand a held victim hangs from.</summary>
        internal void Bind(Type05AI robot, Transform socket)
        {
            ClosePose(0, "bind");
            _play = default;
            _robot = robot;
            _robotId = robot.NetworkObjectId;
            _socket = socket;
            _shown = null;
            _shownSerial = 0;
            _ledger.Reset();
            if (!Live.Contains(this))
                Live.Add(this);
        }

        /// <summary>
        /// Every machine, as vanilla's TeleportPlayer begins: player is moving, which ends a landing slow on them and every
        /// robot's pose of their body, its serial closed; a hold's own return to where the player stood does neither. Returns
        /// the teleport it is nested in.
        /// </summary>
        internal static PlayerControllerB BeginTeleport(PlayerControllerB player)
        {
            PlayerControllerB outer = _teleporting;
            _teleporting = player == _returning ? null : player;
            if (_teleporting != null)
            {
                if (_slowHold != null && _slowHold._slowed == _teleporting)
                    _slowHold.EndSlow("teleport");
                ClosePosesOf(_teleporting, null, "teleport");
            }

            return outer;
        }

        /// <summary>Every machine, as vanilla's TeleportPlayer ends, thrown or not: the teleport it was nested in goes on.</summary>
        internal static void EndTeleport(PlayerControllerB outer) => _teleporting = outer;

        /// <summary>A teleport other than a hold's own return is moving player now.</summary>
        internal static bool Teleporting(PlayerControllerB player) => player != null && player == _teleporting;

        /// <summary>Every bound hold on this machine lets go: the round reset.</summary>
        internal static void ReleaseEvery(string reason)
        {
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                if (Live[i] == null)
                    Live.RemoveAt(i);
                else
                    Live[i].Release(reason);
            }
        }

        /// <summary>
        /// The victim's own machine takes the hold: a landing slow on its player ends, then the lock, the flags and the
        /// camera; or it tells the host it refused.
        /// </summary>
        internal void OnControl(int serial, int slot, ulong clientId)
        {
            if (_robot == null || !VictimRpc.IsLocalVictim(clientId))
                return;

            PlayerControllerB local = GameNetworkManager.Instance.localPlayerController;
            Type05State state = _robot.State;
            string refusal = LocalRefusal(serial, slot, local);
            if (refusal == null && !_ledger.TryApply(serial, Type05CatchEffect.Control, state.CatchSerial, state.CatchStage))
                refusal = "ledger";
            if (refusal == null)
            {
                if (_activeHold != null)
                    _activeHold.LetGoAndReport("superseded");
                if (_slowHold != null)
                    _slowHold.EndSlow("caught");
                if (!PlayerInputLock.Acquire(local, LockHolder))
                {
                    _ledger.Cancel(serial);
                    refusal = "lock";
                }
            }

            LogApply(serial, Type05CatchEffect.Control, clientId, refusal);
            if (refusal != null)
            {
                _robot.SendCatchStatus(serial, Type05CatchStatus.Refused);
                return;
            }

            _holding = true;
            _local = local;
            _holdSerial = serial;
            _holdClientId = clientId;
            _standFeet = local.transform.position;
            _launched = false;
            _launchBlocked = false;
            _landed = false;
            _hasPitch = false;
            _yieldLogged = false;
            _cameraSampleFrame = -1;
            _activeHold = this;
            local.inSpecialInteractAnimation = true;
            local.inAnimationWithEnemy = _robot;
            local.ResetFallGravity();
            _savedCameraUpValid = PlayerLook.TryReadCameraUp(local, Plugin.Log, out _savedCameraUp);
            Transform camera = local.gameplayCamera.transform;
            _savedCameraRotation = camera.localRotation;
            Vector3 saved = _savedCameraRotation.eulerAngles;
            _savedCameraYaw = saved.y;
            _savedCameraRoll = saved.z;
        }

        /// <summary>The victim's own machine flies the launch, keeping the throw's damage it carries for the landing, takes the damage or is killed, each once.</summary>
        internal void OnEffect(int serial, int slot, ulong clientId, Type05CatchEffect effect, Vector3 origin, float yaw, float speed, float lift,
            double launchTime, int damage, float slowSeconds, bool allowLethal = true)
        {
            if (_robot == null || !VictimRpc.IsLocalVictim(clientId))
                return;

            PlayerControllerB local = GameNetworkManager.Instance.localPlayerController;
            string refusal = LocalRefusal(serial, slot, local);
            if (refusal == null && effect == Type05CatchEffect.Launch)
            {
                double now = _robot.ServerNow;
                if (!(launchTime >= now - Type05CatchTuning.LaunchCapSeconds && launchTime <= now + LaunchLeadSeconds))
                    refusal = "time";
            }

            Type05State state = _robot.State;
            if (refusal == null && !_ledger.TryApply(serial, effect, state.CatchSerial, state.CatchStage))
                refusal = "ledger";
            LogApply(serial, effect, clientId, refusal);
            if (refusal != null)
                return;

            if (effect == Type05CatchEffect.Launch)
                Launch(local, origin, yaw, speed, lift, launchTime, damage, slowSeconds, allowLethal);
            else if (effect == Type05CatchEffect.Kill)
                Kill(local, serial);
            else
            {
                if (damage > 0)
                    TakeDamage(local, serial, damage, allowLethal, "message");
                if (!_holding && slowSeconds > 0f && !local.isPlayerDead)
                    BeginSlow(local, serial, slowSeconds);
            }
        }

        // The execution's kill, in one frame: BloodFX may first tag the death as its head crush, which alone makes it a
        // Crushing death, and the player dies with the head-burst body and the punch's velocity, the fist's direction turned
        // by the robot root's rotation, which vanilla gives the body and its loose head on every machine. When BloodFX is
        // installed and did not take the head crush the death has no velocity, so BloodFX's velocity rule gibs nothing
        // (Type05CatchRules.ExecutionKill). A death another mod refused lets the hold go and tells the host the kill was refused.
        private void Kill(PlayerControllerB local, int serial)
        {
            bool requested = Type05BloodFxBridge.TryHeadCrush(local, out bool installed, out bool resolved, out int mask);
            Quaternion root = _robot.transform.rotation;
            CauseOfDeath cause = Type05CatchRules.ExecutionKill(installed, requested, root.x, root.y, root.z, root.w,
                out (float X, float Y, float Z) velocity) ? CauseOfDeath.Crushing : CauseOfDeath.Unknown;
            local.KillPlayer(new Vector3(velocity.X, velocity.Y, velocity.Z), true, cause, HeadBurstAnimation, Vector3.zero);
            bool dead = local.isPlayerDead;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch kill robot {_robotId} serial {serial} peer {local.actualClientId} installed {(installed ? 1 : 0)} bloodfx {(resolved ? 1 : 0)} mask {mask} requested {(requested ? 1 : 0)} cause {cause} velocity {velocity.X:F2},{velocity.Y:F2},{velocity.Z:F2} dead {(dead ? 1 : 0)}"));
            if (!dead)
                LetGoAndReport("kill-refused", Type05CatchStatus.KillRefused);
        }

        /// <summary>
        /// This machine leaves the catch: its own victim lets go and reports it to the host, and the presenter shows the
        /// robot's current catch no more. A teleport moving that victim is the release's reason.
        /// </summary>
        internal void CancelLocal()
        {
            StopPresenting();
            int serial = _robot != null && _robot.IsSpawned ? _robot.State.CatchSerial : 0;
            _shownSerial = Math.Max(_shownSerial, serial);
            string reason = Teleporting(_local) ? "teleport" : "cancel";
            ClosePose(serial, reason);
            LetGoAndReport(reason);
        }

        /// <summary>The local hold, its landing slow and the presenter let go, with no message: the despawn, a destroy, the round reset.</summary>
        internal void Release(string reason)
        {
            LetGo(reason);
            EndSlow("release");
            StopPresenting();
            ClosePose(0, reason);
        }

        private void Update()
        {
            StepPose();
            if (!_holding || _local == null)
                return;

            _cameraSampleFrame = Time.frameCount;
            _cameraSample = _local.gameplayCamera.transform.localPosition;
            if (_launched)
                Fly(_local);
        }

        private void LateUpdate()
        {
            if (_robot == null || !_robot.IsSpawned)
                return;

            Type05State state = _robot.State;
            if (_holding)
                CheckHold(state);
            CheckSlow(state);
            Present(state);
            if (_play.Serial != 0 && _play.Socket && _socket != null)
                _pose.Place(_socket.position, _play.SocketWeight);
            else if (_play.Serial != 0 && !_play.Socket && _play.SocketWeight > 0f)
                _pose.PlaceKept(_play.SocketWeight);
            if (_holding && !_launched)
                AimCamera();
        }

        private void OnDisable() => Release("disable");

        private void OnDestroy()
        {
            Release("destroy");
            Live.Remove(this);
        }

        // Why this machine's player cannot take a message of serial for slot, or null.
        private static string LocalRefusal(int serial, int slot, PlayerControllerB local)
        {
            if (serial <= 0)
                return "serial";
            if (local == null || VictimRpc.FromSlot(slot) != local)
                return "slot";
            if (local.isPlayerDead)
                return "dead";
            return local.isPlayerControlled ? null : "uncontrolled";
        }

        // The local hold lets go when the state ends or passes its catch, the thrown player lands or the launch cap passes,
        // or the player dies, leaves, changes hands or another enemy takes them; else the lock is asserted again. A release
        // at the landing slows the player. Another enemy's claim is the one cause the host cannot see, so that release
        // tells it.
        private void CheckHold(in Type05State state)
        {
            PlayerControllerB local = _local;
            string reason = local == null || local.isPlayerDead ? "dead"
                : !local.isPlayerControlled || local.actualClientId != _holdClientId ? "control"
                : local.inAnimationWithEnemy != _robot ? "claimed"
                : Type05CatchRules.Stale(_holdSerial, state.CatchSerial, state.CatchStage) ? "stale"
                : null;
            Type05ThrowRelease release = reason == null && _launched
                ? Type05CatchRules.ThrowRelease(_robot.ServerNow, _launchTime, _landed, _landedAt)
                : Type05ThrowRelease.None;
            if (release != Type05ThrowRelease.None)
                reason = release == Type05ThrowRelease.Landed ? "landed" : "cap";

            int serial = _holdSerial;
            if (reason == "claimed")
                LetGoAndReport(reason);
            else if (reason != null)
                LetGo(reason);
            else
                PlayerInputLock.Acquire(local, LockHolder);
            if (Type05CatchRules.Slows(release))
                BeginSlow(local, serial, _launchSlowSeconds);
        }

        // The local player walks under vanilla's movement hindrance (half speed, no sprint or jump) for seconds:
        // one count here, taken back once by EndSlow.
        private void BeginSlow(PlayerControllerB player, int serial, double seconds)
        {
            if (seconds <= 0.0 || player == null || player.isPlayerDead)
                return;

            if (_slowHold != null)
                _slowHold.EndSlow("replaced");
            player.isMovementHindered++;
            _slowHold = this;
            _slowed = player;
            _slowClientId = player.actualClientId;
            _slowSerial = serial;
            _slowStart = _robot.ServerNow;
            _slowDuration = seconds;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] victim slow begin robot {_robotId} serial {serial} seconds {seconds:F1}"));
        }

        // The post-catch slow ends at its timeout, at the player's death or leaving (or teleport/new catch/release).
        // Decoupled from state.CatchStage so the slow overlaps Type-05 resuming pursuit after its throw clip finishes.
        private void CheckSlow(in Type05State state)
        {
            if (_slowSerial == 0)
                return;

            PlayerControllerB player = _slowed;
            string reason = player != null && player.isPlayerDead ? "death"
                : player == null || !player.isPlayerControlled || player.actualClientId != _slowClientId || !IsLocal(player) ? "left"
                : Type05CatchRules.SlowOver(_robot.ServerNow, _slowStart, _slowDuration) ? "timeout"
                : null;
            if (reason != null)
                EndSlow(reason);
        }

        // The landing slow takes back its count once, never below 0: vanilla zeroes the count at a death and a revive.
        private void EndSlow(string reason)
        {
            if (_slowSerial == 0)
                return;

            PlayerControllerB player = _slowed;
            int serial = _slowSerial;
            _slowed = null;
            _slowSerial = 0;
            if (_slowHold == this)
                _slowHold = null;
            if (player != null)
                player.isMovementHindered = Math.Max(player.isMovementHindered - 1, 0);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] victim slow end robot {_robotId} serial {serial} reason {reason}"));
        }

        // The player in the catch's slot while they are still its client, controlled and alive; otherwise null.
        private static PlayerControllerB CatchPlayer(in Type05State state)
        {
            PlayerControllerB player = VictimRpc.FromSlot(state.CatchSlot);
            return player != null && player.actualClientId == state.CatchClientId && player.isPlayerControlled && !player.isPlayerDead
                ? player
                : null;
        }

        // Every machine: while the state holds a victim still in their slot, alive and controlled, they hang from the
        // socket; the victim's own machine shows them only while its own hold of that serial waits for the launch.
        private void Present(in Type05State state)
        {
            int serial = state.CatchSerial;
            PlayerControllerB player = null;
            if (state.CatchStage == Type05CatchStage.Held && serial > 0 && _socket != null)
            {
                player = CatchPlayer(state);
                if (player != null && IsLocal(player) && !(_holding && _holdSerial == serial && !_launched))
                    player = null;
            }

            if (_shown != null && (player != _shown || serial != _shownSerial))
                StopPresenting();
            if (player == null)
                return;

            if (_shown == null)
            {
                if (serial <= _shownSerial)
                    return;

                _shown = player;
                _shownSerial = serial;
                _shownHeadHeight = player == _posed ? _pose.RestHeadHeight : HeadHeight(player);
                _shownFloor = player.transform.position.y;
                player.inSpecialInteractAnimation = true;
                player.inAnimationWithEnemy = _robot;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] catch present robot {_robotId} serial {serial} victimActual {state.CatchClientId} peer {Peer} anchor {Plugin.GrabSocketName} headHeight {_shownHeadHeight:F2} floorClamped {Type05AI.Flag(_socket.position.y - _shownHeadHeight < _shownFloor)}"));
            }

            player.transform.SetPositionAndRotation(HeldRoot(_socket.position, _shownHeadHeight, _shownFloor),
                Quaternion.Euler(0f, _robot.transform.eulerAngles.y + 180f, 0f));
        }

        // The presenter lets its player go: the flags clear while they name this robot, except while this machine's own
        // hold owns them.
        private void StopPresenting()
        {
            PlayerControllerB player = _shown;
            _shown = null;
            if (player == null || (_holding && player == _local) || player.inAnimationWithEnemy != _robot)
                return;

            player.inAnimationWithEnemy = null;
            player.inSpecialInteractAnimation = false;
        }

        // Every machine, before the animation pass: steps the victim clips' plan from the robot's clock and the catch, ends
        // and begins the overlay where the plan's serial changes, and poses the body. The posed player stays valid while they
        // are the catch's player and, on their own machine, their own hold of the serial is live or landed them. The landing
        // is the local hold's on the victim's machine; every other machine sees the posed body land when the floor is under
        // its root once the flight may land. A pose that begins ends another robot's pose on the same body.
        private void StepPose()
        {
            if (_robot == null || !_robot.IsSpawned || !Type05VictimClips.Ready || Plugin.CatchTimelines == null)
            {
                ClosePose(0, "unready");
                return;
            }

            // The body's Animator went away under the overlay: the surviving bones and rig weights go back.
            if (_play.Serial != 0 && !_pose.Live)
                ClosePose(0, "lost");

            Type05State state = _robot.State;
            int serial = state.CatchSerial;
            double elapsed = _robot.ServerNow - state.ClipStartTime;
            if (_play.Serial == serial && _play.Clip == Type05VictimClip.GrabEnd && _play.Time > Type05CatchTuning.MayLandAfterSeconds
                && _posedLandedElapsed < 0.0 && _posed != null && !IsLocal(_posed) && OnFloor(_posed))
                _posedLandedElapsed = elapsed;

            PlayerControllerB player = CatchPlayer(state);
            bool local = player != null && IsLocal(player);
            bool landed = _play.Serial == serial && _posedLandedElapsed >= 0.0;
            Type05VictimInput input = new Type05VictimInput
            {
                Phase = state.Phase,
                RobotClip = state.Clip,
                Elapsed = elapsed,
                Serial = serial,
                Stage = state.CatchStage,
                Valid = player != null && (_play.Serial != serial || player == _posed) && (!local || (_holding && _holdSerial == serial) || landed),
                Dying = PosedDying(),
                LandedElapsed = landed ? _posedLandedElapsed : -1.0,
            };

            int before = _play.Serial;
            bool posing = _play.Step(input, Plugin.CatchTimelines);
            if (before != 0 && _play.Serial != before)
                EndPose(before, serial != before ? "serial" : _posed != null && _posed.isPlayerDead ? "dying-copied" : landed ? "landed" : "ended");
            if (!posing)
                return;

            if (_play.Serial != before)
            {
                ClosePosesOf(player, this, "superseded");
                if (!_pose.Begin(player))
                {
                    int failed = _play.Serial;
                    _play.Close(failed);
                    EndPose(failed, "begin-failed");
                    return;
                }

                _posed = player;
                Plugin.Log.LogInfo(FormattableString.Invariant(
                    $"[Type05] victim pose begin robot {_robotId} serial {serial} peer {Peer} victimActual {state.CatchClientId} clip {_play.Clip} time {_play.Time:F2}"));
            }

            _pose.Pose(_play);
        }

        // Every hold's pose of player but except's ends, its serial closed: one overlay poses a body at a time, and a
        // teleport ends them all.
        private static void ClosePosesOf(PlayerControllerB player, Type05VictimHold except, string reason)
        {
            for (int i = 0; i < Live.Count; i++)
            {
                Type05VictimHold hold = Live[i];
                if (hold != null && hold != except && hold._posed == player)
                    hold.ClosePose(hold._play.Serial, reason);
            }
        }

        // The posed player has died and vanilla's dead body has not copied their pose yet, for at most DeathPoseCapSeconds
        // from when this machine first saw them dead.
        private bool PosedDying()
        {
            PlayerControllerB posed = _posed;
            if (posed == null || !posed.isPlayerDead)
                return false;

            float now = Time.unscaledTime;
            if (_posedDeadAt < 0f)
                _posedDeadAt = now;
            DeadBodyInfo body = posed.deadBody;
            return (body == null || body.playerScript != posed) && now - _posedDeadAt < DeathPoseCapSeconds;
        }

        // The floor is under the player's root: what the player's controller collides with, triggers ignored.
        private static bool OnFloor(PlayerControllerB player) =>
            Physics.Raycast(player.transform.position + Vector3.up * LandRayRaise, Vector3.down, LandRayLength, Type05PlayerCapsule.MaskOf(player),
                QueryTriggerInteraction.Ignore);

        // Ends the posed catch, if any, and closes every catch up to serial: none of them is posed again.
        private void ClosePose(int serial, string reason)
        {
            int posed = _play.Serial;
            _play.Close(serial);
            if (posed != 0)
                EndPose(posed, "close:" + reason);
        }

        private void EndPose(int serial, string reason)
        {
            _pose.End();
            _posed = null;
            _posedDeadAt = -1f;
            _posedLandedElapsed = -1.0;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] victim pose end robot {_robotId} serial {serial} peer {Peer} reason {reason}"));
        }

        // The camera's pitch follows the robot's eye, unless another owner moved the camera this frame.
        private void AimCamera()
        {
            Transform eye = _robot.eye;
            if (eye == null)
                return;

            Transform camera = _local.gameplayCamera.transform;
            if (_cameraSampleFrame == Time.frameCount && PlayerLook.CameraMovedByAnotherOwner(camera, _cameraSample))
            {
                if (!_yieldLogged)
                {
                    _yieldLogged = true;
                    Plugin.Log.LogInfo(FormattableString.Invariant(
                        $"[Type05] catch yield robot {_robotId} serial {_holdSerial} peer {Peer} external camera"));
                }

                return;
            }

            Vector3 toEye = eye.position - camera.position;
            float flat = new Vector2(toEye.x, toEye.z).magnitude;
            _pitch = Mathf.Atan2(toEye.y, flat) * Mathf.Rad2Deg;
            _hasPitch = true;
            camera.localEulerAngles = new Vector3(-_pitch, _savedCameraYaw, _savedCameraRoll);
        }

        // The launch: no fall damage builds, the player steps to the host's origin when the way is clear and near, and
        // flies from where they stand, noting whether that is inside the level. The throw's damage waits for the landing.
        private void Launch(PlayerControllerB local, Vector3 origin, float yaw, float speed, float lift, double launchTime, int damage, float slowSeconds, bool allowLethal)
        {
            _launched = true;
            _launchTime = launchTime;
            _launchDamage = damage;
            _launchSlowSeconds = slowSeconds;
            _launchAllowLethal = allowLethal;
            _landed = false;
            _flightTime = 0f;
            local.ResetFallGravity();
            Physics.SyncTransforms();
            CharacterController controller = local.thisController;
            Type05PlayerCapsule capsule = Type05PlayerCapsule.Of(local);
            Vector3 start = local.transform.position;
            Vector3 step = origin - start;
            float length = step.magnitude;
            if (controller.enabled && length > MinOriginStep && length <= MaxOriginStep && !capsule.Sweep(start, origin, out _))
                controller.Move(step);
            _flightOrigin = local.transform.position;
            _launchBlocked = capsule.Blocked(_flightOrigin);
            float radians = yaw * Mathf.Deg2Rad;
            _flightHorizontal = new Vector3(Mathf.Sin(radians), 0f, Mathf.Cos(radians)) * speed;
            _flightVertical = lift;
        }

        // One frame of flight through the controller: a wall stops the horizontal speed, a ceiling the rise, a floor the
        // fall. The first floor after MayLandAfterSeconds of flight, once the host's clock also allows a landing, is the
        // landing, after which gravity keeps the player down.
        private void Fly(PlayerControllerB local)
        {
            CharacterController controller = local.thisController;
            float frame = Math.Min(Time.deltaTime, FlightFrameSeconds);
            if (frame <= 0f || !controller.enabled)
                return;

            int steps = (int)Math.Ceiling(frame / FlightSubstepSeconds);
            float dt = frame / steps;
            float g = Type05CatchTuning.Gravity;
            bool mayLand = Type05CatchRules.MayLand(_robot.ServerNow, _launchTime);
            for (int i = 0; i < steps; i++)
            {
                _flightTime += dt;
                Vector3 motion = _flightHorizontal * dt;
                motion.y = (_flightVertical - 0.5f * g * dt) * dt;
                _flightVertical -= g * dt;
                CollisionFlags flags = controller.Move(motion);
                if ((flags & CollisionFlags.Sides) != 0)
                    _flightHorizontal = Vector3.zero;
                if ((flags & CollisionFlags.Above) != 0 && _flightVertical > 0f)
                    _flightVertical = 0f;
                bool below = (flags & CollisionFlags.Below) != 0;
                if (below && _flightVertical < 0f)
                    _flightVertical = 0f;
                if (!_landed && mayLand && (below || controller.isGrounded) && _flightTime >= Type05CatchTuning.MayLandAfterSeconds)
                    Land(local);
            }
        }

        // The landing: the host hears of it, this machine's pose of the serial fades from it, and the throw's damage applies
        // unless a Damage message already applied it; CheckHold lets go this frame.
        private void Land(PlayerControllerB local)
        {
            _landed = true;
            _landedAt = _robot.ServerNow;
            _flightHorizontal = Vector3.zero;
            Type05State state = _robot.State;
            if (_play.Serial == _holdSerial && _posed == local)
                _posedLandedElapsed = _landedAt - state.ClipStartTime;
            Vector3 travel = local.transform.position - _flightOrigin;
            travel.y = 0f;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch landed robot {_robotId} serial {_holdSerial} peer {Peer} distance {travel.magnitude:F2} flight {_flightTime:F2}"));
            _robot.SendCatchStatus(_holdSerial, Type05CatchStatus.Landed);
            if (_launchDamage > 0 && _ledger.TryApply(_holdSerial, Type05CatchEffect.Damage, state.CatchSerial, state.CatchStage))
                TakeDamage(local, _holdSerial, _launchDamage, _launchAllowLethal, "landing");
        }

        // The local player takes a catch's damage as a Crushing hit, at the landing or from the host's Damage message.
        private void TakeDamage(PlayerControllerB local, int serial, int amount, bool allowLethal, string at)
        {
            int applied = Y4NGZMonsters.Shared.Possession.PossessionMath.CapDamage(amount, local.health, allowLethal);
            if (applied > 0)
                local.DamagePlayer(applied, true, true, CauseOfDeath.Crushing, 0, false, Vector3.zero);
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] victim damage robot {_robotId} serial {serial} amount {applied} (raw {amount}, lethal {Type05AI.Flag(allowLethal)}) at {at}"));
        }

        // The local hold ends where the player is: the serial closes, the flags clear while they name this robot, the view
        // goes back to the player and the lock lets go. Only the controller keeps a player out of the level, so one it never
        // moved clear (never thrown, or thrown from inside the level) who is inside the level at the release goes back to
        // where they stood when the hold began, unless a teleport is placing them.
        private void LetGo(string reason)
        {
            if (!_holding)
                return;

            PlayerControllerB player = _local;
            int serial = _holdSerial;
            bool handPlaced = Type05CatchRules.ReturnsFromGeometry(_launched, _launchBlocked, Teleporting(player));
            _holding = false;
            _launched = false;
            _local = null;
            if (_activeHold == this)
                _activeHold = null;
            _ledger.Cancel(serial);
            bool returned = false;
            if (player != null)
            {
                if (player.inAnimationWithEnemy == _robot)
                {
                    player.inAnimationWithEnemy = null;
                    player.inSpecialInteractAnimation = false;
                }
                else if (player.isPlayerDead && player.inAnimationWithEnemy == null)
                    player.inSpecialInteractAnimation = false;

                HandBackView(player);
                player.ResetFallGravity();
                PlayerInputLock.Release(player, LockHolder);
                Physics.SyncTransforms();
                returned = handPlaced && ReturnFromGeometry(player);
            }

            if (_shown != null && _shown == player)
                StopPresenting();
            bool lockOwned = player != null && PlayerInputLock.IsHeld(player, LockHolder);
            bool shownPinned = player != null && _shown == player;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch release robot {_robotId} serial {serial} reason {reason} peer {Peer} lockOwned {(lockOwned ? 1 : 0)} pin {(shownPinned ? 1 : 0)} returned {(returned ? 1 : 0)} pendingEffects 0"));
        }

        // A player still this machine's, alive and claimed by no enemy, whose capsule overlaps the level where the hold let
        // them go, goes back to where they stood when the hold began.
        private bool ReturnFromGeometry(PlayerControllerB player)
        {
            if (player.isPlayerDead || !player.isPlayerControlled || !IsLocal(player) || player.actualClientId != _holdClientId
                || player.inAnimationWithEnemy != null || !Type05PlayerCapsule.Of(player).Blocked(player.transform.position))
                return false;

            _returning = player;
            try
            {
                player.TeleportPlayer(_standFeet);
            }
            finally
            {
                _returning = null;
            }

            return true;
        }

        // A living player still this machine's keeps the pitch the hold last showed, within vanilla's limits, with the
        // camera's yaw and roll from before the hold; otherwise the camera and cameraUp go back as they were. A living
        // player's look is marked unsent, so vanilla sends the body's yaw and the pitch on its next look update.
        private void HandBackView(PlayerControllerB player)
        {
            Transform camera = player.gameplayCamera.transform;
            bool own = !player.isPlayerDead && player.isPlayerControlled && IsLocal(player);
            if (own && _hasPitch)
            {
                PlayerLook.HandBackPitch(player, Plugin.Log, HeldViewMath.CameraUpForHeldPitch(_pitch),
                    _savedCameraYaw, _savedCameraRoll);
            }
            else
            {
                if (_savedCameraUpValid)
                    PlayerLook.WriteCameraUp(player, Plugin.Log, _savedCameraUp);
                camera.localRotation = _savedCameraRotation;
            }

            if (own)
                PlayerLook.InvalidateSentLook(player, Plugin.Log);
        }

        private void LogApply(int serial, Type05CatchEffect effect, ulong clientId, string refusal)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] catch effect-apply robot {_robotId} serial {serial} effect {effect} peer {Peer} victimActual {clientId} localVictim 1 applied {(refusal == null ? 1 : 0)} reason {refusal ?? "ok"}"));
        }

        // The local hold lets go and tells the host how its serial ended: Cancelled, or KillRefused for a refused kill.
        private void LetGoAndReport(string reason, Type05CatchStatus status = Type05CatchStatus.Cancelled)
        {
            if (!_holding)
                return;

            int serial = _holdSerial;
            LetGo(reason);
            if (_robot != null)
                _robot.SendCatchStatus(serial, status);
        }

        /// <summary>The player is this machine's own.</summary>
        internal static bool IsLocal(PlayerControllerB player)
        {
            GameNetworkManager game = GameNetworkManager.Instance;
            return game != null && player == game.localPlayerController;
        }

        private static ulong Peer => NetworkManager.Singleton != null ? NetworkManager.Singleton.LocalClientId : 0UL;
    }
}
