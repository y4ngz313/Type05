using System;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;

namespace Y4NGZType05.Patches
{
    // The noises a player makes on the host's copy of them: a footstep (the host's own player through
    // PlayFootstepLocal, a remote one through PlayFootstepServer), a hard landing (the host's own lands, a remote one
    // through LandFromJumpRpc) and the release of an item with a drop sound (the host's own discard, a remote one
    // through the throw ClientRpc). Each passes facts only to the robot that takes players' noises.
    [HarmonyPatch(typeof(PlayerControllerB))]
    internal static class Type05PlayerHearingPatches
    {
        [HarmonyPatch(nameof(PlayerControllerB.PlayFootstepSound))]
        [HarmonyPostfix]
        private static void PlayFootstepSoundPostfix(PlayerControllerB __instance)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null)
                return;

            // Vanilla's own sprint test in this method: the owner's flag, else the body animator's state.
            bool sprinting = __instance.IsOwner ? __instance.isSprinting : __instance.playerBodyAnimator.GetCurrentAnimatorStateInfo(0).IsTag("Sprinting");
            mind.HearPlayer(Type05NoiseSource.Footstep, __instance, __instance.transform.position, __instance.isCrouching, sprinting, 0UL);
        }

        [HarmonyPatch("PlayHitGroundAudio")]
        [HarmonyPostfix]
        private static void PlayHitGroundAudioPostfix(PlayerControllerB __instance, bool hitHard)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null || !hitHard)
                return;

            mind.HearPlayer(Type05NoiseSource.HardLanding, __instance, __instance.transform.position, __instance.isCrouching, false, 0UL);
        }

        // Vanilla has parented the item to the ship or the props container and stored its landing point local to that
        // parent, so the noise is at the landing point in world space, keyed by the item's network object.
        [HarmonyPatch(nameof(PlayerControllerB.SetObjectAsNoLongerHeld))]
        [HarmonyPostfix]
        private static void SetObjectAsNoLongerHeldPostfix(PlayerControllerB __instance, GrabbableObject dropObject)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null || dropObject == null || dropObject.itemProperties == null || dropObject.itemProperties.dropSFX == null)
                return;

            Vector3 dropPosition = dropObject.transform.parent != null
                ? dropObject.transform.parent.TransformPoint(dropObject.targetFloorPosition)
                : dropObject.targetFloorPosition;
            mind.HearPlayer(Type05NoiseSource.DroppedItem, __instance, dropPosition,
                false, false, dropObject.NetworkObjectId);
        }
    }

    // A shovel or sign hit, read where the server runs the hit's ServerRpc body: NGO enters that method once at its
    // Execute stage on the server for every hit (the host's own call also enters it once at the Send stage), so only an
    // Execute entry counts. The stage is NGO's internal field NetworkBehaviour.__rpc_exec_stage, resolved once when the
    // patches load; without it the patch is skipped for the session.
    [HarmonyPatch(typeof(Shovel))]
    internal static class Type05ShovelHearingPatches
    {
        private const string StageField = "__rpc_exec_stage";
        private const string ExecuteStage = "Execute";

        private static bool _prepared;
        private static AccessTools.FieldRef<NetworkBehaviour, int> _stage;
        private static int _execute;

        [HarmonyPrepare]
        private static bool Prepare()
        {
            if (_prepared)
                return _stage != null;

            _prepared = true;
            FieldInfo field = typeof(NetworkBehaviour).GetField(StageField, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            string failure = field == null || !field.FieldType.IsEnum ? "no such enum field" : null;
            if (failure == null)
            {
                try
                {
                    _execute = Convert.ToInt32(Enum.Parse(field.FieldType, ExecuteStage));
                    _stage = AccessTools.FieldRefAccess<NetworkBehaviour, int>(field);
                }
                catch (Exception e)
                {
                    failure = e.Message;
                }
            }

            if (_stage == null)
                Plugin.Log.LogWarning($"[Type05] hearing: NetworkBehaviour.{StageField} cannot be read ({failure}); shovel hits are not heard this session.");
            return _stage != null;
        }

        // Read-only: changes no argument and never skips the original.
        [HarmonyPatch(nameof(Shovel.HitShovelServerRpc))]
        [HarmonyPrefix]
        private static void HitShovelServerRpcPrefix(Shovel __instance)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null || _stage(__instance) != _execute)
                return;

            PlayerControllerB player = __instance.playerHeldBy;
            if (player != null)
                mind.HearPlayer(Type05NoiseSource.ShovelHit, player, player.transform.position, false, false, 0UL);
        }
    }

    // A player's shot: the shooter's own ShootGun, or the copy the ClientRpc runs on every other machine. A gun an
    // enemy holds is no player's.
    [HarmonyPatch(typeof(ShotgunItem))]
    internal static class Type05ShotgunHearingPatches
    {
        [HarmonyPatch(nameof(ShotgunItem.ShootGun))]
        [HarmonyPostfix]
        private static void ShootGunPostfix(ShotgunItem __instance)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null)
                return;

            PlayerControllerB player = __instance.playerHeldBy;
            if (player != null && !__instance.isHeldByEnemy)
                mind.HearPlayer(Type05NoiseSource.Shotgun, player, player.transform.position, false, false, 0UL);
        }
    }

    // An explosion with a damage range of ExplosionMinRangeUnits or more, from no player.
    [HarmonyPatch(typeof(Landmine))]
    internal static class Type05ExplosionHearingPatches
    {
        [HarmonyPatch(nameof(Landmine.SpawnExplosion))]
        [HarmonyPostfix]
        private static void SpawnExplosionPostfix(Vector3 explosionPosition, float damageRange)
        {
            Type05AI listening = Type05AI.Listening;
            if (listening != null && damageRange >= Type05BodyTuning.Metres(Type05SensesTuning.ExplosionMinRangeUnits))
                listening.HearExplosion(explosionPosition);
        }
    }

    // A flashlight click: the owner's use, or the copy ActivateItemRpc runs on every other machine for an item that
    // syncs its use (the flashlight and the pro-flashlight do). Only those two call it: a battery running out and a
    // pocket or equip switch do not.
    [HarmonyPatch(typeof(FlashlightItem))]
    internal static class Type05FlashlightHearingPatches
    {
        [HarmonyPatch(nameof(FlashlightItem.ItemActivate))]
        [HarmonyPostfix]
        private static void ItemActivatePostfix(FlashlightItem __instance)
        {
            Type05AI mind = Type05AI.NoiseMind;
            if (mind == null)
                return;

            PlayerControllerB player = __instance.playerHeldBy;
            if (player != null)
                mind.HearPlayer(Type05NoiseSource.Flashlight, player, player.transform.position, false, false, 0UL);
        }
    }
}
