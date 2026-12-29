using System;
using System.Collections.Generic;
using System.Reflection;
using GameNetcodeStuff;
using HarmonyLib;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Y4NGZMonsters.Shared;

namespace Y4NGZType05.World
{
    /// <summary>
    /// One door on this machine, on the DoorLock's object from the door's Awake: the closed leaf as the door spawns
    /// (the leaf's solid colliders in the frame of the door's network root, which never moves), the guard that keeps a
    /// welded or sealing door from opening, and, on a weld's primary door, the weld itself under that root: one object
    /// on the interactable layer with a solid blocker over the closed leaves, a thicker trigger players aim at to break
    /// it, a carving obstacle and a seam on each face. A robot's door ledger (Type05AI.DoorLedger) applies and releases
    /// welds and seal guards; the door patches (Type05DoorPatches) ask the guard.
    /// </summary>
    internal sealed class Type05WeldHold : MonoBehaviour
    {
        // The weld prompt's owner in Y4NGZ Core's critical prompt, reached by name.
        private const string PromptOwner = "type05-weld";
        private const string PromptTypeName = "Y4NGZCompany.Experience.UITheme.HudCriticalPrompt, Y4NGZCore";

        private const string WeldObjectName = "Type05Weld";
        // The tag and layer vanilla's hover ray takes an InteractTrigger from, as on a door's own leaf.
        private const string InteractTag = "InteractTrigger";
        private const int InteractableLayer = 9;
        // The vanilla action the weld's trigger takes (holdInteraction off); its prompt names the player's binding.
        private const string InteractAction = "Interact";
        // Map icons sit on this layer; they are no part of the leaf.
        private const int MapRadarLayer = 14;

        // Metres the blocker stands proud of each closed leaf face, so a player's aim meets it before the leaf.
        private const float BlockerMargin = 0.02f;
        // Metres the break trigger reaches past the door's own trigger zone on each face and past the blocker's edges.
        private const float TriggerMargin = 0.05f;
        // A door whose solid leaf parts lie further apart than this share of its width has two leaves meeting in the
        // middle.
        private const float PairedLeafSpread = 0.4f;

        // The seam's and joint's world scale along the face's width, up and out of the face: the seam at 1.4 times
        // (1.6, 1, 3), the joint at (1, 1, 2.5).
        private static readonly Vector3 SeamScale = new Vector3(2.24f, 1.4f, 4.2f);
        private static readonly Vector3 JointScale = new Vector3(1f, 1f, 2.5f);

        private static readonly Vector3[] Corners = new Vector3[8];
        private static readonly int[] Faces = { -1, 1 };
        private static readonly object[] PromptArgs = { PromptOwner };

        // Whether a door stands open; private in DoorLock.
        private static readonly AccessTools.FieldRef<DoorLock, bool> DoorOpenedRef =
            AccessTools.FieldRefAccess<DoorLock, bool>("isDoorOpened");

        // Every hold with a guard; the patches pass at once while it is empty.
        private static readonly List<Type05WeldHold> Guarding = new List<Type05WeldHold>();

        // The hold whose weld the local player is aiming at, which began the prompt.
        private static Type05WeldHold _prompted;
        private static bool _promptResolved;
        private static MethodInfo _promptBegin;
        private static MethodInfo _promptEnd;

        private Animator _animator;
        private Collider[] _leaf;

        // Guards: the robot whose applied weld covers this door and the robots whose seals hold it, made on the first
        // seal; listed tells whether Guarding lists this hold.
        private Type05AI _weldOwner;
        private List<Type05AI> _sealOwners;
        private bool _listed;

        // The applied weld, on the primary door only.
        private Type05WeldHold _twin;
        private GameObject _weld;
        private BoxCollider _blocker;
        private InteractTrigger _trigger;
        private string _tipKey;
        private int _tipLeft;
        private int _seams;

        internal DoorLock Door { get; private set; }

        internal AnimatedObjectTrigger Picture { get; private set; }

        /// <summary>The door's network root, the frame every leaf measure and the seam anchor are in.</summary>
        internal Transform Frame { get; private set; }

        /// <summary>The closed leaves' solid colliders as the door spawned, in Frame space.</summary>
        internal Bounds LeafBox { get; private set; }

        internal bool HasLeafBox { get; private set; }

