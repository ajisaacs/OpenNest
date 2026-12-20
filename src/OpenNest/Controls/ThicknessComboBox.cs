using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;

namespace OpenNest.Controls
{
    /// <summary>
    /// A thickness box that lists the standard gauges and plate fractions ("16 ga - 0.0598")
    /// for the current units while still accepting any typed decimal. See
    /// <see cref="StandardThicknesses"/> for the accepted text. Used values
    /// (<see cref="SetUsedValues(IEnumerable{ValueTuple{double, string}})"/>) lead the list,
    /// with their own names where they have one ("16 ga SS - 0.06"); the box reads their
    /// labels and names ahead of the standard ones.
    /// </summary>
    public class ThicknessComboBox : ComboBox
    {
        private Units units = Units.Inches;
        private (double Value, string Name)[] usedValues = Array.Empty<(double, string)>();
        // The used values as listed, each label with its value and name.
        private List<(string Label, double Value, string Name)> usedEntries = new();
        private int usedCount;

        public ThicknessComboBox()
        {
            DropDownStyle = ComboBoxStyle.DropDown;
            // Drawn so a line divides the used values from the standard entries.
            DrawMode = DrawMode.OwnerDrawFixed;
            MaxDropDownItems = 16;
            FillItems();
        }

        /// <summary>How many entries at the top of the list are the used values (<see cref="SetUsedValues"/>).</summary>
        [Browsable(false)]
        public int UsedCount => usedCount;

        /// <summary>The units the listed values and typed numbers are in.</summary>
        [DefaultValue(Units.Inches)]
        public Units Units
        {
            get { return units; }
            set
            {
                if (units == value)
                    return;

                // The thickness keeps its number; only the listed values change units.
                var valid = TryGetValue(out var current);
                units = value;
                FillItems();
                if (valid)
                    Value = current;
            }
        }

        /// <summary>True when the text reads as a thickness.</summary>
        [Browsable(false)]
        public bool IsValid => TryGetValue(out _);

        /// <summary>The thickness in <see cref="Units"/>; 0 when blank or unreadable.</summary>
        /// <summary>
        /// False shows a thickness as its bare number ("0.25") once picked or left, for a box
        /// with its own name field beside it; the list still names each entry.
        /// </summary>
        [DefaultValue(true)]
        public bool ShowNames { get; set; } = true;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public double Value
        {
            get { return TryGetValue(out var value) ? value : 0; }
            set
            {
                if (!ShowNames)
                    Text = StandardThicknesses.FormatNumber(value, units);
                else
                    Text = UsedEntryAt(value)?.Label ?? StandardThicknesses.Format(value, units);
            }
        }

        /// <summary>
        /// Reads the text: a used value's label or name ("16 ga SS"), then anything
        /// <see cref="StandardThicknesses.TryParse"/> reads.
        /// </summary>
        public bool TryGetValue(out double value)
        {
            if (UsedEntryOf(Text) is { } used)
            {
                value = used.Value;
                return true;
            }
            return StandardThicknesses.TryParse(Text, units, out value);
        }

        /// <summary>
        /// The name of the used value the text picks by its label or name; blank when the text
        /// picks none or that value has no name.
        /// </summary>
        [Browsable(false)]
        public string UsedName => UsedEntryOf(Text)?.Name ?? "";

        /// <summary>
        /// Lists <paramref name="values"/> (in <see cref="Units"/>, for example the thicknesses
        /// already used for a material) ahead of the standard entries; the text is kept.
        /// </summary>
        public void SetUsedValues(IEnumerable<double> values) =>
            SetUsedValues((values ?? Array.Empty<double>()).Select(v => (v, "")));

        /// <summary>
        /// Lists <paramref name="values"/> (in <see cref="Units"/>) ahead of the standard entries,
        /// each under its name when it has one, such as a machine's thicknesses; the text is kept.
        /// </summary>
        public void SetUsedValues(IEnumerable<(double Value, string Name)> values)
        {
            var used = (values ?? Array.Empty<(double, string)>())
                .Where(v => double.IsFinite(v.Value) && v.Value > 0)
                .Select(v => (v.Value, (v.Name ?? "").Trim()))
                .ToArray();
            if (used.SequenceEqual(usedValues))
                return;
            usedValues = used;
            FillItems();
        }

