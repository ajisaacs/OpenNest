using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using Size = System.Drawing.Size;

namespace OpenNest.Forms
{
    /// <summary>
    /// Asks how much larger or smaller to make a drawing: to the size its dimensions say, into
    /// the nest's units, or by a typed factor. The new size shows before it is accepted.
    /// </summary>
    public class ScaleDrawingForm : Form
    {
        private const string TypedText = "Multiply by:";

        private readonly Box part;
        private readonly Units units;
        private readonly Dictionary<RadioButton, ScaleChoice> choices = new();
        private readonly RadioButton typed;
        private readonly TextBox factorBox;
        private readonly Label newSize;
        private readonly Button accept;

        public ScaleDrawingForm(
            Box part, DimensionCheckResult check, Units units, double applied = 1)
        {
            this.part = part;
            this.units = units;
            Text = "Scale Drawing";
            Font = new Font("Segoe UI", 9f);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var rows = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Dock = DockStyle.Fill,
                Padding = new Padding(12),
            };
            AddRow(rows, SizeLabel(DrawingScale.SizeText("Size now", part, 1, units)));

            foreach (var choice in DrawingScale.Choices(check, units, applied))
            {
                var radio = new RadioButton { AutoSize = true, Text = choice.Text };
                choices.Add(radio, choice);
                AddRow(rows, radio);
            }

            typed = new RadioButton { AutoSize = true, Text = TypedText, Name = "typed" };
            factorBox = new TextBox { Name = "factorBox", Text = "1", Width = 90 };
            rows.Controls.Add(typed, 0, rows.RowCount);
            rows.Controls.Add(factorBox, 1, rows.RowCount++);

            newSize = SizeLabel("");
            AddRow(rows, newSize);

            accept = DialogButton("Scale", DialogResult.OK);
            var cancel = DialogButton("Cancel", DialogResult.Cancel);
            var buttons = new FlowLayoutPanel
            {
                Anchor = AnchorStyles.Right,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false,
            };
            buttons.Controls.AddRange(new Control[] { accept, cancel });
            AddRow(rows, buttons);
            Controls.Add(rows);
            AcceptButton = accept;
            CancelButton = cancel;

            // The scale the dimensions show is the likely one; without it the user types his own.
            var suggested = choices
                .FirstOrDefault(pair => pair.Value is { IsUnits: false, IsUndo: false })
                .Key;
            (suggested ?? typed).Checked = true;
            foreach (var radio in choices.Keys.Append(typed))
                radio.CheckedChanged += (_, _) => ShowNewSize();
            factorBox.TextChanged += (_, _) => ShowNewSize();
            factorBox.Enter += (_, _) => typed.Checked = true;
            ActiveControl = suggested ?? (Control)factorBox;
            ShowNewSize();
        }

        /// <summary>What was chosen; null while it is not a size to change to.</summary>
        internal ScaleChoice Choice
        {
            get
            {
                var chosen = choices.FirstOrDefault(pair => pair.Key.Checked).Value;
                if (chosen != null)
                    return chosen;
                return DrawingScale.TryParse(factorBox.Text, out var factor) && factor != 1
                    ? new ScaleChoice(TypedText, factor, false)
                    : null;
            }
        }

        private void ShowNewSize()
        {
            accept.Enabled = Choice != null;
            newSize.Text = Choice is { } choice
                ? DrawingScale.SizeText("New size", part, choice.Factor, units)
                : "Type a number other than 1, such as 2, 0.5 or 1/4";
        }

        private static Button DialogButton(string text, DialogResult result) =>
            new() { DialogResult = result, Size = new Size(80, 27), Text = text };

        private static Label SizeLabel(string text) =>
            new() { AutoSize = true, Margin = new Padding(3, 6, 3, 6), Text = text };

        private static void AddRow(TableLayoutPanel rows, Control control)
        {
            rows.Controls.Add(control, 0, rows.RowCount);
            rows.SetColumnSpan(control, 2);
            rows.RowCount++;
        }
    }
}
