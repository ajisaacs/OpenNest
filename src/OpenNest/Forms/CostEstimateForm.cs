using System;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Help;
using OpenNest.IO;

namespace OpenNest.Forms
{
    /// <summary>
    /// Nest &gt; Cost Estimate: times and prices the nest (<see cref="NestEstimator"/>) off the UI
    /// thread and shows the totals, a row per drawing and per plate, and the warnings. The estimate
    /// runs on an in-memory copy of the nest, so the open nest is never changed, and plates without
    /// a cutting plan are planned only on that copy. See docs/nest-estimates.md.
    /// </summary>
    public partial class CostEstimateForm : Form
    {
        private readonly Nest nest;
        private readonly Font totalFont;
        private readonly Font boldFont;
        private CancellationTokenSource cancellation;

        public CostEstimateForm(Nest nest)
        {
            InitializeComponent();

            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            Text = $"Cost Estimate - {nest.Name}";
            totalFont = new Font(Font.FontFamily, 14F, FontStyle.Bold);
            boldFont = new Font(Font, FontStyle.Bold);
            Disposed += (_, _) =>
            {
                totalFont.Dispose();
                boldFont.Dispose();
                statusIcon.Image?.Dispose();
            };
            StyleGrid(drawingsGrid);
            StyleGrid(platesGrid);
            StyleGrid(timeGrid);
            AddColumns(drawingsGrid, CostEstimateReport.DrawingHeaders, 70);
            Widen(drawingsGrid.Columns[0], 100);
            drawingsGrid.Columns[1].Width = 78;
            drawingsGrid.Columns[2].Width = 82;
            drawingsGrid.Columns[3].Width = 90;
            AlignLeft(drawingsGrid.Columns[3]);
            AddColumns(platesGrid, CostEstimateReport.PlateHeaders, 75);
            platesGrid.Columns[0].Width = 45;
            platesGrid.Columns[1].Width = 78;
            Widen(platesGrid.Columns[2], 150);
            platesGrid.Columns[3].Width = 70;
            platesGrid.Columns[4].Width = 80;
            platesGrid.Columns[6].Width = 70;
            AlignLeft(platesGrid.Columns[2]);
            AlignLeft(platesGrid.Columns[5]);
            AddColumns(timeGrid, CutTimeReport.BreakdownColumns.ToArray(), 110);
            Widen(timeGrid.Columns[0], 200);
            timeGrid.Columns[3].Width = 170;
            Prepare = PrepareFromSettings;
            ShowStatus(StatusKind.Running, statusLabel.Text);
        }

        private CostEstimateForm() => InitializeComponent();

        /// <summary>
        /// What the estimate runs with, read on the UI thread before each run: the options and how the
        /// shop rates read. Replaceable for tests.
        /// </summary>
        internal Func<(NestEstimateOptions Options, ShopRatesStatus RatesStatus)> Prepare { get; set; }

        /// <summary>The estimate itself, run off the UI thread on a copy of the nest. Replaceable for tests.</summary>
        internal Func<Nest, NestEstimateOptions, CancellationToken, NestEstimate> Estimator { get; set; } = NestEstimator.Estimate;

        /// <summary>Opens Shop Rates; true when they were saved, so the estimate runs again. Replaceable for tests.</summary>
        internal Func<IWin32Window, bool> EditShopRates { get; set; } = ShopRatesForm.ShowAndSave;

        /// <summary>The run in progress or last finished; completes when its results are shown.</summary>
        internal Task Running { get; private set; } = Task.CompletedTask;

        /// <summary>What is shown, or null before the first estimate finishes (or after one fails).</summary>
        public CostEstimateReport Report { get; private set; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Running = RunAsync();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            cancellation?.Cancel();
            base.OnFormClosing(e);
        }

        /// <summary>Estimates again, canceling a run in progress.</summary>
        internal Task Rerun() => Running = RunAsync();

