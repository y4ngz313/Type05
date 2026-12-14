using System;
using System.Reflection;
using BepInEx.Bootstrap;
using GameNetcodeStuff;
using UnityEngine;
using Y4NGZMonsters.Shared;
using Y4NGZType05.World;

namespace Y4NGZType05
{
    /// <summary>
    /// The TYPE-05 head cameras on LethalCCTV's station. LethalCCTV is a soft dependency with no compile-time reference:
    /// at the first body spawn a machine sees, its moving-feed API (LethalCCTV 1.3.11 or newer) is looked up once by
    /// reflection and bound, and one line logs the outcome. Bound, every machine registers a feed for each dormant body it
    /// spawns and keeps it in step with the replicated robot and body states (Type05CctvRules), calling LethalCCTV only for
    /// what changed since its last call; nothing goes over the network. A feed lives until its body despawns or the round
    /// resets. With LethalCCTV absent, too old or not bound, every entry point returns at its first check.
    /// </summary>
    internal static class Type05CctvBridge
    {
        internal const string PluginGuid = "com.y4ngz.company.lethalcctv";
        private const string ApiTypeName = "LethalCCTV.Api.MovingCameraFeeds";
        // The marker under the body's bone_head, as the robot's eye is under its own.
        private const string HeadName = "Head";
        // The feed camera's mount: a child of a Head marker, out along its gaze past the head's own mesh (the head
        // lamp's shadows start 0.2 m out for the same reason), so the camera never films the inside of the head.
        private const string EyeMountName = "Type05CctvEye";
        private const float EyeMountForward = 0.25f;
        // A negative distance has LethalCCTV measure it on each repaint.
        private const float MeasuredDistance = -1f;

        private static bool _resolved;
        private static Type05CctvApi<Transform> _api;

        // This machine's feeds by body index, made at the bind; a slot with handle 0 holds none.
        private static Feed[] _feeds;

        // One body's feed and what LethalCCTV last took for it.
        private struct Feed
        {
            public int Handle;
            public Type05Body Body;
            public Transform Head;
            public Transform Root;
            public string Word;
            public string Tone;
            public bool Lost;
            public Transform Target;
        }

        /// <summary>Every machine, once body is registered by its index: registers its feed at the body's Head and shows its state.</summary>
        internal static void OnBodySpawned(Type05Body body)
        {
            if (_api == null && (_resolved || !Resolve()))
                return;

            int index = body.Index;
            if (index >= _feeds.Length)
                Array.Resize(ref _feeds, index + 1);
            ref Feed feed = ref _feeds[index];
            if (feed.Handle != 0)
                Drop(ref feed);

            Transform head = PrefabPrep.FindChildRecursive(body.transform, HeadName);
            if (head == null)
                head = body.transform;
            head = EyeMount(head);
            int handle = _api.Register(head, Type05CctvRules.Label(index), Type05CctvRules.Style);
            if (handle == 0)
                return;

            feed = new Feed { Handle = handle, Body = body, Head = head, Root = head };
            Refresh(ref feed, index);
        }

        /// <summary>Every machine, after body's state changed: brings its feed up to date.</summary>
        internal static void OnBodyChanged(Type05Body body)
        {
            if (_api == null)
                return;

            int index = body.Index;
            if (Holds(index, body))
                Refresh(ref _feeds[index], index);
        }

        /// <summary>Every machine, as body despawns: removes its feed.</summary>
        internal static void OnBodyDespawned(Type05Body body)
        {
            if (_api == null)
                return;

            int index = body.Index;
            if (Holds(index, body))
                Drop(ref _feeds[index]);
        }

        /// <summary>
        /// Every machine, after a robot spawned, changed state or left this machine's robots: brings every feed up to date,
        /// so a feed follows the robot's eye between bodies and is back on its body's Head before the robot object dies.
        /// </summary>
        internal static void OnRobotChanged()
        {
            if (_api == null)
                return;

            for (int i = 0; i < _feeds.Length; i++)
            {
                if (_feeds[i].Handle != 0)
                    Refresh(ref _feeds[i], i);
            }
        }

