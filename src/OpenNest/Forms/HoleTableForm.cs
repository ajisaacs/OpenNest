using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Dimensions;

namespace OpenNest.Forms
{
    /// <summary>
    /// A small tool window listing the current drawing's round and keyed holes by diameter, with the
    /// quantity of each and the color its holes are drawn in on the CAD view. Sizes under the
    /// material thickness are flagged, and <see cref="DrillMarksRequested"/> asks for their center
    /// marks to be etched for drilling.
    /// </summary>
    public class HoleTableForm : Form
    {
        // Bright on the CAD view's dark background and clear of the reserved colors: magenta
        // (etch), cyan (display), yellow (bends) and white (ordinary cut entities).
        private static readonly Color[] Palette =
        {
            Color.FromArgb(255, 85, 85),
            Color.FromArgb(90, 220, 90),
            Color.FromArgb(80, 160, 255),
            Color.FromArgb(255, 170, 40),
            Color.FromArgb(0, 205, 175),
            Color.FromArgb(190, 140, 255),
            Color.FromArgb(255, 140, 190),
            Color.FromArgb(175, 215, 60),
            Color.FromArgb(205, 135, 85),
        };

        private static readonly Color TooSmallColor = Color.FromArgb(200, 30, 30);

        private readonly DataGridView grid;
        private readonly Label summary;
        private readonly NumericUpDown thicknessBox;
        private readonly Button drillButton;
        private bool settingThickness;

        /// <summary>Raised when the user changes the material thickness.</summary>
        public event EventHandler ThicknessChanged;

        /// <summary>Raised when the user asks to etch drill marks on the holes too small to cut.</summary>
        public event EventHandler DrillMarksRequested;

        /// <summary>The material thickness holes are checked against; zero when not known.</summary>
        public double Thickness
        {
            get => (double)thicknessBox.Value;
            set
            {
                settingThickness = true;
                try
                {
                    var clamped = System.Math.Clamp(double.IsFinite(value) ? value : 0, 0, (double)thicknessBox.Maximum);
                    thicknessBox.Value = (decimal)clamped;
                }
                finally
                {
                    settingThickness = false;
                }
            }
        }

        public HoleTableForm()
        {
            Text = "Hole Table";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9F);
            ClientSize = new Size(240, 260);
            MinimumSize = new Size(200, 150);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
                TabStop = false,
            };
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Color",
                HeaderText = "",
                FillWeight = 20,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Size",
                HeaderText = "Diameter",
                FillWeight = 50,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            });
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = "Quantity",
                HeaderText = "Qty",
                FillWeight = 30,
                SortMode = DataGridViewColumnSortMode.NotSortable,
                DefaultCellStyle = { Alignment = DataGridViewContentAlignment.MiddleRight },
            });

            summary = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 56,
                Padding = new Padding(4, 2, 4, 2),
                ForeColor = SystemColors.GrayText,
            };

            var thicknessLabel = new Label
            {
                Text = "Thickness",
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 4, 0),
            };
            thicknessBox = new NumericUpDown
            {
                Name = "numThickness",
                DecimalPlaces = 4,
                Increment = 0.0625M,
                Maximum = 100,
                Width = 70,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 8, 0),
            };
            thicknessBox.ValueChanged += (_, _) =>
            {
                if (!settingThickness)
                    ThicknessChanged?.Invoke(this, EventArgs.Empty);
            };
            drillButton = new Button
            {
                Name = "btnDrillMarks",
                Text = "Etch Drill Marks",
                AutoSize = true,
                Enabled = false,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0),
            };
            drillButton.Click += (_, _) => DrillMarksRequested?.Invoke(this, EventArgs.Empty);
            var tips = new ToolTip();
            tips.SetToolTip(thicknessBox, "Holes smaller than the material thickness can't be laser cut cleanly");
            tips.SetToolTip(drillButton, "Stop cutting the holes flagged red and etch a cross on each center to drill");

            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                WrapContents = true,
                Padding = new Padding(4),
            };
            top.Controls.Add(thicknessLabel);
            top.Controls.Add(thicknessBox);
            top.Controls.Add(drillButton);

            Controls.Add(grid);
            Controls.Add(summary);
            Controls.Add(top);
            ClientSize = new Size(280, 300);
        }

        /// <summary>The color of the hole size at <paramref name="index"/> in the table.</summary>
        public static Color ColorFor(int index)
        {
            if (index < Palette.Length)
                return Palette[index];

            // Past the palette, step the hue by the golden angle so neighbors stay apart.
            var hue = (index * 137.508) % 360;
            return FromHsv(hue, 0.6, 1.0);
        }

        /// <summary>
        /// Shows <paramref name="sizes"/> and returns each hole entity's color for the CAD view.
        /// </summary>
        public IReadOnlyDictionary<Guid, Color> ShowSizes(IReadOnlyList<HoleSize> sizes, string drawingName)
        {
            var colors = new Dictionary<Guid, Color>();
            var thickness = Thickness;
            grid.Rows.Clear();
            for (var i = 0; i < sizes.Count; i++)
            {
                var color = ColorFor(i);
                var row = grid.Rows[grid.Rows.Add("", sizes[i].DiameterText, sizes[i].Quantity)];
                var swatch = row.Cells[0].Style;
                swatch.BackColor = color;
                swatch.SelectionBackColor = color;
                if (DrillMarks.IsTooSmall(sizes[i].Diameter, thickness))
                {
                    row.DefaultCellStyle.ForeColor = TooSmallColor;
                    row.DefaultCellStyle.SelectionForeColor = TooSmallColor;
                    row.DefaultCellStyle.Font = new Font(grid.Font, FontStyle.Bold);
                    row.Cells[1].ToolTipText = "Smaller than the material thickness: too small to laser cut";
                }
                foreach (var id in sizes[i].EntityIds)
                    colors[id] = color;
            }
            grid.ClearSelection();

            var tooSmall = DrillMarks.TooSmall(sizes, thickness);
            var drillable = tooSmall.Where(s => !s.IsKeyed).Sum(s => s.Quantity);
            drillButton.Enabled = drillable > 0;

            var total = sizes.Sum(s => s.Quantity);
            var under = tooSmall.Sum(s => s.Quantity);
            Text = string.IsNullOrEmpty(drawingName) ? "Hole Table" : $"Hole Table - {drawingName}";
            summary.Text = sizes.Count == 0
                ? "No round or keyed holes. Slots and other shapes are not listed."
                : under > 0
                    ? $"{under} of {total} hole{(total == 1 ? "" : "s")} {(under == 1 ? "is" : "are")} smaller than the "
                        + "thickness and too small to laser cut. "
                        + (drillable > 0 ? "Etch drill marks to drill them." : "Keyed holes can't be drilled.")
                    : $"{total} hole{(total == 1 ? "" : "s")}, {sizes.Count} size{(sizes.Count == 1 ? "" : "s")}. "
                        + "Round and keyed holes, in drawing units.";
            summary.ForeColor = under > 0 ? TooSmallColor : SystemColors.GrayText;
            return colors;
        }

        private static Color FromHsv(double hue, double saturation, double value)
        {
            var c = value * saturation;
            var x = c * (1 - System.Math.Abs((hue / 60) % 2 - 1));
            var m = value - c;
            var (r, g, b) = (int)(hue / 60) switch
            {
                0 => (c, x, 0.0),
                1 => (x, c, 0.0),
                2 => (0.0, c, x),
                3 => (0.0, x, c),
                4 => (x, 0.0, c),
                _ => (c, 0.0, x),
            };
            return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }
    }
}