        /// <summary>The Frame axis through the leaf (0 for x, 2 for z): the one along which the closed leaf is thinner.</summary>
        internal int ThicknessAxis { get; private set; }

        /// <summary>Metres from the leaf's middle plane to the far side of the door's own trigger zone.</summary>
        internal float TriggerReach { get; private set; }

        /// <summary>Where the leaf's animator, its hinge, stands, in Frame space.</summary>
        internal Vector3 Hinge { get; private set; }

        /// <summary>The door has two leaves meeting in the middle under one DoorLock.</summary>
        internal bool PairedLeaves { get; private set; }

        internal Type05DoorStatus AppliedStatus { get; private set; }

        internal int AppliedWeldId { get; private set; }

        internal int AppliedIntegrity { get; private set; }

        /// <summary>The ledger's reconcile pass that last named this door.</summary>
        internal int ReconcilePass { get; set; }

        internal bool Guarded => _weldOwner != null || SealGuarded;

        /// <summary>A robot's seal guards the door.</summary>
        internal bool SealGuarded => _sealOwners != null && _sealOwners.Count > 0;

        /// <summary>The door is guarded and its picture shows it shut, so an open of it is refused.</summary>
        private bool RefusingOpen => Guarded && (Picture == null || !Picture.boolValue);

        /// <summary>The weld shows its seams and blocker here.</summary>
        internal bool WeldShown => _weld != null;

        internal int SeamCount => _seams;

        /// <summary>
        /// The leaf is still there: its animator is enabled and one of its solid colliders is enabled and active.
        /// Another mod that takes the leaf off disables those; the door's own animation may switch its collider off
        /// while the leaf moves, so door work takes only a lasting absence for a removed leaf (Type05LeafWatch).
        /// </summary>
        internal bool LeafPresent
        {
            get
            {
                if (_animator == null || !_animator.enabled || _leaf == null)
                    return false;
                for (int i = 0; i < _leaf.Length; i++)
                {
                    Collider collider = _leaf[i];
                    if (collider != null && collider.enabled && collider.gameObject.activeInHierarchy)
                        return true;
                }

                return false;
            }
        }

        /// <summary>
        /// The leaf's animator is in a transition or in its current state's first pass: the leaf is still moving, and
        /// its animation may switch its colliders off meanwhile.
        /// </summary>
        internal bool LeafMoving =>
            _animator != null && _animator.isActiveAndEnabled && _animator.runtimeAnimatorController != null
            && (_animator.IsInTransition(0) || _animator.GetCurrentAnimatorStateInfo(0).normalizedTime < 1f);

        internal bool DoorOpened => Door != null && DoorOpenedRef(Door);

        /// <summary>Every machine, from DoorLock's Awake: the door's hold, measuring the leaf in its spawned, closed pose.</summary>
        internal static void Attach(DoorLock door)
        {
            if (door != null && !door.TryGetComponent(out Type05WeldHold _))
                Add(door);
        }

        /// <summary>The door's hold, added now (and measured in its current pose) when the door has none.</summary>
        internal static Type05WeldHold Of(DoorLock door)
        {
            if (door == null)
                return null;
            return door.TryGetComponent(out Type05WeldHold hold) ? hold : Add(door);
        }

        /// <summary>The door refuses to open: its hold carries a weld or a seal guard.</summary>
        internal static bool Holds(DoorLock door) =>
            Guarding.Count != 0 && door != null && door.TryGetComponent(out Type05WeldHold hold) && hold.Guarded;

        /// <summary>The door is guarded and shut here: an open of it is refused.</summary>
        internal static bool RefusesOpen(DoorLock door) =>
            Guarding.Count != 0 && door != null && door.TryGetComponent(out Type05WeldHold hold) && hold.RefusingOpen;

        /// <summary>The picture's door is guarded and shut here: an open of it is refused.</summary>
        internal static bool RefusesOpen(AnimatedObjectTrigger picture) =>
            Guarding.Count != 0 && picture != null && picture.TryGetComponent(out Type05WeldHold hold) && hold.RefusingOpen;

        /// <summary>
        /// Host, after refusing an open a client asked for: a robot guarding the door tells every client how the host
        /// shows its picture, so the asker's own copy, which it opened before asking, shuts again.
        /// </summary>
        internal static void ResyncRefusedOpen(AnimatedObjectTrigger picture)
        {
            if (!picture.TryGetComponent(out Type05WeldHold hold))
                return;
            Type05AI owner = hold._weldOwner != null ? hold._weldOwner : hold.SealGuarded ? hold._sealOwners[0] : null;
            if (owner != null)
                owner.HostSendDoorPicture(hold.Door, picture.boolValue);
        }