        /// <summary>Every machine, at the round reset: removes every feed it still holds.</summary>
        internal static void Reset()
        {
            if (_api == null)
                return;

            for (int i = 0; i < _feeds.Length; i++)
            {
                if (_feeds[i].Handle != 0)
                    Drop(ref _feeds[i]);
            }
        }

        private static bool Holds(int index, Type05Body body) =>
            index >= 0 && index < _feeds.Length && _feeds[index].Handle != 0 && ReferenceEquals(_feeds[index].Body, body);

        private static void Drop(ref Feed feed)
        {
            _api.Unregister(feed.Handle);
            feed = default;
        }

        // Moves the feed to the root the rules give and shows the view they give, calling LethalCCTV only where that
        // differs from what it last took.
        private static void Refresh(ref Feed feed, int index)
        {
            bool named = Type05AI.TryGetNaming(index, out Type05AI robot);
            Type05State state = named ? robot.State : Type05State.Initial;

            Transform root = Type05CctvRules.RootFor(index, named, state.BodyIndex) == Type05CctvRoot.RobotEye && robot.eye != null
                ? EyeMount(robot.eye)
                : feed.Head;
            if (!ReferenceEquals(root, feed.Root) && root != null && _api.SetRoot(feed.Handle, root))
                feed.Root = root;

            Type05CctvView view = Type05CctvRules.ViewFor(index, named, state, feed.Body.State.Mode);
            if ((view.Word != feed.Word || view.Tone != feed.Tone) && _api.SetStatus(feed.Handle, view.Word, view.Tone))
            {
                feed.Word = view.Word;
                feed.Tone = view.Tone;
            }

            if (view.SignalLost != feed.Lost && _api.SetSignalLost(feed.Handle, view.SignalLost))
                feed.Lost = view.SignalLost;

            Transform target = Hunted(view.TargetSlot);
            if (ReferenceEquals(target, feed.Target))
                return;
            if (target != null ? _api.SetTarget(feed.Handle, target, MeasuredDistance) : _api.ClearTarget(feed.Handle))
                feed.Target = target;
        }

        // The body of the player in slot while that player is alive and controlled, else null.
        private static Transform Hunted(int slot)
        {
            StartOfRound round = StartOfRound.Instance;
            if (slot < 0 || round == null || round.allPlayerScripts == null || slot >= round.allPlayerScripts.Length)
                return null;

            PlayerControllerB player = round.allPlayerScripts[slot];
            return player != null && player.isPlayerControlled && !player.isPlayerDead ? player.transform : null;
        }

        // The feed camera's mount under head, made on first use.
        private static Transform EyeMount(Transform head)
        {
            Transform mount = head.Find(EyeMountName);
            if (mount != null)
                return mount;

            mount = new GameObject(EyeMountName).transform;
            mount.SetParent(head, false);
            mount.localPosition = new Vector3(0f, 0f, EyeMountForward);
            mount.localRotation = Quaternion.identity;
            return mount;
        }

        private static bool Resolve()
        {
            _resolved = true;
            string version = null;
            string reason;
            try
            {
                if (Chainloader.PluginInfos.TryGetValue(PluginGuid, out BepInEx.PluginInfo info))
                    version = info.Metadata.Version.ToString();
                bool loaded = LoadedPlugins.TryGetAssembly(PluginGuid, out Assembly assembly);
                reason = Type05CctvApi<Transform>.Lookup(loaded, loaded ? assembly.GetType(ApiTypeName, false) : null, out _api);
            }
            catch (Exception exception)
            {
                reason = "bind " + exception.GetType().Name;
            }

            if (_api != null)
                _feeds = new Feed[Type05DormantTuning.MaxBodies];
            Plugin.Log.LogInfo(Type05CctvRules.LogLine(_api != null, version, reason));
            return _api != null;
        }
    }
}
