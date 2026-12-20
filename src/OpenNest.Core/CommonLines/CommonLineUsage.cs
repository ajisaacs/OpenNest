using System;

namespace OpenNest.CommonLines
{
    /// <summary>
    /// When automatic nesting and fills may place parts one kerf apart on a common line (see
    /// docs/common-line-cutting.md). Only drawings with <see cref="Drawing.AllowCommonLine"/> take part.
    /// </summary>
    public enum CommonLineUsage
    {
        /// <summary>Never: engines and fills behave exactly as without common lines.</summary>
        Off,

        /// <summary>
        /// Only when it places more parts (or, in a whole job, uses fewer sheets) than the best
        /// layout without common lines; a tie keeps the layout without them.
        /// </summary>
        WhenItAddsParts,

        /// <summary>
        /// Whenever it shortens the cut or uses less material, never at the cost of a part:
        /// part count still ranks first.
        /// </summary>
        Whenever,
    }

    /// <summary>The names <see cref="CommonLineUsage"/> is saved under (nest files and defaults.json).</summary>
    public static class CommonLineUsageNames
    {
        private const string WhenItAddsParts = "whenItAddsParts";
        private const string Whenever = "whenever";

        /// <summary>The saved name, or null for <see cref="CommonLineUsage.Off"/> (omitted).</summary>
        public static string Format(CommonLineUsage usage) => usage switch
        {
            CommonLineUsage.WhenItAddsParts => WhenItAddsParts,
            CommonLineUsage.Whenever => Whenever,
            _ => null,
        };

        /// <summary>Reads a saved name case-insensitively; anything else is off.</summary>
        public static CommonLineUsage Parse(string name)
        {
            if (string.Equals(name, WhenItAddsParts, StringComparison.OrdinalIgnoreCase))
                return CommonLineUsage.WhenItAddsParts;
            if (string.Equals(name, Whenever, StringComparison.OrdinalIgnoreCase))
                return CommonLineUsage.Whenever;
            return CommonLineUsage.Off;
        }
    }
}
