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
        private CancellationTokenSource cancellation;

        public CostEstimateForm(Nest nest)
        {
            InitializeComponent();

            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            Text = $"Cost Estimate - {nest.Name}";
            AddColumns(totalsGrid, new[] { "Total", "Value" });
            totalsGrid.Columns[0].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            totalsGrid.Columns[1].Width = 110;
            totalsGrid.Columns[1].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
            AddColumns(drawingsGrid, CostEstimateReport.DrawingHeaders, 70);
            Widen(drawingsGrid.Columns[0], 100);
            drawingsGrid.Columns[1].Width = 60;
            AddColumns(platesGrid, CostEstimateReport.PlateHeaders, 75);
            platesGrid.Columns[0].Width = 45;
            platesGrid.Columns[1].Width = 60;
            Widen(platesGrid.Columns[2], 100);
            platesGrid.Columns[3].Width = 70;
            platesGrid.Columns[4].Width = 80;
            platesGrid.Columns[6].Width = 70;
            platesGrid.Columns[2].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            platesGrid.Columns[5].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
            Prepare = PrepareFromSettings;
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
                    statusLabel.Text = "Estimate canceled.";
            }
            catch (Exception ex)
            {
                if (!IsDisposed && cancellation == run)
                {
                    Report = null;
                    copyButton.Enabled = false;
                    statusLabel.Text = "The estimate failed: " + ex.Message;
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
            stopButton.Enabled = running;
            shopRatesButton.Enabled = !running;
            copyButton.Enabled = !running && Report != null;
            if (running)
                statusLabel.Text = "Estimating... plates without a cutting plan are planned on a copy, which can take a while.";
        }

        private void ShowReport(CostEstimateReport report)
        {
            Report = report;
            statusLabel.Text = report.StatusText;
            statusLabel.ForeColor = report.IsComplete ? SystemColors.ControlText : Color.DarkRed;
            ratesLabel.Text = report.RatesText;

            totalsGrid.Rows.Clear();
            foreach (var total in report.Totals)
            {
                var index = totalsGrid.Rows.Add(total.Label, total.Value);
                if (total.Label == "Total")
                    totalsGrid.Rows[index].DefaultCellStyle.Font = new Font(totalsGrid.Font, FontStyle.Bold);
            }

            drawingsGrid.Rows.Clear();
            foreach (var row in report.Drawings)
                drawingsGrid.Rows.Add(row.Drawing, row.Quantity, row.TimePerPiece, row.Material, row.Machine, row.Setup,
                    row.Total, row.PerPiece);

            platesGrid.Rows.Clear();
            foreach (var row in report.Plates)
            {
                var index = platesGrid.Rows.Add(row.Plate, row.Quantity, row.Plan, row.Time, row.SheetCost, row.Basis,
                    row.FullSheet, row.Cost);
                platesGrid.Rows[index].Cells[2].ToolTipText = row.PlanNote;
            }

            warningsBox.Text = report.Warnings.Count == 0 ? "No warnings." : string.Join(Environment.NewLine, report.Warnings);
            warningsPage.Text = report.Warnings.Count == 0 ? "Warnings" : $"Warnings ({report.Warnings.Count})";
            copyButton.Enabled = true;
        }

        // The name or plan column takes the room the others leave.
        private static void Widen(DataGridViewColumn column, int minimum)
        {
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.MinimumWidth = minimum;
        }

        private static void AddColumns(DataGridView grid, string[] headers, int width = 90)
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
                    column.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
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
