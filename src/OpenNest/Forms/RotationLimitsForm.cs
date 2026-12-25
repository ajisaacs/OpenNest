using System;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Math;

namespace OpenNest.Forms
{
    /// <summary>
    /// Edits how one drawing may be turned in an Auto Nest run: any rotation, or a start, end and
    /// step in degrees. Angles left alone keep their exact radians. OK is refused for a range the
    /// engines cannot use.
    /// </summary>
    internal sealed class RotationLimitsForm : Form
    {
        private readonly AngleBox start;
        private readonly AngleBox end;
        private readonly AngleBox step;
        private readonly bool allow180;
        private readonly Label summaryLabel;
        private readonly Button okButton;

        public RotationLimitsForm(string drawingName, double startRadians, double endRadians, double stepRadians, bool allow180)
        {
            this.allow180 = allow180;
            start = new AngleBox("startBox", startRadians, -360, 720);
            end = new AngleBox("endBox", endRadians, -360, 720);
            step = new AngleBox("stepBox", stepRadians, 0, 360);
            summaryLabel = new Label
            {
                Name = "rotationSummaryLabel",
                Dock = DockStyle.Fill,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(3, 8, 3, 8),
                MinimumSize = new Size(0, 52),
            };
            okButton = CreateButton("okButton", "OK", 90);
            okButton.DialogResult = DialogResult.OK;
            var cancelButton = CreateButton("cancelButton", "Cancel", 90);
            cancelButton.DialogResult = DialogResult.Cancel;
            cancelButton.CausesValidation = false;
            var anyButton = CreateButton("anyButton", "Any Rotation", 110);
            anyButton.Click += (_, _) => AllowAnyRotation();

            BuildLayout(anyButton, cancelButton);
            Text = $"Rotation: {drawingName}";
            foreach (var angle in new[] { start, end, step })
                angle.Box.ValueChanged += (_, _) => UpdateSummary();
            UpdateSummary();
        }

        public double StartRadians => start.Radians;

        public double EndRadians => end.Radians;

        public double StepRadians => step.Radians;

        private bool IsUsable => step.Degrees == 0 || end.Degrees >= start.Degrees;

        private void AllowAnyRotation()
        {
            start.Box.Value = 0;
            end.Box.Value = 0;
            step.Box.Value = 0;
        }

        private void UpdateSummary()
        {
            summaryLabel.Text = EditLibraryDrawingForm.DescribeRotation(start.Degrees, end.Degrees, step.Degrees, allow180);
            okButton.Enabled = IsUsable;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // Enter accepts text still being typed, which the box has not reported yet.
            if (DialogResult == DialogResult.OK && !IsUsable)
                e.Cancel = true;
            base.OnFormClosing(e);
        }

        private static Button CreateButton(string name, string text, int width) => new()
        {
            Name = name,
            Text = text,
            Size = new Size(width, 28),
            UseVisualStyleBackColor = true,
        };

        private void BuildLayout(Button anyButton, Button cancelButton)
        {
            var table = new TableLayoutPanel { ColumnCount = 2, RowCount = 4, Dock = DockStyle.Fill, Padding = new Padding(12) };
            table.ColumnStyles.Add(new ColumnStyle());
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            AddRow(table, 0, "Start (°):", start.Box);
            AddRow(table, 1, "End (°):", end.Box);
            AddRow(table, 2, "Step (°):", step.Box);
            table.Controls.Add(summaryLabel, 0, 3);
            table.SetColumnSpan(summaryLabel, 2);

            var buttons = new TableLayoutPanel { AutoSize = true, ColumnCount = 3, Dock = DockStyle.Bottom, Padding = new Padding(9, 0, 9, 9) };
            buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.ColumnStyles.Add(new ColumnStyle());
            buttons.Controls.Add(anyButton, 0, 0);
            buttons.Controls.Add(okButton, 1, 0);
            buttons.Controls.Add(cancelButton, 2, 0);

            // Tab goes from the last angle to OK, not to the button that clears them.
            table.TabIndex = 0;
            buttons.TabIndex = 1;
            okButton.TabIndex = 0;
            cancelButton.TabIndex = 1;
            anyButton.TabIndex = 2;

            Name = "RotationLimitsForm";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft Sans Serif", 9.75F);
            ClientSize = new Size(350, 215);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            AcceptButton = okButton;
            CancelButton = cancelButton;
            Controls.Add(table);
            Controls.Add(buttons);
        }

        private static void AddRow(TableLayoutPanel table, int row, string caption, Control box)
        {
            table.Controls.Add(new Label { Text = caption, AutoSize = true, Anchor = AnchorStyles.Left }, 0, row);
            box.TabIndex = row;
            table.Controls.Add(box, 1, row);
        }

        /// <summary>A degree box over an angle kept in radians, which it returns untouched until edited.</summary>
        private sealed class AngleBox
        {
            private readonly double originalRadians;
            private readonly decimal shown;

            public AngleBox(string name, double radians, int minimum, int maximum)
            {
                Box = new NumericUpDown
                {
                    Name = name,
                    DecimalPlaces = 2,
                    Minimum = minimum,
                    Maximum = maximum,
                    TextAlign = HorizontalAlignment.Right,
                    Width = 90,
                };
                originalRadians = radians;
                Box.Value = (decimal)System.Math.Clamp(System.Math.Round(Angle.ToDegrees(radians), 2), minimum, maximum);
                shown = Box.Value;
            }

            public NumericUpDown Box { get; }

            public double Degrees => (double)Box.Value;

            public double Radians => Box.Value == shown ? originalRadians : Angle.ToRadians(Degrees);
        }
    }
}
