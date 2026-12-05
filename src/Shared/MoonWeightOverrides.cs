using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// Parses and caches user-authored per-moon base spawn weights. The parser
    /// is independent of DawnLib so it can be regression-tested without a game
    /// process; callers provide the moon's stable and user-facing identifiers.
    /// </summary>
    internal sealed class MoonWeightOverrides
    {
        internal const int MinimumWeight = 0;
        internal const int MaximumWeight = 100;

        private readonly Func<string> _getValue;
        private readonly Action<string> _logWarning;
        private readonly string _creatureName;
        private readonly Dictionary<string, int> _canonicalWeights =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _aliasWeights =
            new Dictionary<string, int>(StringComparer.Ordinal);

        private string _parsedValue;
        private bool _hasParsed;

        internal MoonWeightOverrides(
            Func<string> getValue,
            Action<string> logWarning,
            string creatureName)
        {
            _getValue = getValue ?? throw new ArgumentNullException(nameof(getValue));
            _logWarning = logWarning;
            _creatureName = string.IsNullOrWhiteSpace(creatureName) ? "Creature" : creatureName;
        }

        internal int Resolve(
            string canonicalKey,
            string shortKey,
            string configName,
            string displayName,
            int authoredWeight)
        {
            Refresh();

            if (!string.IsNullOrWhiteSpace(canonicalKey)
                && _canonicalWeights.TryGetValue(canonicalKey.Trim(), out int canonicalWeight))
            {
                return canonicalWeight;
            }

            if (TryResolveAlias(shortKey, out int aliasWeight)
                || TryResolveAlias(configName, out aliasWeight)
                || TryResolveAlias(displayName, out aliasWeight))
            {
                return aliasWeight;
            }

            return authoredWeight;
        }

        private bool TryResolveAlias(string candidate, out int weight)
        {
            string normalized = NormalizeAlias(candidate);
            if (normalized.Length > 0)
                return _aliasWeights.TryGetValue(normalized, out weight);

            weight = default;
            return false;
        }

        private void Refresh()
        {
            string value = _getValue() ?? string.Empty;
            if (_hasParsed && string.Equals(value, _parsedValue, StringComparison.Ordinal))
                return;

            _hasParsed = true;
            _parsedValue = value;
            _canonicalWeights.Clear();
            _aliasWeights.Clear();

            if (string.IsNullOrWhiteSpace(value))
                return;

            string[] tokens = value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string rawToken in tokens)
                ParseToken(rawToken.Trim());
        }

        private void ParseToken(string token)
        {
            int equalsSeparator = token.LastIndexOf('=');
            int colonSeparator = token.LastIndexOf(':');
            int separator = Math.Max(equalsSeparator, colonSeparator);

            if (separator <= 0 || separator >= token.Length - 1)
            {
                Warn(token, "expected Moon:Weight or namespace:moon=Weight");
                return;
            }

            string identifier = token.Substring(0, separator).Trim();
            if (identifier.IndexOf(':') >= 0 && separator != equalsSeparator)
            {
                Warn(token, "namespaced moons must use namespace:moon=Weight");
                return;
            }

            ParseWeight(
                identifier,
                token.Substring(separator + 1).Trim(),
                token);
        }

        private void ParseWeight(string identifier, string weightText, string token)
        {
            if (!int.TryParse(weightText, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedWeight))
            {
                Warn(token, "weight must be a whole number");
                return;
            }

            int weight = Math.Max(MinimumWeight, Math.Min(MaximumWeight, parsedWeight));
            if (weight != parsedWeight)
            {
                _logWarning?.Invoke(
                    $"[{_creatureName}] MoonWeightOverrides clamped '{token}' to {weight}.");
            }

            if (identifier.IndexOf(':') >= 0)
            {
                if (!IsCanonicalKey(identifier))
                {
                    Warn(token, "namespaced moons must use namespace:moon=Weight");
                    return;
                }

                _canonicalWeights[identifier] = weight;
                return;
            }

            string alias = NormalizeAlias(identifier);
            if (alias.Length == 0)
            {
                Warn(token, "moon name is empty");
                return;
            }

            _aliasWeights[alias] = weight;
        }

        private static bool IsCanonicalKey(string identifier)
        {
            int separator = identifier.IndexOf(':');
            return separator > 0
                && separator < identifier.Length - 1
                && identifier.IndexOf(':', separator + 1) < 0;
        }

        private static string NormalizeAlias(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return string.Empty;

            StringBuilder builder = new StringBuilder(value.Length);
            foreach (char character in value)
            {
                if (char.IsLetterOrDigit(character))
                    builder.Append(char.ToLowerInvariant(character));
            }

            return builder.ToString();
        }

        private void Warn(string token, string reason)
        {
            _logWarning?.Invoke(
                $"[{_creatureName}] Ignoring MoonWeightOverrides token '{token}': {reason}.");
        }
    }
}
