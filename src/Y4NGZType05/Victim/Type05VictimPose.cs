using System;
using System.Reflection;
using GameNetcodeStuff;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Experimental.Animations;
using UnityEngine.Playables;

namespace Y4NGZType05
{
    /// <summary>
    /// The victim clips laid over one player's body Animator: its own controller keeps running underneath and keeps every
    /// transform the clips do not key, the clips blend over it at the owner's weight before Animation Rigging runs, and the
    /// body rig's constraints fade out as the clip fades in. The first-person arms' rig stays untouched. Adding or removing
    /// the output makes the Animator rebind and take the pose then in the scene as its defaults, so the defaults are written
    /// right before both; at the end the body bones go back to the pose they had when the overlay began.
    /// </summary>
    internal sealed class Type05VictimPose
    {
        // Animation Rigging's outputs sort at 1000; lower orders evaluate before them.
        private const ushort SortingOrder = 500;
        private const string GraphName = "Type05Victim";
        private const string SpineName = "spine";
        // The first-person arms' skeleton and their rig sit under the body metarig.
        private const string ArmsOnlyName = "ScavengerModelArmsOnly";

        // Animation Rigging's Rig, found by name: the plugin does not reference the package.
        private const string RigTypeName = "UnityEngine.Animations.Rigging.Rig, Unity.Animation.Rigging";

        private static bool s_rigWeightResolved;
        private static PropertyInfo s_rigWeight;

        private readonly AnimationClipPlayable[] _clips = new AnimationClipPlayable[Type05VictimClips.Count];

        private Animator _animator;
        private Transform _metarig;
        private Transform _spine;
        private PlayableGraph _graph;
        private AnimationMixerPlayable _mixer;
        private AnimationPlayableOutput _output;

        // The mix last written: the played clip, the clip it crossfades from and the played clip's share.
        private Type05VictimClip _clip;
        private Type05VictimClip _from;
        private float _blend;

        // The spine's local position Place moved it from this frame; the next Pose puts it back. The socket's offset from the
        // metarig as the last Place in the live socket frame found it.
        private bool _placed;
        private Vector3 _placedFrom;
        private Vector3 _socketOffset;

        // The skinned body's bones and their local pose from before the overlay.
        private Transform[] _bones;
        private Vector3[] _bonePositions;
        private Quaternion[] _boneRotations;
        private Vector3[] _boneScales;

        // The body's rigs, their weights from before the overlay and their typed weight setters; the first _rigCount are live.
        private Component[] _rigs;
        private float[] _rigWeights;
        private Action<float>[] _rigSetters;
        private int _rigCount;

        /// <summary>The player's head height over their root as Begin found it, before the overlay touched the body.</summary>
        internal float RestHeadHeight { get; private set; }

        /// <summary>The overlay is on and its Animator still exists.</summary>
        internal bool Live => _graph.IsValid() && _animator != null;

        /// <summary>Lays the overlay on player's body at weight 0; false, with nothing changed, when the body lacks its spine or bones.</summary>
        internal bool Begin(PlayerControllerB player)
        {
            Animator animator = player != null ? player.playerBodyAnimator : null;
            Transform metarig = animator != null ? animator.transform : null;
            Transform spine = metarig != null ? metarig.Find(SpineName) : null;
            SkinnedMeshRenderer body = spine != null ? player.thisPlayerModel : null;
            Transform[] bones = body != null ? body.bones : null;
            if (bones == null || bones.Length == 0)
                return false;

            RestHeadHeight = Type05VictimHold.HeadHeight(player);
            _animator = animator;
            _metarig = metarig;
            _spine = spine;
            animator.WriteDefaultValues();
            SaveBones(bones);
            SaveRigWeights();

            _graph = PlayableGraph.Create(GraphName);
            _graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            _mixer = AnimationMixerPlayable.Create(_graph, _clips.Length);
            for (int i = 0; i < _clips.Length; i++)
            {
                AnimationClipPlayable clip = AnimationClipPlayable.Create(_graph, Type05VictimClips.Get((Type05VictimClip)(i + 1)));
                clip.SetApplyFootIK(false);
                clip.SetSpeed(0d);
                _graph.Connect(clip, 0, _mixer, i);
                _mixer.SetInputWeight(i, 0f);
                _clips[i] = clip;
            }

            _output = AnimationPlayableOutput.Create(_graph, GraphName, animator);
            _output.SetAnimationStreamSource(AnimationStreamSource.PreviousInputs);
            _output.SetSortingOrder(SortingOrder);
            _output.SetSourcePlayable(_mixer);
            _output.SetWeight(0f);
            _graph.Play();
            _clip = Type05VictimClip.None;
            _from = Type05VictimClip.None;
            _socketOffset = Vector3.zero;
            return true;
        }

