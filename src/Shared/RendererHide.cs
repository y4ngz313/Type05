namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// One renderer state a hold overrides while it has the local player's view (#403 S25, #630), as
    /// an int so it stays Unity-free: the first-person arms' <c>enabled</c> (0/1) or the local
    /// body's <c>shadowCastingMode</c>. A special interact animation stops vanilla moving the arms
    /// with the camera, and a first-person body mod draws the whole suit to the local camera during
    /// one, so either can fill a held view. The hold writes the hidden value on every held frame
    /// and gives the first-seen value back once on the way out. Bookkeeping only; the Unity side
    /// is <c>OwnRendererHide</c>.
    /// </summary>
    internal struct RendererHide
    {
        private bool _hidden;
        private int _saved;

        /// <summary>
        /// Records <paramref name="current"/> on the first call only, so re-asserting the hide
        /// every frame never saves the hidden value over the player's own. True when the caller
        /// must write <paramref name="hiddenValue"/> (the renderer does not already hold it).
        /// </summary>
        public bool Hide(int current, int hiddenValue)
        {
            if (!_hidden)
            {
                _hidden = true;
                _saved = current;
            }

            return current != hiddenValue;
        }

        /// <summary>
        /// Ends the hide once. True, with <paramref name="value"/> the value the first
        /// <see cref="Hide"/> saw, when the caller must write it back. False when nothing is hidden
        /// (a second way out included), and when <paramref name="othersOwnState"/> - the player
        /// dead, or no longer this machine's controlled local player - because vanilla's death and
        /// camera-control edges (and a first-person body mod) set the renderer then; the hide ends
        /// either way.
        /// </summary>
        public bool Restore(bool othersOwnState, out int value)
        {
            value = 0;
            if (!_hidden)
                return false;

            _hidden = false;
            if (othersOwnState)
                return false;

            value = _saved;
            return true;
        }
    }
}
