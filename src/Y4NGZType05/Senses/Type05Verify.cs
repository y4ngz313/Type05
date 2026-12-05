using System;

namespace Y4NGZType05
{
    /// <summary>What the robot does on first sight of a player.</summary>
    internal enum Type05SightReaction
    {
        /// <summary>Verifies the player first.</summary>
        Scan,

        /// <summary>Hunts the player.</summary>
        Hunt,

        /// <summary>Searches where the player was.</summary>
        Search,
    }

    /// <summary>Where a verify stands.</summary>
    internal enum Type05VerifyPhase
    {
        /// <summary>Stopped, looking at the player's eyes, projector on.</summary>
        Scanning,

        /// <summary>Still stopped, projector off.</summary>
        Grace,

        /// <summary>Done: hunts the player, who is identified.</summary>
        Hunt,

        /// <summary>Done: searches.</summary>
        Search,
    }

    /// <summary>The verify rules: whether a first sight scans, the scan's phases and who counts as identified.</summary>
    internal static class Type05Verify
    {
        /// <summary>
        /// The reaction to a sight while not hunting or verifying; distance is in metres from the robot to the player.
        /// An identified player, or any player after a recent hunt (recentHunt), is hunted when visible and searched
        /// otherwise. Else a player closer than 3 m or farther than 15 m is hunted, visible or not. In between it scans
        /// when visible, else searches. identify is true when the answer is Hunt and the player is visible.
        /// </summary>
        public static Type05SightReaction Decide(float distance, bool identified, bool recentHunt, bool visible, out bool identify)
        {
            Type05SightReaction reaction;
            if (identified || recentHunt)
            {
                reaction = visible ? Type05SightReaction.Hunt : Type05SightReaction.Search;
            }
            else if (distance < Type05SensesTuning.ScanMinMetres || distance > Type05SensesTuning.ScanMaxMetres)
            {
                reaction = Type05SightReaction.Hunt;
            }
            else
            {
                reaction = visible ? Type05SightReaction.Scan : Type05SightReaction.Search;
            }

            identify = reaction == Type05SightReaction.Hunt && visible;
            return reaction;
        }

        /// <summary>
        /// The phase of a verify elapsed seconds after it began: Scanning under 3 s, Grace under 3.5 s, then Hunt
        /// when the target is valid and visible at this moment, else Search. Visibility before the end does not matter.
        /// identify is true when the answer is Hunt.
        /// </summary>
        public static Type05VerifyPhase Phase(double elapsed, bool visible, bool targetValid, out bool identify)
        {
            identify = false;
            if (elapsed < Type05SensesTuning.ScanSeconds)
            {
                return Type05VerifyPhase.Scanning;
            }

            if (elapsed < Type05SensesTuning.ScanSeconds + Type05SensesTuning.GraceSeconds)
            {
                return Type05VerifyPhase.Grace;
            }

            identify = targetValid && visible;
            return identify ? Type05VerifyPhase.Hunt : Type05VerifyPhase.Search;
        }
    }

    /// <summary>The players the robot has identified, by player slot.</summary>
    internal sealed class Type05IdentifiedSet
    {
        private readonly bool[] _slots;

        /// <summary>The caller passes the game's player-slot count.</summary>
        public Type05IdentifiedSet(int slots)
        {
            _slots = new bool[slots];
        }

        public bool IsIdentified(int slot) => (uint)slot < (uint)_slots.Length && _slots[slot];

        public void Identify(int slot)
        {
            _slots[slot] = true;
        }

        /// <summary>A player died or respawned.</summary>
        public void Forget(int slot)
        {
            if ((uint)slot < (uint)_slots.Length)
            {
                _slots[slot] = false;
            }
        }

        /// <summary>A round starts or ends, or the level unloads.</summary>
        public void Clear() => Array.Clear(_slots, 0, _slots.Length);
    }
}
