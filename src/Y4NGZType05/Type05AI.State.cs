using System;
using Unity.Netcode;
using UnityEngine;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        private readonly NetworkVariable<Type05NetState> _state = new NetworkVariable<Type05NetState>(
            new Type05NetState { Value = Type05State.Initial });

        private ScanNodeProperties _scanNode;
        private Collider _scanCollider;
        private bool _scanNodeApplied;

        /// <summary>The robot's state as the host last wrote it.</summary>
        internal Type05State State => _state.Value.Value;

        // The one clip clock: the host writes ClipStartTime, the walk anchor and every clip end with it and every machine
        // samples with it.
        internal double ServerNow => NetworkManager != null ? NetworkManager.ServerTime.Time : Time.timeAsDouble;

        // The host's rule clock: game time, which lc_timescale scales together with the agent's movement. Deadlines,
        // waits, write floors, skip memory and the leg log's seconds run on it.
        private static double RuleNow => Time.timeAsDouble;

        // Initial sync raises no OnValueChanged on a client, so the spawn value is applied here: its body, lamp, clip,
        // sense, damage and blood, so a machine joining mid-verify logs the elapsed time it shows.
        private void OnNetworkSpawnState()
        {
            _scanNode = GetComponentInChildren<ScanNodeProperties>(true);
            _scanCollider = _scanNode != null ? _scanNode.GetComponent<Collider>() : null;
            _scanNodeApplied = false;
            _state.OnValueChanged += OnStateChanged;
            ApplyState(State, true, true, true);
            ApplyDamage(State, State, true);
            ApplyBodies(State, State, true);
            ApplyBlood(State, State, true);
            Type05CctvBridge.OnRobotChanged();
        }

        private void OnNetworkDespawnState()
        {
            _state.OnValueChanged -= OnStateChanged;
        }

        // While a sense runs it owns the look: every write carries the sense's look target, or none, whatever the work
        // loop's builders did to the look.
        private void WriteState(Type05State state)
        {
            if (!IsServer)
                return;

            if (state.SensePhase != Type05SensePhase.None)
                state = Type05ClipPlan.WithLook(state, _senseHasLook, _senseLook.x, _senseLook.y, _senseLook.z);
            AudioStateWrite(State, state);
            _state.Value = new Type05NetState { Value = state };
            if (_turn.Open)
                _turn.Writes++;
        }

        private void OnStateChanged(Type05NetState previous, Type05NetState current)
        {
            Type05State was = previous.Value;
            Type05State now = current.Value;
            bool lampVisualChanged = was.HeadLampOn != now.HeadLampOn
                || !was.HeadLampRange.Equals(now.HeadLampRange)
                || !was.HeadLampBeamWidth.Equals(now.HeadLampBeamWidth)
                || was.Phase != now.Phase
                || was.CatchStage != now.CatchStage;
            bool lampConfigOrToggle = was.HeadLampOn != now.HeadLampOn
                || !was.HeadLampRange.Equals(now.HeadLampRange)
                || !was.HeadLampBeamWidth.Equals(now.HeadLampBeamWidth);
            ApplyState(now,
                was.Phase != now.Phase || was.Clip != now.Clip,
                was.SensePhase != now.SensePhase || was.TargetSlot != now.TargetSlot || !was.VerifyStartTime.Equals(now.VerifyStartTime),
                lampVisualChanged,
                lampConfigOrToggle);
            ApplyDamage(was, now, false);
            ApplyBodies(was, now, false);
            ApplyBlood(was, now, false);
            Type05CctvBridge.OnRobotChanged();
        }

        // Shows a state on this machine: shows a new lamp, shows the torch while it works a door, guards the door a seal
        // names, updates the scan node, and logs a new phase or clip and a new sense or lamp.
        private void ApplyState(Type05State state, bool newClip, bool newSense, bool newLamp, bool logLamp = true)
        {
            ApplyTorch(state);
            ApplySealGuard(state);
            ApplyScanNode(state);
            if (newLamp)
                ApplyLamp(state);
            if (newClip && VerboseLog)
                LogState(state);
            if ((newSense || (newLamp && logLamp)) && VerboseLog)
                LogSense(state);
        }

        // Updates the robot's HUD scan node description, color type and scannability from its phase and sense.
        private void ApplyScanNode(in Type05State state)
        {
            Type05ScanNodeStatus status = Type05ScanNodeRules.ForRobot(state.Phase, state.SensePhase);
            if (_scanNode != null)
            {
                if (!_scanNodeApplied || _scanNode.subText != status.SubText)
                    _scanNode.subText = status.SubText;
                if (!_scanNodeApplied || _scanNode.nodeType != status.NodeType)
                    _scanNode.nodeType = status.NodeType;
            }

            if (_scanCollider != null && (!_scanNodeApplied || _scanCollider.enabled != status.Scannable))
                _scanCollider.enabled = status.Scannable;
            _scanNodeApplied = true;
        }

        // The host's and a client's lines at one server time give the client's position error and clip time.
        private void LogState(in Type05State state)
        {
            double now = ServerNow;
            float walkPhase = Type05WalkPhase.Predict(state.WalkPhase, state.WalkAnchorTime, state.WalkRate, now,
                !Type05ClipPlan.IsChaseStart((Type05Clip)state.Clip));
            Type05ClipPlan.Pose(state, now, walkPhase, Plugin.ClipLengths, out Type05Clip clip, out float time);
            Vector3 position = transform.position;
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] state {state.Phase} {Type05ClipPlan.StateName(clip)} at clip time {time:F3} (server time {now:F3}), pos ({position.x:F2}, {position.y:F2}, {position.z:F2}) yaw {transform.eulerAngles.y:F1}"));
        }

        // Every machine, at a new sense or lamp: the sense, its target and, verifying, the server time since the verify
        // began and the phase that gives, so a machine that joins mid-verify shows the host's elapsed time.
        private void LogSense(in Type05State state)
        {
            double now = ServerNow;
            string verify = "-";
            if (state.SensePhase == Type05SensePhase.Verifying)
            {
                double elapsed = now - state.VerifyStartTime;
                Type05VerifyPhase phase = Type05Verify.Phase(elapsed, false, false, out _);
                string shown = phase == Type05VerifyPhase.Scanning || phase == Type05VerifyPhase.Grace ? phase.ToString() : "ending";
                verify = FormattableString.Invariant($"{shown} at {elapsed:F3} s");
            }

            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] sense state robot {NetworkObjectId} {state.SensePhase} target {state.TargetSlot}, verify {verify} (server time {now:F3}), look {(state.HasLookTarget ? "on" : "off")}, lamp {(state.HeadLampOn ? "on" : "off")} {state.HeadLampRange:F2} m {state.HeadLampBeamWidth:F1} deg"));
        }
    }
}