        private static Type05WeldHold Add(DoorLock door)
        {
            Type05WeldHold hold = door.gameObject.AddComponent<Type05WeldHold>();
            hold.enabled = false;
            hold.Measure(door);
            return hold;
        }

        /// <summary>
        /// Every machine, at a round reset: lets go of every weld, seal guard and the prompt, whichever robot left them,
        /// and logs what it released.
        /// </summary>
        internal static void ReleaseEvery(string reason)
        {
            int holds = 0;
            int seams = 0;
            int prompts = _prompted != null ? 1 : 0;
            EndPrompt(reason);
            while (Guarding.Count > 0)
            {
                Type05WeldHold hold = Guarding[Guarding.Count - 1];
                Guarding.RemoveAt(Guarding.Count - 1);
                if (hold == null)
                    continue;
                hold._listed = false;
                hold._sealOwners?.Clear();
                if (hold.AppliedStatus == Type05DoorStatus.Welded)
                {
                    seams += hold._seams;
                    hold.ReleaseWeld(reason);
                }

                hold._weldOwner = null;
                holds++;
            }

            if (holds > 0 || prompts > 0)
                Plugin.Log.LogInfo($"[Type05] door-reset reason={reason} holds={holds} seams={seams} prompts={prompts}");
        }

        /// <summary>The robot's seal guards the door, beside any other robot's.</summary>
        internal void SetSealOwner(Type05AI ai)
        {
            if (_sealOwners == null)
                _sealOwners = new List<Type05AI>(2);
            if (!_sealOwners.Contains(ai))
                _sealOwners.Add(ai);
            UpdateGuarding();
        }

        /// <summary>The robot's seal no longer guards the door; another robot's still does.</summary>
        internal void ClearSealOwner(Type05AI ai)
        {
            if (_sealOwners != null && _sealOwners.Remove(ai))
                UpdateGuarding();
        }

        /// <summary>The closed leaves of this door and its twin in this door's Frame.</summary>
        internal Bounds GroupBox(Type05WeldHold twin)
        {
            Bounds box = LeafBox;
            if (twin == null || !twin.HasLeafBox || twin.Frame == null || Frame == null)
                return box;

            FillCorners(twin.LeafBox);
            for (int i = 0; i < Corners.Length; i++)
                box.Encapsulate(Frame.InverseTransformPoint(twin.Frame.TransformPoint(Corners[i])));
            return box;
        }

        /// <summary>The Frame's world scale along one of its axes.</summary>
        internal float AxisScale(int axis) => Frame != null ? Mathf.Max(Mathf.Abs(Frame.lossyScale[axis]), 1e-4f) : 1f;

        /// <summary>The applied weld's collider takes up the nearest point to point; false when no weld shows here.</summary>
        internal bool NearestWeldPoint(Vector3 point, out Vector3 nearest)
        {
            nearest = point;
            if (_blocker == null)
                return false;
            nearest = _blocker.ClosestPoint(point);
            return true;
        }

        /// <summary>The collider is part of this door: its leaf, its frame, or the weld on it.</summary>
        internal bool OwnsCollider(Collider collider) => collider != null && Frame != null && collider.transform.IsChildOf(Frame);

        /// <summary>Host: shuts the door through vanilla's networked non-player close when it stands open.</summary>
        internal void CloseNetworked()
        {
            if (Door == null || !Door.IsSpawned)
                return;
            bool pictureOpen = Picture != null && Picture.isBool && Picture.boolValue;
            if (pictureOpen)
                Picture.TriggerAnimationNonPlayer();
            if (pictureOpen || DoorOpened)
                Door.CloseDoorNonPlayerServerRpc();
        }

        /// <summary>Host: opens the door through vanilla's networked enemy open when it stands shut.</summary>
        internal void OpenNetworked()
        {
            if (Door == null || !Door.IsSpawned)
                return;
            bool pictureClosed = Picture != null && Picture.isBool && !Picture.boolValue;
            if (pictureClosed)
                Picture.TriggerAnimationNonPlayer(overrideBool: true);
            if (pictureClosed || !DoorOpened)
                Door.OpenDoorAsEnemyServerRpc();
        }