        private async Task RunAsync()
        {
            cancellation?.Cancel();
            using var run = new CancellationTokenSource();
            cancellation = run;
            SetRunning(true);
            try
            {
                var (options, ratesStatus) = Prepare();
                // The copy is taken here, on the UI thread, so nothing edits the nest while it is read;
                // the estimate (and any planning) then runs only on the copy.
                var snapshot = NestSnapshot.Capture(nest);
                var estimator = Estimator;
                var estimate = await Task.Run(() => estimator(snapshot.Restore(), options, run.Token), run.Token);
                if (IsDisposed || cancellation != run)
                    return;
                ShowReport(new CostEstimateReport(estimate, ratesStatus));
            }
            catch (OperationCanceledException)
            {
                if (!IsDisposed && cancellation == run)
                    ShowStatus(StatusKind.Stopped, Report == null
                        ? "Estimate canceled."
                        : "Estimate canceled: the figures shown are from the last estimate.");
                warningsLink.Visible = Report?.Warnings.Count > 0;
            }
            catch (Exception ex)
            {
                if (!IsDisposed && cancellation == run)
                {
                    ClearReport();
                    ShowStatus(StatusKind.Problem, "The estimate failed: " + ex.Message);
                }
            }
            finally
            {
                if (cancellation == run)
                {
                    cancellation = null;
                    if (!IsDisposed)
                        SetRunning(false);
                }
            }
        }

        private (NestEstimateOptions, ShopRatesStatus) PrepareFromSettings()
        {
            var rates = MachineSettings.LoadShopRates(out var status);
            SharedSettings.WarnIfOffline(this);
            var options = new NestEstimateOptions
            {
                CutParameters = SavedCutParameters.Load(nest),
                Machine = MachineSettings.FindMachine(nest.Machine),
                ShopRates = rates,
                Materials = MachineSettings.LoadMaterials().ToList(),
            };
            return (options, status);
        }

        private void SetRunning(bool running)
        {
            progressBar.Visible = running;
            stopButton.Visible = running;
            ratesLabel.Visible = !running;
            stopButton.Enabled = running;
            shopRatesButton.Enabled = !running;
            copyButton.Enabled = !running && Report != null;
            if (running)
                ShowStatus(StatusKind.Running,
                    "Estimating... plates without a cutting plan are planned on a copy, which can take a while.");
        }

        private void ShowReport(CostEstimateReport report)
        {
            Report = report;
            ShowStatus(StatusOf(report), report.StatusText);
            ratesLabel.Text = report.RatesText;
            ShowTotals(report);

            drawingsGrid.Rows.Clear();
            foreach (var row in report.Drawings)
            {
                var index = drawingsGrid.Rows.Add(row.Drawing, row.Quantity, row.TimePerPiece, row.Unload, row.Material,
                    row.Machine, row.Setup, row.Handling, row.Idle, row.Total, row.PerPiece);
                var cells = drawingsGrid.Rows[index].Cells;
                cells[2].ToolTipText = row.TimeNote;
                cells[3].ToolTipText = row.UnloadNote;
                cells[7].ToolTipText = row.HandlingNote;
                cells[8].ToolTipText = IdleNote;
            }
            drawingsGrid.ClearSelection();

            platesGrid.Rows.Clear();
            foreach (var row in report.Plates)
            {
                var index = platesGrid.Rows.Add(row.Plate, row.Quantity, row.Plan, row.Time, row.SheetCost, row.Basis,
                    row.FullSheet, row.Cost);
                platesGrid.Rows[index].Cells[2].ToolTipText = row.PlanNote;
            }
            platesGrid.ClearSelection();

            timeGrid.Rows.Clear();
            foreach (var row in report.TimeRows)
            {
                var index = timeGrid.Rows.Add(row.Cells.Cast<object>().ToArray());
                if (row.IsTotal)
                    timeGrid.Rows[index].DefaultCellStyle.Font = boldFont;
            }
            // The last line is already inside the motion times above it.
            if (timeGrid.Rows.Count > 0)
                timeGrid.Rows[timeGrid.Rows.Count - 1].DefaultCellStyle.ForeColor = SystemColors.GrayText;
            timeGrid.ClearSelection();

            var count = report.Warnings.Count;
            warningsBox.Text = count == 0
                ? "No warnings."
                : string.Join(Environment.NewLine + Environment.NewLine, report.Warnings.Select(w => "\u2022  " + w));
            warningsPage.Text = count == 0 ? "Warnings" : $"Warnings ({count})";
            warningsLink.Text = count == 1 ? "Show the warning" : $"Show {count} warnings";
            warningsLink.Visible = count > 0;
            copyButton.Enabled = true;
        }

