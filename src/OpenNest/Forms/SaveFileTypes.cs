using System;
using System.Windows.Forms;

namespace OpenNest.Forms
{
    /// <summary>
    /// Remembers a save dialog's "Save as type" by its label, such as "DXF 2013 (*.dxf)", so the
    /// next export starts on the last choice even if the list is later reordered.
    /// </summary>
    internal static class SaveFileTypes
    {
        /// <summary>
        /// The 1-based filter index of <paramref name="label"/> in <paramref name="filter"/>, or
        /// <paramref name="fallback"/> when it is blank or no longer listed.
        /// </summary>
        public static int IndexOf(string filter, string label, int fallback)
        {
            if (string.IsNullOrEmpty(label))
                return fallback;

            var parts = filter.Split('|');
            for (var i = 0; i + 1 < parts.Length; i += 2)
            {
                if (string.Equals(parts[i], label, StringComparison.Ordinal))
                    return i / 2 + 1;
            }
            return fallback;
        }

        /// <summary>The label of the 1-based <paramref name="filterIndex"/> in <paramref name="filter"/>, or null.</summary>
        public static string LabelAt(string filter, int filterIndex)
        {
            var parts = filter.Split('|');
            var i = (filterIndex - 1) * 2;
            return i >= 0 && i + 1 < parts.Length ? parts[i] : null;
        }

        /// <summary>Starts <paramref name="dialog"/> on the remembered type, or <paramref name="fallback"/>.</summary>
        public static void Restore(FileDialog dialog, string remembered, int fallback = 1) =>
            dialog.FilterIndex = IndexOf(dialog.Filter, remembered, fallback);

        /// <summary>The label of the type chosen in <paramref name="dialog"/>, to remember.</summary>
        public static string Chosen(FileDialog dialog) => LabelAt(dialog.Filter, dialog.FilterIndex);
    }
}
