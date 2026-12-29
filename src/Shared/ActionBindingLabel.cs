using System;
using System.Collections.Generic;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Picks the label a prompt shows for the binding the local player currently has on an input
    /// action. No Unity types, so a test can call it; <c>LocalActionLabel</c> feeds it the real bindings.
    /// </summary>
    internal static class ActionBindingLabel
    {
        /// <summary>The label of an action with no usable binding for the current input device.</summary>
        internal const string Unbound = "unbound";

        internal readonly struct Binding
        {
            internal Binding(string effectivePath, string displayString, bool isComposite)
            {
                EffectivePath = effectivePath;
                DisplayString = displayString;
                IsComposite = isComposite;
            }

            internal string EffectivePath { get; }
            internal string DisplayString { get; }

            /// <summary>A composite header or one of its parts: neither names a single key.</summary>
            internal bool IsComposite { get; }
        }

        /// <summary>
        /// The display string of the first non-composite binding on the device the player is using: a
        /// gamepad binding on a controller, otherwise a keyboard or mouse binding (the way vanilla picks
        /// an action's hint text), with the left and right mouse button spelled out; <see cref="Unbound"/> when
        /// there is none.
        /// </summary>
        internal static string Pick(IReadOnlyList<Binding> bindings, bool controller)
        {
            for (int i = 0; i < bindings.Count; i++)
            {
                Binding binding = bindings[i];
                if (binding.IsComposite
                    || string.IsNullOrEmpty(binding.DisplayString)
                    || !UsesDevice(binding.EffectivePath, controller))
                {
                    continue;
                }

                return SpellOut(binding.DisplayString);
            }

            return Unbound;
        }

        // The game shows "[LMB]" as "[E]" in a look-at prompt and "[RMB]" as "[LMB]" in a control tip, whatever is
        // bound. The words are those of Y4NGZCore's BindingLabel.
        private static string SpellOut(string label)
        {
            switch (label)
            {
                case "LMB": return "Left Mouse";
                case "RMB": return "Right Mouse";
                default: return label;
            }
        }

        // The device layout is the "<Layout>" that starts an effective path, such as <Keyboard>/e.
        private static bool UsesDevice(string effectivePath, bool controller)
        {
            if (string.IsNullOrEmpty(effectivePath) || effectivePath[0] != '<')
                return false;

            int end = effectivePath.IndexOf('>');
            if (end < 2)
                return false;

            string layout = effectivePath.Substring(1, end - 1);
            if (controller)
            {
                return layout.IndexOf("Gamepad", StringComparison.OrdinalIgnoreCase) >= 0
                    || layout.IndexOf("Controller", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            return string.Equals(layout, "Keyboard", StringComparison.OrdinalIgnoreCase)
                || string.Equals(layout, "Mouse", StringComparison.OrdinalIgnoreCase);
        }
    }
}
