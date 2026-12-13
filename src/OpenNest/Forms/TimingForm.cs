using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Help;
using NumericUpDown = OpenNest.Controls.NumericUpDown;

namespace OpenNest.Forms
{
    /// <summary>
    /// Nest &gt; Calculate Cut Time: the nest's cut time with a bar splitting it by kind of motion,
    /// the values it was timed with on the left, and tables by kind, drawing, plate and part. It
    /// opens timed with the nest's machine: its acceleration and the rates it sets for the nest's
    /// thickness, with this PC's saved values for the rest. The boxes override the rates and the
    /// times follow; Reset puts back the values it opened with. Rates the machine supplies are
    /// never saved over; the others are remembered on closing.
    /// </summary>
    public sealed class TimingForm : Form
    {
        private const int SwatchSize = 11;
        private const int SwatchIndent = 22;
        private const int MinimumColumnWidth = 50;
        private const int MeasuredRowCount = 50;

        private readonly Nest nest;
        private readonly MachineConfig machine;
        private readonly CutTimeProcess process;
        private readonly CutParameters defaults;
        private readonly Label cutTimeLabel;
        private readonly Label scopeLabel;
        private readonly TimeSplitBar splitBar;
        private readonly NumericUpDown feedBox, holeFeedBox, rapidBox, pierceBox;
        private readonly CheckBox skipEtchBox;
        private readonly LinkLabel resetLink;
        private readonly TableLayoutPanel summaryTable;
        private readonly List<Label> figureLabels = new();
        private readonly TabControl tabs;
        private readonly DataGridView breakdownGrid, drawingsGrid, platesGrid, partsGrid;
        private readonly Font titleFont;
        private readonly Font boldFont;
        // The exact values the boxes were filled with; a box rounds what it shows (see CutTimeEntry.Entered).
        private readonly decimal shownFeed, shownHoleFeed, shownRapid, shownPierce;
        // Each box's value as typed so far. A box's own Value must not be read while it is being typed
        // in: that commits the half-typed text, reformats it and moves the caret.
        private readonly Dictionary<NumericUpDown, decimal> typed = new();
        // Timing a large nest takes a moment, so a run of changes is timed once it settles.
        private readonly Timer recalculate = new() { Interval = 250 };
        private CutTimeReport report;

        /// <param name="nest">The nest to time.</param>
        /// <param name="machine">The nest's machine, or null when it has none on file (full speed).</param>
        public TimingForm(Nest nest, MachineConfig machine)
        {
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            this.machine = machine;
            process = CutTimeProcess.For(machine, nest);
            defaults = SavedCutParameters.Load(nest, machine);

            SuspendLayout();
            Text = $"Cut Time - {nest.Name}";
            AutoScaleMode = AutoScaleMode.None;
            Font = new Font("Microsoft Sans Serif", 9.75F);
            titleFont = new Font(Font.FontFamily, 20F, FontStyle.Bold);
            boldFont = new Font(Font, FontStyle.Bold);
            ClientSize = new Size(1028, 580);
            MinimumSize = new Size(760, 520);
            MinimizeBox = false;
            ShowIcon = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;

            cutTimeLabel = new Label { Name = "cutTimeLabel", AutoSize = true, Font = titleFont, Margin = new Padding(0) };
            scopeLabel = new Label
            {
                Name = "scopeLabel",
                AutoSize = true,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(8, 12, 0, 0),
            };
            splitBar = new TimeSplitBar { Name = "splitBar", Dock = DockStyle.Bottom };

            var rate = " " + UnitsHelper.GetShortTimeUnitPair(nest.Units);
            feedBox = NewBox("feedBox", defaults.Feedrate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rate);
            holeFeedBox = NewBox("holeFeedBox", defaults.HoleFeedrate ?? defaults.Feedrate, CutTimeEntry.MinimumRate,
                CutTimeEntry.MaximumRate, 0, rate);
            rapidBox = NewBox("rapidBox", defaults.RapidTravelRate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate, 0, rate);
            pierceBox = NewBox("pierceBox", defaults.PierceTime.TotalSeconds, 0, CutTimeEntry.MaximumPierce, 2, " s");
            (shownFeed, shownHoleFeed, shownRapid, shownPierce) =
                (feedBox.Value, holeFeedBox.Value, rapidBox.Value, pierceBox.Value);
            skipEtchBox = new CheckBox
            {
                Name = "skipEtchBox",
                Text = "Skip etch-only contours",
                Checked = defaults.SkipScribe,
                AutoSize = true,
                Margin = new Padding(0, 6, 0, 3),
            };
            skipEtchBox.CheckedChanged += (_, _) => RecalculateSoon();
            resetLink = new LinkLabel
            {
                Name = "resetLink",
                Text = "Reset",
                AutoSize = true,
                Anchor = AnchorStyles.Right,
                Enabled = false,
                Margin = new Padding(0, 0, 0, 6),
            };
            resetLink.LinkClicked += (_, _) => ResetRates();
            summaryTable = CreateSummary();

            breakdownGrid = NewGrid("breakdownGrid", CutTimeReport.BreakdownColumns);
            breakdownGrid.Columns[0].DefaultCellStyle.Padding = new Padding(SwatchIndent, 0, 4, 0);
            breakdownGrid.CellPainting += PaintSwatch;
            drawingsGrid = NewGrid("drawingsGrid", CutTimeReport.DrawingColumns);
            platesGrid = NewGrid("platesGrid", CutTimeReport.PlateColumns);
            partsGrid = NewGrid("partsGrid", CutTimeReport.PartColumns, fillColumn: 2);

            tabs = new TabControl { Name = "tabs", Dock = DockStyle.Fill, Padding = new Point(12, 4) };
            tabs.TabPages.Add(CreatePage("Breakdown", breakdownGrid));
            tabs.TabPages.Add(CreatePage("Drawings", drawingsGrid));
            tabs.TabPages.Add(CreatePage("Plates", platesGrid));
            tabs.TabPages.Add(CreatePage("Parts", partsGrid));

            Controls.Add(CreateBody());
            Controls.Add(CreateHeader());
            Controls.Add(CreateButtons());
            // Not a rate box, where a stray key would change the time.
            ActiveControl = tabs;

            recalculate.Tick += (_, _) => Recalculate();
            Disposed += (_, _) =>
            {
                recalculate.Dispose();
                titleFont.Dispose();
                boldFont.Dispose();
            };
            ResumeLayout(true);
            Recalculate();
        }

