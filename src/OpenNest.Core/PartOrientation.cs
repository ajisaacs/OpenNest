namespace OpenNest
{
    /// <summary>
    /// Whether automatic nesting turns copies of one part type back the same way on each sheet
    /// after the engine (see docs/part-orientation.md). Someone stacking the cut parts has to turn
    /// every copy that lies differently from the rest.
    /// </summary>
    public enum PartOrientation
    {
        /// <summary>Any mix: layouts stay as the engine gives them.</summary>
        Any,

        /// <summary>
        /// Turned copies are turned back to their type's most common orientation on each sheet
        /// wherever they fit where they lay; turns the layout needs stay.
        /// </summary>
        OneWay,
    }

    /// <summary>The names <see cref="PartOrientation"/> is saved under (nest files and defaults.json).</summary>
    public static class PartOrientationNames
    {
        /// <summary>The saved name, or null for <see cref="PartOrientation.Any"/> (omitted).</summary>
        public static string Format(PartOrientation orientation) => orientation switch
        {
            PartOrientation.OneWay => "oneWay",
            _ => null,
        };

        /// <summary>Reads a saved name case-insensitively; anything else is <see cref="PartOrientation.Any"/>.</summary>
        public static PartOrientation Parse(string name) =>
            string.Equals(name, "oneWay", System.StringComparison.OrdinalIgnoreCase)
                ? PartOrientation.OneWay
                : PartOrientation.Any;
    }
}
