using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    /// <summary>Fills an editable drop-down whose items only suggest values.</summary>
    internal static class ComboBoxSuggestions
    {
        /// <summary>Lists <paramref name="items"/>, keeping the box's text and selection as typed.</summary>
        public static void SetSuggestions(this ComboBox box, IReadOnlyList<string> items)
        {
            if (box.Items.Cast<string>().SequenceEqual(items))
                return;
            var text = box.Text;
            var (start, length) = (box.SelectionStart, box.SelectionLength);
            box.BeginUpdate();
            box.Items.Clear();
            box.Items.AddRange(items.ToArray<object>());
            box.EndUpdate();
            if (box.Text != text)
            {
                box.Text = text;
                box.Select(start, length);
            }
        }
    }
}