        // A failed run leaves nothing on screen that could pass for its result.
        private void ClearReport()
        {
            Report = null;
            copyButton.Enabled = false;
            ClearTotals();
            drawingsGrid.Rows.Clear();
            platesGrid.Rows.Clear();
            timeGrid.Rows.Clear();
            ratesLabel.Text = "";
            warningsBox.Text = "";
            warningsPage.Text = "Warnings";
            warningsLink.Visible = false;
        }

        private void ClearTotals()
        {
            foreach (var control in summaryTable.Controls.Cast<Control>().ToList())
                control.Dispose();
            summaryTable.Controls.Clear();
            summaryTable.RowStyles.Clear();
            summaryTable.RowCount = 0;
        }

        /// <summary>
        /// The totals as a receipt: machine time and sheets; a rule, how material is figured
        /// (indented and gray) down to the material line; a rule, the other money; a rule and the total in
        /// large type. Unknown money is a gray dash.
        /// </summary>
        private void ShowTotals(CostEstimateReport report)
        {
            summaryTable.SuspendLayout();
            ClearTotals();

            foreach (var total in report.Totals)
            {
                if (total.StartsGroup)
                    AddRule();
                var isTotal = total.Style == CostEstimateTotalStyle.Total;
                var font = isTotal ? totalFont : Font;
                var isDetail = total.Style == CostEstimateTotalStyle.Detail;
                var indent = isDetail ? 12 : 0;
                var row = summaryTable.RowCount++;
                summaryTable.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                summaryTable.Controls.Add(new Label
                {
                    AutoSize = true,
                    Text = total.Label,
                    Font = font,
                    ForeColor = isDetail ? SystemColors.GrayText : SystemColors.ControlText,
                    Margin = new Padding(indent, isTotal ? 4 : 3, 8, 3),
                }, 0, row);
                summaryTable.Controls.Add(new Label
                {
                    AutoSize = true,
                    Anchor = AnchorStyles.Right,
                    Name = TotalValueName(total.Label),
                    Text = total.Value,
                    Font = font,
                    ForeColor = isDetail || total.Value == MoneyText.Unknown ? SystemColors.GrayText : SystemColors.ControlText,
                    Margin = new Padding(0, isTotal ? 4 : 3, 0, 3),
                }, 1, row);
            }
            summaryTable.ResumeLayout();

            void AddRule()
            {
                var row = summaryTable.RowCount++;
                summaryTable.RowStyles.Add(new RowStyle(SizeType.Absolute, 11F));
                var rule = new Label
                {
                    AutoSize = false,
                    Height = 1,
                    Dock = DockStyle.Fill,
                    BackColor = SystemColors.ControlLight,
                    Margin = new Padding(0, 5, 0, 5),
                };
                summaryTable.Controls.Add(rule, 0, row);
                summaryTable.SetColumnSpan(rule, 2);
            }
        }

        private const string IdleNote = "The machine waiting at pallet changes because loading the next sheet and "
            + "unloading the last one take longer than the sheet now cutting, at the hourly rate.";

        /// <summary>The name of the label holding a total's value, such as "Total" or "Machine time".</summary>
        internal static string TotalValueName(string label) => "totalValue:" + label;

        private enum StatusKind { Running, Stopped, Good, Caution, Problem }

