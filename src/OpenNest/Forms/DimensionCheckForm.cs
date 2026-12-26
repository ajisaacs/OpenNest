using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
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
        private static readonly Color DiffersColor = Color.FromArgb(200, 30, 30);

        private readonly DataGridView grid;
        private readonly Label summary;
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
            AddColumn("Status", "Status", 220);
            grid.Columns["Status"].AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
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
            ClientSize = new Size(520, 300);
        }

        private DimensionFinding SelectedFinding =>
            grid.SelectedRows.Count == 1
                ? rows.ElementAtOrDefault(grid.SelectedRows[0].Index)
                : null;

        /// <summary>Lists <paramref name="result"/>, the dimensions that differ first.</summary>
        public void ShowResult(DimensionCheckResult result, string drawingName)
        {
            rows = result.Findings.OrderBy(Rank).ToList();
            grid.Rows.Clear();
            foreach (var finding in rows)
                AddRow(finding);
            grid.ClearSelection();

            Text = string.IsNullOrEmpty(drawingName)
                ? "Dimension Check"
                : $"Dimension Check - {drawingName}";
            summary.Text = DimensionCheckText.Summary(result);
            summary.ForeColor = result.Differing > 0 ? DiffersColor : SystemColors.GrayText;
        }

        private static int Rank(DimensionFinding finding) =>
            finding.IsDiscrepancy ? 0 : finding.Status == DimensionStatus.NotVerified ? 1 : 2;

        private void AddRow(DimensionFinding finding)
        {
            var status = DimensionCheckText.Status(finding);
            var says = finding.Says ?? string.Empty;
            var row = grid.Rows[grid.Rows.Add(says, finding.MeasuredText, status)];
            if (finding.IsDiscrepancy)
            {
                // Red would not read on the selection color; bold still marks the row there.
                row.DefaultCellStyle.ForeColor = DiffersColor;
                row.DefaultCellStyle.Font = new Font(grid.Font, FontStyle.Bold);
            }
            else if (finding.Status == DimensionStatus.NotVerified)
            {
                row.DefaultCellStyle.ForeColor = SystemColors.GrayText;
            }
            row.Cells[2].ToolTipText = status;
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