        /// <summary>
        /// The play's clip at its time, crossfaded from its From clip at FromTime by Blend, over the controller at its weight;
        /// the mixer's weights always sum to 1. The body rig keeps 1 - weight of its weights. Before the animation pass: the
        /// spine first goes back to where the last Place found it.
        /// </summary>
        internal void Pose(in Type05VictimPlay play)
        {
            if (_placed)
            {
                _placed = false;
                if (_spine != null)
                    _spine.localPosition = _placedFrom;
            }

            if (!_graph.IsValid() || play.Clip == Type05VictimClip.None)
                return;

            int active = (int)play.Clip - 1;
            int from = (int)play.From - 1;
            float blend = from >= 0 ? play.Blend : 1f;
            if (play.Clip != _clip || play.From != _from || blend != _blend)
            {
                for (int i = 0; i < _clips.Length; i++)
                    _mixer.SetInputWeight(i, i == active ? blend : i == from ? 1f - blend : 0f);
                _clip = play.Clip;
                _from = play.From;
                _blend = blend;
            }

            _clips[active].SetTime(play.Time);
            if (from >= 0)
                _clips[from].SetTime(play.FromTime);
            _output.SetWeight(play.Weight);
            float keep = 1f - play.Weight;
            for (int i = 0; i < _rigCount; i++)
            {
                if (_rigs[i] != null)
                    _rigSetters[i](_rigWeights[i] * keep);
            }
        }

        /// <summary>
        /// The live socket frame, after the animation pass: the body skeleton moves as if the metarig sat on socket, by weight,
        /// and the socket's offset is kept for PlaceKept. The metarig, its other children and the player's root stay where they are.
        /// </summary>
        internal void Place(Vector3 socket, float weight)
        {
            if (!_graph.IsValid() || _spine == null || _metarig == null)
                return;

            _socketOffset = socket - _metarig.position;
            Shift(weight);
        }

        /// <summary>The socket offset the last Place kept, after the animation pass, by weight: the flight never follows the live socket.</summary>
        internal void PlaceKept(float weight)
        {
            if (!_graph.IsValid() || _spine == null || _metarig == null)
                return;

            Shift(weight);
        }

        private void Shift(float weight)
        {
            _placedFrom = _spine.localPosition;
            _placed = true;
            _spine.position += _socketOffset * weight;
        }

        /// <summary>Takes the overlay off and puts the bones and rig weights back; does nothing when none is on.</summary>
        internal void End()
        {
            if (_graph.IsValid())
            {
                if (_animator != null)
                    _animator.WriteDefaultValues();
                _graph.Destroy();
            }

            if (_bones != null)
            {
                for (int i = 0; i < _bones.Length; i++)
                {
                    Transform bone = _bones[i];
                    if (bone == null)
                        continue;

                    bone.localPosition = _bonePositions[i];
                    bone.localRotation = _boneRotations[i];
                    bone.localScale = _boneScales[i];
                }
            }

            for (int i = 0; i < _rigCount; i++)
            {
                if (_rigs[i] != null)
                    _rigSetters[i](_rigWeights[i]);
                _rigs[i] = null;
                _rigSetters[i] = null;
            }

            _rigCount = 0;
            _placed = false;
            _bones = null;
            _animator = null;
            _metarig = null;
            _spine = null;
            _graph = default;
            _clip = Type05VictimClip.None;
            _from = Type05VictimClip.None;
        }

        private void SaveBones(Transform[] bones)
        {
            int count = bones.Length;
            if (_bonePositions == null || _bonePositions.Length != count)
            {
                _bonePositions = new Vector3[count];
                _boneRotations = new Quaternion[count];
                _boneScales = new Vector3[count];
            }

            _bones = bones;
            for (int i = 0; i < count; i++)
            {
                Transform bone = bones[i];
                if (bone == null)
                    continue;

                _bonePositions[i] = bone.localPosition;
                _boneRotations[i] = bone.localRotation;
                _boneScales[i] = bone.localScale;
            }
        }

        // The body rig's constraints (leg IK, head look, the body's arm IK) solve after every animation output toward
        // targets the controller animates and would drag the clip's limbs back, so every Rig under the metarig outside the
        // first-person arms fades out as the clip fades in.
        private void SaveRigWeights()
        {
            _rigCount = 0;
            PropertyInfo weight = ResolveRigWeight();
            MethodInfo setter = weight != null ? weight.GetSetMethod() : null;
            if (setter == null)
                return;

            Component[] rigs = _metarig.GetComponentsInChildren(weight.DeclaringType, includeInactive: true);
            if (_rigs == null || _rigs.Length < rigs.Length)
            {
                _rigs = new Component[rigs.Length];
                _rigWeights = new float[rigs.Length];
                _rigSetters = new Action<float>[rigs.Length];
            }

            for (int i = 0; i < rigs.Length; i++)
            {
                if (UnderArms(rigs[i].transform))
                    continue;

                _rigs[_rigCount] = rigs[i];
                _rigWeights[_rigCount] = (float)weight.GetValue(rigs[i]);
                _rigSetters[_rigCount] = (Action<float>)Delegate.CreateDelegate(typeof(Action<float>), rigs[i], setter);
                _rigCount++;
            }
        }

        private bool UnderArms(Transform transform)
        {
            for (Transform t = transform; t != null && t != _metarig; t = t.parent)
            {
                if (string.Equals(t.name, ArmsOnlyName, StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static PropertyInfo ResolveRigWeight()
        {
            if (s_rigWeightResolved)
                return s_rigWeight;

            s_rigWeightResolved = true;
            Type rigType = Type.GetType(RigTypeName, throwOnError: false);
            PropertyInfo weight = rigType != null ? rigType.GetProperty("weight", BindingFlags.Instance | BindingFlags.Public) : null;
            if (weight != null && weight.PropertyType == typeof(float) && typeof(Component).IsAssignableFrom(rigType))
                s_rigWeight = weight;
            else
                Plugin.Log.LogWarning("[Type05] Animation Rigging's Rig.weight not found; the body rig's constraints stay on over the victim clips.");

            return s_rigWeight;
        }
    }
}
