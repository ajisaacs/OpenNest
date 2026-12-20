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
    /// <see cref="StandardThicknesses"/> for the accepted text.
    /// </summary>
    public class ThicknessComboBox : ComboBox
    {
        private Units units = Units.Inches;
        private double[] usedValues = Array.Empty<double>();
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
            set { Text = ShowNames ? StandardThicknesses.Format(value, units) : StandardThicknesses.FormatNumber(value, units); }
        }

        public bool TryGetValue(out double value) => StandardThicknesses.TryParse(Text, units, out value);

        /// <summary>
        /// Lists <paramref name="values"/> (in <see cref="Units"/>, for example the thicknesses
        /// already used for a material) ahead of the standard entries; the text is kept.
        /// </summary>
        public void SetUsedValues(IEnumerable<double> values)
        {
            var used = (values ?? Array.Empty<double>()).Where(v => double.IsFinite(v) && v > 0).ToArray();
            if (used.SequenceEqual(usedValues))
                return;
            usedValues = used;
            FillItems();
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
            BeginUpdate();
            Items.Clear();
            var used = usedValues.Select(v => StandardThicknesses.Format(v, units)).Distinct().ToList();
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
        }
    }
}