        /// <summary>Host: unlocks the door on every machine when it is locked.</summary>
        internal void UnlockNetworked()
        {
            if (Door != null && Door.IsSpawned && Door.isLocked)
                Door.UnlockDoorSyncWithServer();
        }

        /// <summary>
        /// A client's own cut: unlocks the door when locked (vanilla's unlock, which plays its sound) and shows it open.
        /// </summary>
        internal void ApplyCutLocal()
        {
            if (Door == null)
                return;
            if (Door.isLocked)
                Door.UnlockDoor();
            ShowPicture(true);
        }

        /// <summary>
        /// A client: shows the picture and the door's open state as the host has them, writing them without their
        /// sounds; a door whose leaf is gone is left as it is. A leaf that is still swinging is not gone, though its
        /// colliders may be off: that is when the host's refusal of an open arrives.
        /// </summary>
        internal void ShowPicture(bool open)
        {
            if (Door == null || (!LeafPresent && !LeafMoving))
                return;
            bool changed = Picture != null && Picture.isBool && Picture.boolValue != open;
            if (changed)
            {
                Picture.boolValue = open;
                if (Picture.triggerAnimator != null)
                    Picture.triggerAnimator.SetBool(Picture.animationString, open);
                if (Picture.triggerAnimatorB != null)
                    Picture.triggerAnimatorB.SetBool("on", open);
            }

            if (changed || DoorOpened != open)
                Door.SetDoorAsOpen(open);
        }

        /// <summary>
        /// Shows the owner's weld on this, the primary, door and its twin: guards both, and builds the weld object over
        /// their closed leaves with the seam at seamLocal (Frame space) on each face.
        /// </summary>
        internal void ApplyWeld(Type05AI owner, Type05WeldHold twin, int weldId, int integrity, Vector3 seamLocal)
        {
            _twin = twin;
            AppliedStatus = Type05DoorStatus.Welded;
            AppliedWeldId = weldId;
            AppliedIntegrity = integrity;
            SetWeldOwner(owner);
            if (twin != null)
                twin.SetWeldOwner(owner);
            if (HasLeafBox && Frame != null)
                BuildWeld(seamLocal);
            UpdateHoverTip();
            enabled = true;
        }

        internal void SetIntegrity(int integrity)
        {
            AppliedIntegrity = integrity;
            UpdateHoverTip();
        }

        /// <summary>Takes the weld down here: the prompt ends, the weld object goes and the guards lift.</summary>
        internal void ReleaseWeld(string reason)
        {
            if (AppliedStatus != Type05DoorStatus.Welded)
                return;
            if (_prompted == this)
                EndPrompt(reason);
            if (_weld != null)
            {
                _weld.SetActive(false);
                Destroy(_weld);
            }

            Type05AI owner = _weldOwner;
            _weld = null;
            _blocker = null;
            _trigger = null;
            _seams = 0;
            AppliedStatus = Type05DoorStatus.None;
            AppliedWeldId = 0;
            AppliedIntegrity = 0;
            SetWeldOwner(null);
            if (_twin != null && _twin._weldOwner == owner)
                _twin.SetWeldOwner(null);
            _twin = null;
            enabled = false;
        }

        // Every machine while a weld shows: the weld takes a press only while the local player's eye is within the
        // host's PressReach of it, and the prompt runs while the player aims at it from there.
        private void Update()
        {
            UpdateHoverTip();
            GameNetworkManager network = GameNetworkManager.Instance;
            PlayerControllerB local = network != null ? network.localPlayerController : null;
            bool alive = local != null && local.isPlayerControlled && !local.isPlayerDead;
            bool inReach = alive && InReach(local);
            if (_trigger != null && _trigger.interactable != inReach)
                _trigger.interactable = inReach;
            if (inReach && _trigger != null && local.hoveringOverTrigger == _trigger)
            {
                if (_prompted != this)
                    BeginPrompt(this);
            }
            else if (_prompted == this)
            {
                EndPrompt(!alive ? "death" : !inReach ? "range" : "look-away");
            }
        }

        private bool InReach(PlayerControllerB player)
        {
            if (_blocker == null || player.gameplayCamera == null)
                return false;
            Vector3 eye = player.gameplayCamera.transform.position;
            return (_blocker.ClosestPoint(eye) - eye).sqrMagnitude <= Type05DoorTuning.PressReach * Type05DoorTuning.PressReach;
        }

