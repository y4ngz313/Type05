using System.Collections.Generic;
using UnityEngine.InputSystem;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The label of the binding the local player currently has on a vanilla input action, rebinds
    /// included (the settings menu loads its key overrides into <c>InputSystem.actions</c>). It is
    /// linked only into the projects that reference Unity.InputSystem, not into every creature through
    /// the Shared wildcard. A label is built when it is first asked for and again after the action's
    /// bindings change or the player switches between keyboard and controller; every other call returns
    /// the cached string, so a caller can compare it with the one it showed last.
    /// </summary>
    internal static class LocalActionLabel
    {
        private static readonly Dictionary<string, string> Labels = new Dictionary<string, string>();
        private static readonly List<ActionBindingLabel.Binding> Scratch = new List<ActionBindingLabel.Binding>();
        private static bool s_subscribed;
        private static bool s_controller;

        internal static string Of(string actionName)
        {
            if (!s_subscribed)
            {
                InputSystem.onActionChange += OnActionChange;
                s_subscribed = true;
            }

            bool controller = StartOfRound.Instance != null && StartOfRound.Instance.localPlayerUsingController;
            if (controller != s_controller)
            {
                s_controller = controller;
                Labels.Clear();
            }

            if (!Labels.TryGetValue(actionName, out string label))
            {
                label = Build(actionName, controller);
                Labels[actionName] = label;
            }

            return label;
        }

        private static void OnActionChange(object changed, InputActionChange change)
        {
            if (change == InputActionChange.BoundControlsChanged)
                Labels.Clear();
        }

        private static string Build(string actionName, bool controller)
        {
            Scratch.Clear();
            InputActionAsset actions = InputSystem.actions;
            InputAction action = actions != null ? actions.FindAction(actionName, false) : null;
            if (action != null)
            {
                var bindings = action.bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    InputBinding binding = bindings[i];
                    Scratch.Add(new ActionBindingLabel.Binding(
                        binding.effectivePath,
                        action.GetBindingDisplayString(i),
                        binding.isComposite || binding.isPartOfComposite));
                }
            }

            return ActionBindingLabel.Pick(Scratch, controller);
        }
    }
}