        private Panel CreateHeader()
        {
            var title = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
            title.Controls.Add(cutTimeLabel);
            title.Controls.Add(scopeLabel);
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 78,
                BackColor = SystemColors.Window,
                Padding = new Padding(14, 10, 14, 14),
            };
            header.Controls.Add(title);
            header.Controls.Add(splitBar);
            return header;
        }

        private TableLayoutPanel CreateBody()
        {
            var summary = new Panel
            {
                BackColor = SystemColors.Window,
                BorderStyle = BorderStyle.FixedSingle,
                Dock = DockStyle.Fill,
                AutoScroll = true,
                Margin = new Padding(3, 3, 9, 3),
                Padding = new Padding(14, 12, 14, 12),
            };
            summary.Controls.Add(summaryTable);
            var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(9, 9, 9, 6) };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 290F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            body.Controls.Add(summary, 0, 0);
            body.Controls.Add(tabs, 1, 0);
            return body;
        }

        private BottomPanel CreateButtons()
        {
            var panel = new BottomPanel { Size = new Size(ClientSize.Width, 50) };
            var help = new LinkLabel { Text = "How the cut time is figured", AutoSize = true, Location = new Point(12, 18) };
            help.LinkClicked += (_, _) => HelpTopics.Show(this, HelpTopics.CutTime);
            var close = new Button
            {
                Text = "Close",
                DialogResult = DialogResult.Cancel,
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Bounds = new Rectangle(panel.Width - 102, 11, 90, 28),
                UseVisualStyleBackColor = true,
            };
            var copy = new Button
            {
                Name = "copyButton",
                Text = "Copy",
                Anchor = AnchorStyles.Top | AnchorStyles.Right,
                Bounds = new Rectangle(panel.Width - 198, 11, 90, 28),
                UseVisualStyleBackColor = true,
            };
            copy.Click += (_, _) => CopySelectedTable();
            new ToolTip().SetToolTip(copy, "Copy the open table, ready to paste into a spreadsheet");
            panel.Controls.AddRange(new Control[] { help, copy, close });
            CancelButton = close;
            return panel;
        }

        // What it was timed with, then the distances and counts behind the time.
        private TableLayoutPanel CreateSummary()
        {
            var table = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 2,
                Dock = DockStyle.Top,
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            table.ColumnStyles.Add(new ColumnStyle());

            void Span(Control control)
            {
                table.Controls.Add(control);
                table.SetColumnSpan(control, 2);
            }

            void Caption(string text, int top) => Span(new Label
            {
                Text = text,
                AutoSize = true,
                Font = boldFont,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, top, 0, 6),
            });

            void Field(string text, Control value)
            {
                table.Controls.Add(new Label { Text = text, AutoSize = true, Margin = new Padding(0, 6, 8, 3) });
                value.Anchor = AnchorStyles.Right;
                table.Controls.Add(value);
            }

            table.Controls.Add(new Label
            {
                Text = "Timed with",
                AutoSize = true,
                Font = boldFont,
                ForeColor = SystemColors.GrayText,
                Margin = new Padding(0, 0, 0, 6),
            });
            table.Controls.Add(resetLink);
            Span(new Label
            {
                Name = "machineLabel",
                Text = CutTimeEntry.MachineText(machine),
                AutoSize = true,
                MaximumSize = new Size(240, 0),
                Margin = new Padding(0, 0, 0, 3),
            });
            if (process != null)
            {
                Span(new Label
                {
                    Name = "processLabel",
                    Text = process.Note,
                    AutoSize = true,
                    MaximumSize = new Size(240, 0),
                    ForeColor = SystemColors.GrayText,
                    Margin = new Padding(0, 0, 0, 6),
                });
            }
            Field("Outside feed", feedBox);
            Field("Hole feed", holeFeedBox);
            Field("Rapid", rapidBox);
            Field("Pierce", pierceBox);
            Span(skipEtchBox);
            Span(new Label
            {
                AutoSize = false,
                Height = 1,
                Dock = DockStyle.Fill,
                BackColor = SystemColors.ControlLight,
                Margin = new Padding(0, 8, 0, 0),
            });
            Caption("Nest totals", 12);
            return table;
        }

        private NumericUpDown NewBox(string name, double value, decimal minimum, decimal maximum, int decimals, string suffix)
        {
            var box = CutSimulatorForm.NewNumber(value, minimum, maximum, decimals, suffix);
            box.Name = name;
            var committed = box.Value;
            typed[box] = committed;
            box.ValueChanged += (_, _) => committed = box.Value;
            box.TextChanged += (_, _) =>
            {
                // Text that is not a number, such as an emptied box, times the value the box goes back
                // to when it is left, not the last digit that was in it.
                var now = NumericUpDown.TryParseInput(box.Text, box.Suffix, out var entered)
                    ? System.Math.Clamp(entered, box.Minimum, box.Maximum)
                    : committed;
                if (now == typed[box])
                    return;
                typed[box] = now;
                RecalculateSoon();
            };
            return box;
        }

        // The exact value the box was filled with while it still shows it (see CutTimeEntry.Entered).
        private decimal Entered(NumericUpDown box, decimal shown) =>
            CutTimeEntry.Entered(typed[box], shown, box.DecimalPlaces);

        private static DataGridView NewGrid(string name, IReadOnlyList<string> columns, int fillColumn = 0)
        {
            var grid = new DataGridView { Name = name, Dock = DockStyle.Fill };
            CostEstimateForm.StyleGrid(grid);
            CostEstimateForm.AddColumns(grid, columns.ToArray(), MinimumColumnWidth);
            CostEstimateForm.Widen(grid.Columns[fillColumn], fillColumn == 0 && columns[0] == "Plate" ? 60 : 150);
            CostEstimateForm.AlignLeft(grid.Columns[fillColumn]);
            // A grid makes its first cell current, and so selected, when its tab is first shown.
            grid.VisibleChanged += (_, _) =>
            {
                if (grid.Visible && grid.IsHandleCreated)
                    grid.BeginInvoke(grid.ClearSelection);
            };
            return grid;
        }

        private static TabPage CreatePage(string text, Control content)
        {
            var page = new TabPage(text) { UseVisualStyleBackColor = true, Padding = new Padding(3) };
            page.Controls.Add(content);
            return page;
        }

        // Each kind's color from the bar, beside its name.
        private static void PaintSwatch(object sender, DataGridViewCellPaintingEventArgs e)
        {
            if (e.ColumnIndex != 0 || e.RowIndex < 0 || e.RowIndex >= CutTimeReport.Kinds.Count)
                return;
            e.Paint(e.ClipBounds, DataGridViewPaintParts.All);
            using var brush = new SolidBrush(TimeSplitBar.ColorOf(e.RowIndex));
            e.Graphics.FillRectangle(brush, e.CellBounds.Left + 7,
                e.CellBounds.Top + (e.CellBounds.Height - SwatchSize) / 2, SwatchSize, SwatchSize);
            e.Handled = true;
        }

        private void ResetRates()
        {
            feedBox.Value = shownFeed;
            holeFeedBox.Value = shownHoleFeed;
            rapidBox.Value = shownRapid;
            pierceBox.Value = shownPierce;
            skipEtchBox.Checked = defaults.SkipScribe;
        }

        private CutParameters GetCutParameters() =>
            CutTimeEntry.Parameters(Entered(feedBox, shownFeed), Entered(holeFeedBox, shownHoleFeed),
                Entered(rapidBox, shownRapid), Entered(pierceBox, shownPierce),
                skipEtchBox.Checked, nest.Units, machine, process?.EtchFeedrate);

        private void RecalculateSoon()
        {
            recalculate.Stop();
            recalculate.Start();
        }

        internal void Recalculate()
        {
            recalculate.Stop();
            ShowReport(CutTimeReport.ForNest(nest, GetCutParameters()));
        }

        private void ShowReport(CutTimeReport value)
        {
            report = value;
            cutTimeLabel.Text = report.CutTimeText;
            scopeLabel.Text = "for " + report.ScopeText;
            splitBar.SetReport(report);
            resetLink.Enabled = Entered(feedBox, shownFeed) != shownFeed || Entered(holeFeedBox, shownHoleFeed) != shownHoleFeed
                || Entered(rapidBox, shownRapid) != shownRapid || Entered(pierceBox, shownPierce) != shownPierce
                || skipEtchBox.Checked != defaults.SkipScribe;

            var figures = report.Figures;
            for (var i = 0; i < figures.Count; i++)
            {
                if (i == figureLabels.Count)
                {
                    summaryTable.Controls.Add(new Label { Text = figures[i].Label, AutoSize = true, Margin = new Padding(0, 3, 8, 3) });
                    var label = new Label { AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 3, 0, 3) };
                    figureLabels.Add(label);
                    summaryTable.Controls.Add(label);
                }
                figureLabels[i].Text = figures[i].Value;
            }

            Fill(breakdownGrid, report.BreakdownRows);
            // Kinds this nest has none of, and the last line, which is already inside the times above it.
            for (var i = 0; i < breakdownGrid.Rows.Count; i++)
            {
                if (i == breakdownGrid.Rows.Count - 1 || i < CutTimeReport.Kinds.Count && report.KindTimes[i] <= TimeSpan.Zero)
                    breakdownGrid.Rows[i].DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
            Fill(drawingsGrid, report.DrawingRows);
            Fill(platesGrid, report.PlateRows);
            Fill(partsGrid, report.PartRows);
            foreach (var grid in new[] { drawingsGrid, platesGrid, partsGrid })
            {
                foreach (DataGridViewColumn column in grid.Columns)
                    column.Visible = !report.IsUnused(column.HeaderText);
            }
        }

        private void Fill(DataGridView grid, IReadOnlyList<CutTimeRow> rows)
        {
            var top = grid.FirstDisplayedScrollingRowIndex;
            grid.Rows.Clear();
            foreach (var row in rows)
            {
                var index = grid.Rows.Add(row.Cells.Cast<object>().ToArray());
                if (row.IsTotal)
                    grid.Rows[index].DefaultCellStyle.Font = boldFont;
            }
            grid.ClearSelection();
            WidenToFit(grid);
            // A new rate keeps the rows that were in view.
            if (top > 0 && top < grid.Rows.Count)
                grid.FirstDisplayedScrollingRowIndex = top;
        }

        // Widens columns to their first rows and the last, the total; never narrows one, so widths
        // hold still while a rate is typed.
        private void WidenToFit(DataGridView grid)
        {
            var rows = Enumerable.Range(0, grid.Rows.Count).Take(MeasuredRowCount)
                .Append(grid.Rows.Count - 1).Where(i => i >= 0).ToList();
            foreach (DataGridViewColumn column in grid.Columns)
            {
                if (column.AutoSizeMode == DataGridViewAutoSizeColumnMode.Fill)
                    continue;
                var texts = rows.Select(i => (string)grid.Rows[i].Cells[column.Index].Value)
                    .Concat(column.HeaderText.Split(' '));
                var width = texts.Max(text => TextRenderer.MeasureText(text, boldFont).Width) + 14;
                if (width > column.Width)
                    column.Width = width;
            }
        }

        private void CopySelectedTable() => Clipboard.SetText(SelectedTableText());

        /// <summary>The open table as tab-separated text, timed with what the boxes hold now.</summary>
        internal string SelectedTableText()
        {
            if (recalculate.Enabled)
                Recalculate();
            var (columns, rows) = tabs.SelectedIndex switch
            {
                0 => (CutTimeReport.BreakdownColumns, report.BreakdownRows),
                1 => (CutTimeReport.DrawingColumns, report.DrawingRows),
                2 => (CutTimeReport.PlateColumns, report.PlateRows),
                _ => (CutTimeReport.PartColumns, report.PartRows),
            };
            return CutTimeReport.ToTabSeparated(columns, rows);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            recalculate.Stop();
            SavedCutParameters.Save(GetCutParameters(), process, machine);
            base.OnFormClosed(e);
        }
    }
}
