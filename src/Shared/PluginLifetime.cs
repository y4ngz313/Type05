using System;

namespace Y4NGZMonsters.Shared
{
    internal enum PluginDestroyAction
    {
        Nothing,
        HostOwnsShutdown,
        WarnHostAlive,
        TearDown,
    }

    internal enum TeardownReason
    {
        ApplicationQuit,
        HostDestroyedMidSession,
        PluginDestroyedWithoutActiveHost,
    }

    // A plugin component rides on BepInEx's shared manager object, which another mod can destroy mid-session when
    // [Chainloader] HideManagerGameObject is false. The plugin's own PluginHost outlives that and owns the one real
    // teardown: application quit or the host's own destroy. The plugin's destroy tears down only when start-up never
    // activated the host. Pure C#, so the regression suite links it.
    internal sealed class PluginLifetime
    {
        private readonly string _hostName;
        private readonly string _staysActive;
        private readonly Action<TeardownReason> _teardown;
        private readonly Action<string> _warn;
        private bool _hostActivated;
        private bool _applicationQuitting;
        private bool _pluginDestroyed;

        // teardown is null for a plugin with nothing to tear down.
        internal PluginLifetime(string hostName, string staysActive, Action<TeardownReason> teardown, Action<string> warn)
        {
            _hostName = hostName;
            _staysActive = staysActive;
            _teardown = teardown;
            _warn = warn;
        }

        internal bool TornDown { get; private set; }

        // Called at the end of a successful Awake: from then on the host owns the teardown.
        internal void MarkHostActivated() => _hostActivated = true;

        internal void MarkApplicationQuitting() => _applicationQuitting = true;

        internal PluginDestroyAction OnPluginDestroyed(int frame)
        {
            if (TornDown || _pluginDestroyed)
                return PluginDestroyAction.Nothing;
            _pluginDestroyed = true;

            if (!_hostActivated)
            {
                TearDown(TeardownReason.PluginDestroyedWithoutActiveHost);
                return PluginDestroyAction.TearDown;
            }
            if (_applicationQuitting)
                return PluginDestroyAction.HostOwnsShutdown;

            _warn(WarningText(_hostName, frame, _staysActive));
            return PluginDestroyAction.WarnHostAlive;
        }

        internal void OnHostDestroyed() =>
            TearDown(_applicationQuitting ? TeardownReason.ApplicationQuit : TeardownReason.HostDestroyedMidSession);

        internal static string WarningText(string hostName, int frame, string staysActive) =>
            $"The plugin component's GameObject was destroyed mid-session (frame={frame}; BepInEx [Chainloader] "
            + $"HideManagerGameObject is false). '{hostName}' is alive, so nothing was torn down: {staysActive}.";

        private void TearDown(TeardownReason reason)
        {
            if (TornDown)
                return;
            TornDown = true;
            _teardown?.Invoke(reason);
        }
    }
}