        private void OnDestroy()
        {
            if (_prompted == this)
                EndPrompt("destroy");
            Guarding.Remove(this);
        }

        // The local player's interact on the weld: one press, sent to the host through the welding robot.
        private void OnPressed(PlayerControllerB player)
        {
            GameNetworkManager network = GameNetworkManager.Instance;
            if (player == null || network == null || player != network.localPlayerController)
                return;
            if (_weldOwner != null && AppliedStatus == Type05DoorStatus.Welded)
                _weldOwner.SendWeldPress(Door, AppliedWeldId);
        }

        private void SetWeldOwner(Type05AI ai)
        {
            _weldOwner = ai;
            UpdateGuarding();
        }

        // Guarding lists exactly the guarded holds.
        private void UpdateGuarding()
        {
            bool guarded = Guarded;
            if (guarded == _listed)
                return;
            _listed = guarded;
            if (guarded)
                Guarding.Add(this);
            else
                Guarding.Remove(this);
        }

        private void Measure(DoorLock door)
        {
            Door = door;
            Picture = door.TryGetComponent(out AnimatedObjectTrigger picture) ? picture : null;
            NetworkObject root = door.GetComponentInParent<NetworkObject>();
            Frame = root != null ? root.transform : door.transform;
            _animator = Picture != null ? Picture.triggerAnimator : null;
            _leaf = LeafColliders(_animator);
            HasLeafBox = TryMeasure(_leaf, out Bounds box);
            LeafBox = box;
            if (!HasLeafBox)
                return;

            ThicknessAxis = box.size.x * AxisScale(0) <= box.size.z * AxisScale(2) ? 0 : 2;
            Hinge = Frame.InverseTransformPoint(_animator.transform.position);
            PairedLeaves = LeafSpread(box) > PairedLeafSpread * box.size[2 - ThicknessAxis];
            TriggerReach = MeasureTriggerReach(door, box);
        }

        // The leaf's solid colliders under its animator, less the map icons.
        private static Collider[] LeafColliders(Animator animator)
        {
            if (animator == null)
                return Array.Empty<Collider>();
            Collider[] all = animator.GetComponentsInChildren<Collider>();
            int count = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (IsLeafPart(all[i]))
                    all[count++] = all[i];
            }

            Array.Resize(ref all, count);
            return all;
        }

        private static bool IsLeafPart(Collider collider) =>
            collider.enabled && !collider.isTrigger && collider.gameObject.layer != MapRadarLayer;

        private bool TryMeasure(Collider[] colliders, out Bounds box)
        {
            box = default;
            bool any = false;
            for (int i = 0; i < colliders.Length; i++)
            {
                FillCorners(colliders[i]);
                for (int c = 0; c < Corners.Length; c++)
                {
                    Vector3 local = Frame.InverseTransformPoint(Corners[c]);
                    if (any)
                    {
                        box.Encapsulate(local);
                    }
                    else
                    {
                        box = new Bounds(local, Vector3.zero);
                        any = true;
                    }
                }
            }

            return any;
        }

        // The farthest apart two solid leaf parts' centres lie across the door, in Frame space.
        private float LeafSpread(Bounds box)
        {
            int across = 2 - ThicknessAxis;
            float low = float.MaxValue;
            float high = float.MinValue;
            for (int i = 0; i < _leaf.Length; i++)
            {
                float at = Frame.InverseTransformPoint(CentreOf(_leaf[i]))[across];
                low = Mathf.Min(low, at);
                high = Mathf.Max(high, at);
            }

            return _leaf.Length > 1 ? high - low : 0f;
        }

        // Metres from the leaf's middle plane to the far side of the triggers on the door and its interact triggers.
        private float MeasureTriggerReach(DoorLock door, Bounds box)
        {
            float reach = box.extents[ThicknessAxis];
            reach = Mathf.Max(reach, TriggerReachOf(door.gameObject, box));
            if (door.doorTrigger != null)
                reach = Mathf.Max(reach, TriggerReachOf(door.doorTrigger.gameObject, box));
            if (door.doorTriggerB != null)
                reach = Mathf.Max(reach, TriggerReachOf(door.doorTriggerB.gameObject, box));
            return reach * AxisScale(ThicknessAxis);
        }

