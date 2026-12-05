namespace Y4NGZMonsters.Shared
{
    /// <summary>
    /// The package's one rule for how far away a creature can be scanned, in metres. Every
    /// plugin writes its creature's value on the prefab's scan node at load, over whatever
    /// the bundle authored. Free of Unity types so a regression suite can link it.
    /// </summary>
    internal static class ScanRange
    {
        /// <summary>A creature that spawns inside the facility.</summary>
        internal const int Indoor = 15;

        /// <summary>A creature that spawns outside; vanilla's Forest Giant has the same range.</summary>
        internal const int Outdoor = 27;
    }
}
