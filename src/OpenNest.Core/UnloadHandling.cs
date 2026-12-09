namespace OpenNest
{
    /// <summary>
    /// How a cut part is taken off the sheet, slowest last; the cost estimate charges each class's
    /// own minutes per part at the labor rate (see docs/nest-estimates.md).
    /// </summary>
    public enum UnloadHandling
    {
        /// <summary>One person lifts it off.</summary>
        OnePerson,

        /// <summary>Two people: heavy, or long and flimsy for its thickness.</summary>
        TwoPeople,

        /// <summary>A crane or hoist.</summary>
        Crane,
    }
}

namespace OpenNest
{
    /// <summary>The names <see cref="UnloadHandling"/> is saved under (nest files, MCP output).</summary>
    public static class UnloadHandlingNames
    {
        public static string Format(UnloadHandling handling) => handling switch
        {
            UnloadHandling.TwoPeople => "twoPeople",
            UnloadHandling.Crane => "crane",
            _ => "onePerson",
        };

        /// <summary>The saved name, or null for none (omitted).</summary>
        public static string Format(UnloadHandling? handling) => handling is { } value ? Format(value) : null;

        /// <summary>Reads a saved name case-insensitively; anything else is null.</summary>
        public static UnloadHandling? Parse(string name)
        {
            foreach (var handling in new[] { UnloadHandling.OnePerson, UnloadHandling.TwoPeople, UnloadHandling.Crane })
            {
                if (string.Equals(name, Format(handling), System.StringComparison.OrdinalIgnoreCase))
                    return handling;
            }
            return null;
        }

        /// <summary>The class in a few words, for the shop: "1 person", "2 people" or "Crane".</summary>
        public static string Text(UnloadHandling handling) => handling switch
        {
            UnloadHandling.TwoPeople => "2 people",
            UnloadHandling.Crane => "Crane",
            _ => "1 person",
        };
    }
}