        private float TriggerReachOf(GameObject owner, Bounds box)
        {
            float reach = 0f;
            Collider[] colliders = owner.GetComponents<Collider>();
            for (int i = 0; i < colliders.Length; i++)
            {
                if (!colliders[i].isTrigger)
                    continue;
                FillCorners(colliders[i]);
                for (int c = 0; c < Corners.Length; c++)
                    reach = Mathf.Max(reach, Mathf.Abs(Frame.InverseTransformPoint(Corners[c])[ThicknessAxis] - box.center[ThicknessAxis]));
            }

            return reach;
        }

        // A box collider's eight corners in world space; any other collider's world bounds' corners.
        private static void FillCorners(Collider collider)
        {
            if (collider is BoxCollider box)
            {
                Vector3 half = box.size * 0.5f;
                Transform transform = box.transform;
                for (int i = 0; i < Corners.Length; i++)
                    Corners[i] = transform.TransformPoint(box.center + Corner(half, i));
                return;
            }

            Bounds bounds = collider.bounds;
            for (int i = 0; i < Corners.Length; i++)
                Corners[i] = bounds.center + Corner(bounds.extents, i);
        }

        // A box's eight corners in its own space.
        private static void FillCorners(Bounds box)
        {
            for (int i = 0; i < Corners.Length; i++)
                Corners[i] = box.center + Corner(box.extents, i);
        }

        // A box collider's centre in world space; any other collider's world bounds' centre.
        private static Vector3 CentreOf(Collider collider) =>
            collider is BoxCollider box ? box.transform.TransformPoint(box.center) : collider.bounds.center;

        private static Vector3 Corner(Vector3 half, int index) => new Vector3(
            (index & 1) != 0 ? half.x : -half.x,
            (index & 2) != 0 ? half.y : -half.y,
            (index & 4) != 0 ? half.z : -half.z);

        private void BuildWeld(Vector3 seamLocal)
        {
            if (_weld != null)
            {
                _weld.SetActive(false);
                Destroy(_weld);
            }

            Bounds leaves = GroupBox(_twin);
            int thick = ThicknessAxis;
            int across = 2 - thick;
            float thickScale = AxisScale(thick);

            Vector3 blockerSize = leaves.size;
            blockerSize[thick] += 2f * BlockerMargin / thickScale;

            float reach = Mathf.Max(TriggerReach, _twin != null ? _twin.TriggerReach : 0f);
            reach = Mathf.Max(reach, leaves.extents[thick] * thickScale + BlockerMargin) + TriggerMargin;
            Vector3 triggerSize = leaves.size;
            triggerSize[thick] = 2f * reach / thickScale;
            triggerSize[across] += 2f * TriggerMargin / AxisScale(across);
            triggerSize.y += 2f * TriggerMargin / AxisScale(1);

            _weld = new GameObject(WeldObjectName);
            _weld.SetActive(false);
            _weld.layer = InteractableLayer;
            _weld.tag = InteractTag;
            _weld.transform.SetParent(Frame, false);

            _blocker = _weld.AddComponent<BoxCollider>();
            _blocker.center = leaves.center;
            _blocker.size = blockerSize;

            BoxCollider zone = _weld.AddComponent<BoxCollider>();
            zone.isTrigger = true;
            zone.center = leaves.center;
            zone.size = triggerSize;

            NavMeshObstacle obstacle = _weld.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = leaves.center;
            obstacle.size = blockerSize;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;

            _trigger = AddTrigger(_weld);
            _tipKey = null;
            _seams = AddSeams(seamLocal, leaves);
            _weld.SetActive(true);
        }

        private InteractTrigger AddTrigger(GameObject weld)
        {
            InteractTrigger trigger = weld.AddComponent<InteractTrigger>();
            trigger.hoverIcon = Door.doorTrigger != null ? Door.doorTrigger.hoverIcon : null;
            trigger.disabledHoverTip = "Too far";
            trigger.interactable = false;
            trigger.oneHandedItemAllowed = true;
            trigger.twoHandedItemAllowed = true;
            trigger.holdInteraction = false;
            trigger.interactCooldown = false;
            trigger.disableTriggerMesh = false;
            trigger.holdingInteractEvent = new InteractEventFloat();
            trigger.onInteractEarlyOtherClients = new InteractEvent();
            trigger.onInteract = new InteractEvent();
            trigger.onInteractEarly = new InteractEvent();
            trigger.onStopInteract = new InteractEvent();
            trigger.onCancelAnimation = new InteractEvent();
            trigger.onInteract.AddListener(OnPressed);
            return trigger;
        }

