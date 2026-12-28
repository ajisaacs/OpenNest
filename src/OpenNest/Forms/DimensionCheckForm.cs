using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Dimensions;

namespace OpenNest.Forms
{
    /// <summary>
    /// A small tool window listing the dimensions the current drawing's file carries: what each
    /// says, what the geometry measures and whether they agree. Dimensions that differ come
    /// first, and selecting a row raises <see cref="FindingSelected"/> so the view can show what
    /// was measured.
    /// </summary>
    public class DimensionCheckForm : Form
    {
        private static readonly Color FlaggedColor = Color.FromArgb(200, 30, 30);

        private readonly DataGridView grid;
        private readonly Label summary;
        private readonly Font flaggedFont;
        private IReadOnlyList<DimensionFinding> rows = Array.Empty<DimensionFinding>();

        /// <summary>
        /// Raised with the finding of the selected row, or null when none is selected.
        /// </summary>
        public event EventHandler<DimensionFinding> FindingSelected;

        public DimensionCheckForm()
        {
            Text = "Dimension Check";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Font = new Font("Segoe UI", 9F);
            MinimumSize = new Size(260, 150);

            grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                BackgroundColor = SystemColors.Window,
                BorderStyle = BorderStyle.None,
                TabStop = false,
            };
            AddColumn("Says", "Drawing says", 110);
            AddColumn("Measures", "Measures", 80);
            // Wide enough for a scale's sentence; columns only ever widen to their content.
            AddColumn("Status", "Status", 430);
            GridStyle.SizeColumnsOnceToContent(grid);
            grid.SelectionChanged += (_, _) => FindingSelected?.Invoke(this, SelectedFinding);

            summary = new Label
            {
                Dock = DockStyle.Bottom,
                Height = 40,
                Padding = new Padding(4, 2, 4, 2),
                ForeColor = SystemColors.GrayText,
            };

            Controls.Add(grid);
            Controls.Add(summary);
            flaggedFont = new Font(grid.Font, FontStyle.Bold);
            ClientSize = new Size(640, 300);
        }

        private DimensionFinding SelectedFinding =>
            grid.SelectedRows.Count == 1
                ? rows.ElementAtOrDefault(grid.SelectedRows[0].Index)
                : null;

        /// <summary>
        /// Lists <paramref name="result"/>: one line for each scale with how many dimensions are
        /// drawn to it, then every dimension: the ones that differ, the ones across a
        /// shortened view, the ones not verified and the matches, those at a scale included.
        /// </summary>
        public void ShowResult(DimensionCheckResult result, string drawingName)
        {
            var listed = result.Findings.OrderBy(Rank).ToList();
            // A scale's row has no one finding to show on the view.
            rows = result.Scales.Select(_ => (DimensionFinding)null).Concat(listed).ToList();
            grid.Rows.Clear();
            foreach (var scale in result.Scales)
                AddRow(scale);
            foreach (var finding in listed)
                AddRow(finding);
            grid.ClearSelection();

            Text = string.IsNullOrEmpty(drawingName)
                ? "Dimension Check"
                : $"Dimension Check - {drawingName}";
            summary.Text = DimensionCheckText.Summary(result);
            summary.ForeColor = result.Issues > 0 ? FlaggedColor : SystemColors.GrayText;
        }

        private static int Rank(DimensionFinding finding) =>
            finding switch
            {
                { IsDiscrepancy: true } => 0,
                { Status: DimensionStatus.Shortened } => 1,
                { Status: DimensionStatus.NotVerified } => 2,
                _ => 3,
            };

        private void AddRow(DimensionFinding finding)
        {
            var status = DimensionCheckText.Status(finding);
            var row = AddRow(finding.Says ?? string.Empty, finding.MeasuredText, status);
            row.DefaultCellStyle.ForeColor = DimensionCheckColors.InList(finding);
            if (finding.IsDiscrepancy)
                row.DefaultCellStyle.Font = flaggedFont;
        }

        private void AddRow(DimensionScale scale)
        {
            var counted = DimensionCheckText.Counted(scale);
            AddRow(counted, string.Empty, DimensionCheckText.Status(scale)).DefaultCellStyle =
                FlaggedStyle();
        }

        private DataGridViewRow AddRow(string says, string measures, string status)
        {
            var row = grid.Rows[grid.Rows.Add(says, measures, status)];
            row.Cells[2].ToolTipText = status;
            return row;
        }

        // Red would not read on the selection color; bold still marks the row there.
        private DataGridViewCellStyle FlaggedStyle() =>
            new() { ForeColor = FlaggedColor, Font = flaggedFont };

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                flaggedFont.Dispose();
            base.Dispose(disposing);
        }

        private void AddColumn(string name, string header, int width) =>
            grid.Columns.Add(new DataGridViewTextBoxColumn
            {
                Name = name,
                HeaderText = header,
                Width = width,
                SortMode = DataGridViewColumnSortMode.NotSortable,
            });
    }
}