        // Complete with every price known is good; complete with unknown money needs a look at the
        // warnings; not complete means the numbers can't be quoted as they are.
        private static StatusKind StatusOf(CostEstimateReport report) =>
            !report.IsComplete ? StatusKind.Problem
            : report.Estimate.TotalCost == null ? StatusKind.Caution
            : StatusKind.Good;

        private void ShowStatus(StatusKind kind, string text)
        {
            statusLabel.Text = text;
            var (back, icon) = kind switch
            {
                StatusKind.Good => (Color.FromArgb(230, 244, 234), SystemIcons.Information),
                StatusKind.Caution => (Color.FromArgb(255, 244, 206), SystemIcons.Warning),
                StatusKind.Problem => (Color.FromArgb(253, 231, 233), SystemIcons.Error),
                _ => (SystemColors.Control, null),
            };
            statusPanel.BackColor = back;
            var old = statusIcon.Image;
            statusIcon.Image = icon?.ToBitmap();
            old?.Dispose();
            statusIcon.Visible = icon != null;
            if (kind is StatusKind.Running or StatusKind.Stopped)
                warningsLink.Visible = false;
        }

        private void warningsLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) =>
            tabControl.SelectedTab = warningsPage;

        // Read-only report grids: flat headers, light horizontal rules, banded rows and unknown
        // money in gray, so the figures stand out rather than the grid.
        internal static void StyleGrid(DataGridView grid)
        {
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.ReadOnly = true;
            grid.RowHeadersVisible = false;
            grid.StandardTab = true;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.BackgroundColor = SystemColors.Window;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Color.FromArgb(226, 226, 226);
            grid.EnableHeadersVisualStyles = false;
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
            var header = grid.ColumnHeadersDefaultCellStyle;
            header.BackColor = Color.FromArgb(243, 243, 243);
            header.ForeColor = SystemColors.ControlText;
            header.SelectionBackColor = header.BackColor;
            header.SelectionForeColor = header.ForeColor;
            header.Padding = new Padding(4, 6, 4, 6);
            header.WrapMode = DataGridViewTriState.True;
            grid.DefaultCellStyle.Padding = new Padding(4, 0, 4, 0);
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(204, 228, 247);
            grid.DefaultCellStyle.SelectionForeColor = SystemColors.ControlText;
            grid.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(249, 249, 249);
            grid.RowTemplate.Height = 26;
            grid.CellFormatting += (_, e) =>
            {
                if (e.Value is string text && text == MoneyText.Unknown)
                    e.CellStyle.ForeColor = SystemColors.GrayText;
            };
        }

        // The name or plan column takes the room the others leave.
        internal static void Widen(DataGridViewColumn column, int minimum)
        {
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.MinimumWidth = minimum;
        }

        internal static void AlignLeft(DataGridViewColumn column)
        {
            column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleLeft;
        }

        internal static void AddColumns(DataGridView grid, string[] headers, int width = 90)
        {
            for (var i = 0; i < headers.Length; i++)
            {
                var column = new DataGridViewTextBoxColumn
                {
                    HeaderText = headers[i],
                    Name = headers[i],
                    SortMode = DataGridViewColumnSortMode.NotSortable,
                    Width = width,
                };
                // Names stay left; numbers and money line up on the right.
                if (i > 0)
                {
                    column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
                    column.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleRight;
                }
                grid.Columns.Add(column);
            }
        }

        private void stopButton_Click(object sender, EventArgs e)
        {
            stopButton.Enabled = false;
            cancellation?.Cancel();
        }

        private void shopRatesButton_Click(object sender, EventArgs e)
        {
            if (EditShopRates(this))
                Rerun();
        }

        private void copyButton_Click(object sender, EventArgs e)
        {
            if (Report == null)
                return;
            try
            {
                Clipboard.SetText(Report.ToTabSeparated(nest.Name));
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                MessageBox.Show(this, "The estimate could not be copied.\n\n" + ex.Message, "Cost Estimate",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void helpLink_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e) =>
            HelpTopics.Show(this, HelpTopics.CostEstimate);
    }
}