        // The named used value the text picks by its label or name. Unnamed values read as
        // StandardThicknesses reads their label, and a typed number is always that number, even
        // where a name is one.
        private (string Label, double Value, string Name)? UsedEntryOf(string text)
        {
            var trimmed = (text ?? "").Trim();
            if (trimmed.Length == 0
                || double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.CurrentCulture, out _))
                return null;
            foreach (var entry in usedEntries)
                if (entry.Name.Length > 0 && string.Equals(entry.Label, trimmed, StringComparison.OrdinalIgnoreCase))
                    return entry;
            var key = SharedListNames.Key(trimmed);
            foreach (var entry in usedEntries)
                if (entry.Name.Length > 0 && SharedListNames.Key(entry.Name) == key)
                    return entry;
            return null;
        }

        // The named used value shown for value, to the displayed precision.
        private (string Label, double Value, string Name)? UsedEntryAt(double value)
        {
            var tolerance = units == Units.Millimeters ? 0.0005 : 0.00005;
            foreach (var entry in usedEntries)
                if (entry.Name.Length > 0 && System.Math.Abs(entry.Value - value) < tolerance)
                    return entry;
            return null;
        }

        protected override void OnEnter(EventArgs e)
        {
            base.OnEnter(e);
            SelectAll();
        }

        protected override void OnLeave(EventArgs e)
        {
            // Show a typed gauge or matching decimal as its listed label.
            if (TryGetValue(out var value) && Text.Trim().Length > 0)
                Value = value;
            base.OnLeave(e);
        }

        protected override void OnDropDownClosed(EventArgs e)
        {
            base.OnDropDownClosed(e);
            // The edit text takes the picked label after this event, so show the number after it.
            if (!ShowNames && IsHandleCreated)
                BeginInvoke(() =>
                {
                    if (!IsDisposed && TryGetValue(out var value) && Text.Trim().Length > 0)
                        Value = value;
                });
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            e.DrawBackground();
            if (e.Index >= 0 && e.Index < Items.Count)
            {
                var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : ForeColor;
                TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), e.Font, e.Bounds, color,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
                // The list, not the edit box, divides the used values from the standard ones.
                if ((e.State & DrawItemState.ComboBoxEdit) == 0 && e.Index == usedCount - 1 && usedCount < Items.Count)
                {
                    using var pen = new Pen(SystemColors.GrayText);
                    e.Graphics.DrawLine(pen, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                }
            }
            e.DrawFocusRectangle();
            base.OnDrawItem(e);
        }

        private void FillItems()
        {
            var text = Text;
            // A label of the old list may not read once the list changes: the thickness then
            // shows under the new one, and the text changes, so listeners re-check it.
            var shown = 0.0;
            var readable = text.Trim().Length > 0 && TryGetValue(out shown);
            BeginUpdate();
            Items.Clear();
            usedEntries = usedValues
                .Select(v => (Label: v.Name.Length > 0
                    ? $"{v.Name} - {StandardThicknesses.FormatNumber(v.Value, units)}"
                    : StandardThicknesses.Format(v.Value, units), v.Value, v.Name))
                .GroupBy(e => e.Label, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.First())
                .ToList();
            var used = usedEntries.Select(e => e.Label).ToList();
            foreach (var label in used)
                Items.Add(label);
            usedCount = used.Count;
            foreach (var entry in StandardThicknesses.Entries)
            {
                var label = StandardThicknesses.Label(entry, units);
                if (!used.Contains(label))
                    Items.Add(label);
            }
            EndUpdate();
            if (Text != text)
                Text = text;
            if (readable && (!TryGetValue(out var now) || now != shown))
                Value = shown;
        }
    }
}