        private static readonly int ScorchUnlitColorId = Shader.PropertyToID("_UnlitColor");
        private static readonly int ScorchBaseColorId = Shader.PropertyToID("_BaseColor");
        private static Material _sharedScorchMat;
        private static Material _sharedMetalBeadMat;

        // One seam (one leaf) or joint (two leaves) on each face at the anchor's height and place across the door,
        // facing out of the face, at its world scale, backed by a visible charred burn + dark weld bead strip so the
        // sealed door always reads clearly on every interior door asset.
        private int AddSeams(Vector3 seamLocal, Bounds leaves)
        {
            bool joint = _twin != null || PairedLeaves;
            GameObject prefab = joint ? Plugin.WeldJointPrefab : Plugin.WeldSeamPrefab;
            if (prefab == null)
                return 0;

            int thick = ThicknessAxis;
            int across = 2 - thick;
            Vector3 axis = Vector3.zero;
            axis[thick] = 1f;
            Vector3 worldScale = joint ? JointScale : SeamScale;
            Vector3 authored = prefab.transform.localScale;
            Vector3 local = new Vector3(
                authored.x * worldScale.x / AxisScale(2 - thick),
                authored.y * worldScale.y / AxisScale(1),
                authored.z * worldScale.z / AxisScale(thick));
            int count = 0;
            for (int i = 0; i < Faces.Length; i++)
            {
                Vector3 face = seamLocal;
                face[thick] = leaves.center[thick] + Faces[i] * leaves.extents[thick];
                Vector3 facing = Frame.TransformDirection(axis * Faces[i]);
                facing.y = 0f;
                if (facing.sqrMagnitude < 1e-8f)
                    continue;

                Vector3 faceNormal = facing.normalized;
                Vector3 worldPos = Frame.TransformPoint(face);
                GameObject seam = Instantiate(prefab, worldPos, Quaternion.LookRotation(faceNormal, Vector3.up), _weld.transform);
                seam.transform.localScale = local;
                AddPermanentBurnStrip(face, across, leaves, faceNormal);
                count++;
            }

            return count;
        }

