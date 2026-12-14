using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Y4NGZType05.World;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05
{
    public sealed partial class Type05AI
    {
        // The robots spawned on this machine.
        private static readonly List<Type05AI> Live = new List<Type05AI>();

        // The countdown vanilla's EnemyAI.Update runs DoAIInterval at; private in EnemyAI.
        private static readonly AccessTools.FieldRef<EnemyAI, float> VanillaInterval =
            AccessTools.FieldRefAccess<EnemyAI, float>("updateDestinationInterval");

        // Vanilla's smoothing velocity toward serverPosition, private in EnemyAI; looked up at the first transfer, and
        // null, logged once, when this game lacks it.
        private static AccessTools.FieldRef<EnemyAI, Vector3> _vanillaVelocity;
        private static bool _vanillaVelocityLooked;

        private bool _isMind;
        private bool _declined;

        /// <summary>A robot spawned on this machine stands in body index's place.</summary>
        internal static bool AnyNamesBody(int body) => TryGetNaming(body, out _);

        /// <summary>The robot spawned on this machine that stands in body index's place; false when none does.</summary>
        internal static bool TryGetNaming(int body, out Type05AI robot)
        {
            for (int i = 0; i < Live.Count; i++)
            {
                if (Live[i] != null && Live[i].State.BodyIndex == body)
                {
                    robot = Live[i];
                    return true;
                }
            }

            robot = null;
            return false;
        }

        /// <summary>
        /// Despawns, on the server, every robot still spawned without touching the power budget, then forgets
        /// them all; returns how many it despawned.
        /// </summary>
        internal static int DespawnAll()
        {
            int despawned = 0;
            // A despawn removes that robot from Live, so the walk runs from the end.
            for (int i = Live.Count - 1; i >= 0; i--)
            {
                Type05AI ai = Live[i];
                if (ai != null && ai.IsServer && ai.IsSpawned)
                {
                    ai.removedPowerLevel = true;
                    ai.NetworkObject.Despawn();
                    despawned++;
                }
            }

            Live.Clear();
            return despawned;
        }

        /// <summary>Host: the held mind's time has come; the robot standing in the body's place wakes.</summary>
        internal void BeginWaking()
        {
            Type05State state = State;
            WriteState(Type05ClipPlan.BeginWaking(state, ServerNow, state.BodyIndex));
        }

        private void OnNetworkSpawnBodies()
        {
            // The host turns updatePosition on at the robot's first walk (Type05AI.Motion), so until then an enabled
            // agent inside a body's carved NavMesh hole cannot snap the robot to the hole's edge; a client keeps both off.
            if (agent != null)
            {
                agent.updatePosition = false;
                agent.updateRotation = false;
            }

            Live.Add(this);
            if (IsServer)
            {
                DecideSpawn();
            }
            else if (State.BodyIndex != Type05State.NoBody && (State.Phase == Type05Phase.Dormant || State.Phase == Type05Phase.Waking))
            {
                // The agent was enabled before updatePosition went off, so it may have snapped this client's robot to
                // the edge of the hole the body still carves here; vanilla Start copies this pose into serverPosition.
                // Held, waking or rebooting, the robot stands at the transfer pose: the place it took or it reboots at.
                Type05State state = State;
                transform.SetPositionAndRotation(new Vector3(state.TransferX, state.TransferY, state.TransferZ),
                    Quaternion.Euler(0f, state.TransferYaw, 0f));
            }

            // Both yaws start at 0, so a non-owner would face world +Z and the owner would send a turn it never made.
            float yaw = transform.eulerAngles.y;
            VanillaEnemyYaw.Target(this) = yaw;
            VanillaEnemyYaw.Previous(this) = yaw;
        }

        // Server, inside Spawn: whatever the robot becomes is in the spawn message built after this.
        private void DecideSpawn()
        {
            if (!Type05Wake.TryTake(out Type05SpawnDecision decision))
                decision = Type05Wake.OnUnannouncedSpawn();

            Type05State state = Type05State.Initial;
            switch (decision.Outcome)
            {
                case Type05SpawnOutcome.WakeNow:
                    state = BecomeMindAt(decision.Body, state);
                    WriteState(Type05ClipPlan.BeginWaking(state, ServerNow, decision.Body));
                    break;
                case Type05SpawnOutcome.Hold:
                    state = BecomeMindAt(decision.Body, state);
                    WriteState(Type05ClipPlan.Dormant(state, ServerNow, decision.Body));
                    break;
                case Type05SpawnOutcome.RiseInPlace:
                    BecomeMind();
                    WriteState(Type05ClipPlan.BeginWaking(state, ServerNow, Type05State.NoBody));
                    break;
                default:
                    // Removed in Start: never inside its own OnNetworkSpawn.
                    _declined = true;
                    Plugin.Log.LogInfo($"[Type05] robot spawn declined ({decision.Outcome}, {decision.Source}); it removes itself.");
                    break;
            }

            // A direct spawn never charged the power budget, so its removal must not refund it.
            if (_isMind && decision.Source == Type05SpawnSource.Forced)
                removedPowerLevel = true;
        }

        private void BecomeMind()
        {
            _isMind = true;
            Type05Wake.SetMind(this);
        }

        // The mind stands exactly in the body's place and takes the body: its prop stays, hidden on every machine by its
        // Active state, the host's ledger of every body starts, and the returned state records that place as the transfer
        // pose of generation 0.
        private Type05State BecomeMindAt(int body, Type05State state)
        {
            BecomeMind();
            if (Type05Bodies.TryGetPose(body, out Vector3 position, out float yaw))
                transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            if (Type05Body.TryGet(body, out Type05Body prop))
            {
                Type05BodyState taken = prop.State;
                taken.Mode = Type05BodyMode.Active;
                prop.WriteState(taken);
            }

            StartLedger(body);
            Vector3 place = transform.position;
            state.TransferX = place.x;
            state.TransferY = place.y;
            state.TransferZ = place.z;
            state.TransferYaw = transform.eulerAngles.y;
            return state;
        }

        // Server, after this robot's spawn message is queued: a declined robot removes itself.
        private void StartBodies()
        {
            if (!IsServer || !_declined)
                return;

            removedPowerLevel = true;
            if (NetworkObject != null && NetworkObject.IsSpawned)
                NetworkObject.Despawn();
        }

        // Every machine, at every state apply: a live new transfer snaps a client's robot to its new place and clears the
        // presentation (a spawn only logs the generation it shows), then the bodies the robot named before and names now
        // show or hide by the hide rule.
        private void ApplyBodies(in Type05State previous, in Type05State state, bool spawn)
        {
            if (spawn)
            {
                LogTransfer("none", state, true);
                Type05Body.RefreshLocal(state.BodyIndex);
                return;
            }

            if (previous.TransferGeneration != state.TransferGeneration)
                ApplyTransfer(previous.TransferGeneration, state);
            if (previous.BodyIndex != state.BodyIndex)
            {
                Type05Body.RefreshLocal(previous.BodyIndex);
                Type05Body.RefreshLocal(state.BodyIndex);
            }
        }

        // A client's robot snaps to the transfer pose with vanilla's smoothing settled, so it never glides from the old
        // body; the host warped its own already. Then this machine's presentation forgets the old place.
        private void ApplyTransfer(int previousGeneration, in Type05State state)
        {
            if (!IsServer)
            {
                Vector3 place = new Vector3(state.TransferX, state.TransferY, state.TransferZ);
                transform.SetPositionAndRotation(place, Quaternion.Euler(0f, state.TransferYaw, 0f));
                serverPosition = place;
                VanillaEnemyYaw.Target(this) = state.TransferYaw;
                SettleVanillaVelocity();
            }

            ResetPresentation();
            LogTransfer(previousGeneration.ToString(CultureInfo.InvariantCulture), state, false);
        }

        private void SettleVanillaVelocity()
        {
            if (!_vanillaVelocityLooked)
            {
                _vanillaVelocityLooked = true;
                FieldInfo field = AccessTools.Field(typeof(EnemyAI), "tempVelocity");
                if (field != null && field.FieldType == typeof(Vector3))
                    _vanillaVelocity = AccessTools.FieldRefAccess<EnemyAI, Vector3>(field);
                else
                    Plugin.Log.LogError("[Type05] EnemyAI.tempVelocity is missing; a client's robot snaps to a new body without settling vanilla's smoothing.");
            }

            if (_vanillaVelocity != null)
                _vanillaVelocity(this) = Vector3.zero;
        }

        private void LogTransfer(string previousGeneration, in Type05State state, bool spawn)
        {
            Plugin.Log.LogInfo(FormattableString.Invariant(
                $"[Type05] handover apply robot {NetworkObjectId} (server time {ServerNow:F3}): gen {previousGeneration} -> {state.TransferGeneration}, body {state.BodyIndex}, pose ({state.TransferX:F2}, {state.TransferY:F2}, {state.TransferZ:F2}) yaw {state.TransferYaw:F1}, spawn {Flag(spawn)}"));
        }

        private void OnNetworkDespawnBodies()
        {
            Live.Remove(this);
            if (IsServer && _isMind)
                Type05Wake.OnMindRemoved(this, State.BodyIndex);
            // A body this robot stood in shows again on this machine, unless the mind's removal took it away.
            Type05Body.RefreshLocal(State.BodyIndex);
        }
    }
}