        private void AddPermanentBurnStrip(Vector3 faceLocal, int across, Bounds leaves, Vector3 faceNormal)
        {
            // Inset slightly onto the door leaf so the burn mark stays squarely on the door face beside the latch.
            Vector3 insetLocal = faceLocal;
            if (_twin == null && !PairedLeaves)
            {
                float inset = Mathf.Min(0.06f, leaves.extents[across] * 0.2f);
                insetLocal[across] = faceLocal[across] <= leaves.center[across]
                    ? leaves.min[across] + inset
                    : leaves.max[across] - inset;
            }

            Vector3 pos = Frame.TransformPoint(insetLocal) + faceNormal * 0.015f;
            Quaternion rot = Quaternion.LookRotation(-faceNormal, Vector3.up);

            EnsureWeldBurnMaterials();
            if (_sharedScorchMat != null)
            {
                GameObject scorch = GameObject.CreatePrimitive(PrimitiveType.Quad);
                scorch.name = "Type05WeldScorch";
                Collider c = scorch.GetComponent<Collider>();
                if (c != null)
                    Destroy(c);
                scorch.transform.SetParent(_weld.transform, false);
                scorch.transform.SetPositionAndRotation(pos, rot);
                scorch.transform.localScale = new Vector3(
                    0.085f / AxisScale(across),
                    0.85f / AxisScale(1),
                    1f);
                Renderer r = scorch.GetComponent<Renderer>();
                r.sharedMaterial = _sharedScorchMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }

            if (_sharedMetalBeadMat != null)
            {
                GameObject bead = GameObject.CreatePrimitive(PrimitiveType.Quad);
                bead.name = "Type05WeldBead";
                Collider c = bead.GetComponent<Collider>();
                if (c != null)
                    Destroy(c);
                bead.transform.SetParent(_weld.transform, false);
                bead.transform.SetPositionAndRotation(pos + faceNormal * 0.004f, rot);
                bead.transform.localScale = new Vector3(
                    0.024f / AxisScale(across),
                    0.78f / AxisScale(1),
                    1f);
                Renderer r = bead.GetComponent<Renderer>();
                r.sharedMaterial = _sharedMetalBeadMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        private static void EnsureWeldBurnMaterials()
        {
            if (_sharedScorchMat != null && _sharedMetalBeadMat != null)
                return;

            Shader unlit = Shader.Find("HDRP/Unlit") ?? Shader.Find("HDRP/Lit");
            if (unlit == null)
                return;

            if (_sharedScorchMat == null)
            {
                _sharedScorchMat = new Material(unlit) { name = "Type05PermanentScorchMat" };
                Color soot = new Color(0.03f, 0.02f, 0.02f, 1f);
                if (_sharedScorchMat.HasProperty(ScorchUnlitColorId))
                    _sharedScorchMat.SetColor(ScorchUnlitColorId, soot);
                if (_sharedScorchMat.HasProperty(ScorchBaseColorId))
                    _sharedScorchMat.SetColor(ScorchBaseColorId, soot);
            }

            if (_sharedMetalBeadMat == null)
            {
                _sharedMetalBeadMat = new Material(unlit) { name = "Type05PermanentBeadMat" };
                Color slag = new Color(0.32f, 0.14f, 0.05f, 1f);
                if (_sharedMetalBeadMat.HasProperty(ScorchUnlitColorId))
                    _sharedMetalBeadMat.SetColor(ScorchUnlitColorId, slag);
                if (_sharedMetalBeadMat.HasProperty(ScorchBaseColorId))
                    _sharedMetalBeadMat.SetColor(ScorchBaseColorId, slag);
            }
        }

        // The press is the vanilla Interact action, shown as the player's binding for it. Runs every frame the weld
        // shows, and writes the tip only when the label or the presses left changed.
        private void UpdateHoverTip()
        {
            if (_trigger == null)
                return;

            string key = LocalActionLabel.Of(InteractAction);
            int left = Type05DoorRules.PressesToBreak(AppliedIntegrity);
            if (key == _tipKey && left == _tipLeft)
                return;

            _tipKey = key;
            _tipLeft = left;
            _trigger.hoverTip = $"Break weld : [{key}] ({left} left)";
        }

        private static void BeginPrompt(Type05WeldHold hold)
        {
            if (_prompted != null)
                EndPrompt("switch");
            _prompted = hold;
            bool shown = InvokePrompt(true);
            Plugin.Log.LogInfo($"[Type05] door-prompt owner={PromptOwner} door={DoorId(hold)} weld={hold.AppliedWeldId} action=begin reason=aim ui={shown}");
        }

        private static void EndPrompt(string reason)
        {
            Type05WeldHold hold = _prompted;
            if (hold is null)
                return;
            _prompted = null;
            bool shown = InvokePrompt(false);
            Plugin.Log.LogInfo($"[Type05] door-prompt owner={PromptOwner} door={DoorId(hold)} action=end reason={reason} ui={shown}");
        }

        private static ulong DoorId(Type05WeldHold hold) => hold != null && hold.Door != null ? hold.Door.NetworkObjectId : 0UL;

        // Calls Begin or End on Y4NGZ Core's critical prompt when that type is there; false when it is not.
        private static bool InvokePrompt(bool begin)
        {
            if (!_promptResolved)
            {
                _promptResolved = true;
                Type type = Type.GetType(PromptTypeName, false);
                Type[] parameters = { typeof(string) };
                _promptBegin = type?.GetMethod("Begin", BindingFlags.Public | BindingFlags.Static, null, parameters, null);
                _promptEnd = type?.GetMethod("End", BindingFlags.Public | BindingFlags.Static, null, parameters, null);
                if (_promptBegin == null || _promptEnd == null)
                    Plugin.Log.LogInfo("[Type05] door-prompt: no HudCriticalPrompt in Y4NGZ Core; the weld shows its hover tip alone.");
            }

            MethodInfo call = begin ? _promptBegin : _promptEnd;
            if (call == null)
                return false;
            try
            {
                call.Invoke(null, PromptArgs);
                return true;
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"[Type05] door-prompt: HudCriticalPrompt.{call.Name} failed; the weld shows its hover tip alone: {e}");
                _promptBegin = null;
                _promptEnd = null;
                return false;
            }
        }
    }
}
