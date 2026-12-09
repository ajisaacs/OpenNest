using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Forms
{
    /// <summary>
    /// Calculate Cut Time's result: the summary (cut time, distances, counts and the rates used),
    /// then where the time goes by kind of motion, per plate and per part, each table copyable.
    /// </summary>
    public partial class TimingForm : Form
    {
        private readonly TabControl tabs;
        private readonly ListView breakdownList;
        private readonly ListView platesList;
        private readonly ListView partsList;
        private readonly Button copyButton;
        private CutTimeReport report;
        private Font boldFont;

        public TimingForm()
        {
            InitializeComponent();

            breakdownList = CreateList("breakdownList");
            platesList = CreateList("platesList");
            partsList = CreateList("partsList");

            SuspendLayout();
            Controls.Remove(tableLayoutPanel1);
            tableLayoutPanel1.Dock = DockStyle.None;
            tableLayoutPanel1.Location = Point.Empty;

            tabs = new TabControl { Name = "tabs", Dock = DockStyle.Fill };
            var summary = CreatePage("Summary", tableLayoutPanel1);
            summary.AutoScroll = true;
            tabs.TabPages.Add(summary);
            tabs.TabPages.Add(CreatePage("Breakdown", breakdownList));
            tabs.TabPages.Add(CreatePage("Plates", platesList));
            tabs.TabPages.Add(CreatePage("Parts", partsList));
            tabs.SelectedIndexChanged += (_, _) => copyButton.Enabled = SelectedTable() != null;
            Controls.Add(tabs);
            tabs.BringToFront();

            copyButton = new Button
            {
                Name = "copyButton",
                Text = "Copy",
                Enabled = false,
                Size = button1.Size,
                Anchor = AnchorStyles.Bottom | AnchorStyles.Right,
                UseVisualStyleBackColor = true,
            };
            copyButton.Location = new Point(button1.Left - copyButton.Width - button1.Margin.Left * 2, button1.Top);
            copyButton.Click += (_, _) => CopySelectedTable();
            bottomPanel1.Controls.Add(copyButton);

            // The tables need room; the summary keeps its designed size.
            MinimumSize = Size;
            ClientSize = new Size(ClientSize.Width * 5 / 2, ClientSize.Height * 5 / 4);
            MaximizeBox = true;
            Disposed += (_, _) => boldFont?.Dispose();
            ResumeLayout(true);
        }

        public Units Units { get; set; }

        public void SetCutTime(TimeSpan timeSpan)
        {
            cutTimeLabel.Text = GetTimeMsg(timeSpan);
        }

        public void SetCutDistance(double dist)
        {
            cutDistanceLabel.Text = CutTimeReport.DistanceText(dist, Units);
        }

        public void SetRapidDistance(double dist)
        {
            rapidDistanceLabel.Text = CutTimeReport.DistanceText(dist, Units);
        }

        public void SetIntersectionCount(int count)
        {
            interectionsLabel.Text = count.ToString();
        }

        public void SetPierceCount(int count)
        {
            piercesLabel.Text = count.ToString();
        }

        public void SetCutParameters(CutParameters cutparams)
        {
            feedrateLabel.Text = CutTimeReport.RateText(cutparams.Feedrate, Units);
            rapidLabel.Text = CutTimeReport.RateText(cutparams.RapidTravelRate, Units);
            pierceTimeLabel.Text = GetTimeMsg(cutparams.PierceTime);
        }

        /// <summary>Shows everything <paramref name="report"/> holds, in its units.</summary>
        public void SetReport(CutTimeReport report)
        {
            this.report = report;
            Units = report.Units;
            cutTimeLabel.Text = report.CutTimeText;
            cutDistanceLabel.Text = report.CutDistanceText;
            rapidDistanceLabel.Text = report.RapidDistanceText;
            interectionsLabel.Text = report.IntersectionCountText;
            piercesLabel.Text = report.PierceCountText;
            feedrateLabel.Text = report.FeedrateText;
            rapidLabel.Text = report.RapidText;
            pierceTimeLabel.Text = report.PierceTimeText;

            Fill(breakdownList, CutTimeReport.BreakdownColumns, report.BreakdownRows, leftColumns: 1);
            Fill(platesList, CutTimeReport.PlateColumns, report.PlateRows, leftColumns: 0);
            Fill(partsList, CutTimeReport.PartColumns, report.PartRows, leftColumns: 0, textColumn: 2);
            copyButton.Enabled = SelectedTable() != null;
        }

        public static string GetTimeMsg(TimeSpan time) => CutTimeReport.FormatTime(time);

        private static ListView CreateList(string name)
        {
            var list = new ListView
            {
                Name = name,
                Dock = DockStyle.Fill,
                View = View.Details,
                FullRowSelect = true,
                GridLines = true,
                HideSelection = false,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
            };
            return list;
        }

        private static TabPage CreatePage(string text, Control content)
        {
            var page = new TabPage(text) { UseVisualStyleBackColor = true, Padding = new Padding(4) };
            page.Controls.Add(content);
            return page;
        }

        // Text columns are left-aligned (the first leftColumns and textColumn); numbers are right-aligned.
        private void Fill(ListView list, IReadOnlyList<string> columns, IReadOnlyList<CutTimeRow> rows,
            int leftColumns, int textColumn = -1)
        {
            list.BeginUpdate();
            list.Columns.Clear();
            list.Items.Clear();
            for (var i = 0; i < columns.Count; i++)
            {
                var left = i < leftColumns || i == textColumn;
                list.Columns.Add(columns[i], -2, left ? HorizontalAlignment.Left : HorizontalAlignment.Right);
            }
            foreach (var row in rows)
            {
                var item = new ListViewItem(row.Cells[0]);
                for (var i = 1; i < row.Cells.Count; i++)
                    item.SubItems.Add(row.Cells[i]);
                if (row.IsTotal)
                    item.Font = boldFont ??= new Font(list.Font, FontStyle.Bold);
                list.Items.Add(item);
            }

            // Wide enough for both the header and the widest cell.
            list.AutoResizeColumns(ColumnHeaderAutoResizeStyle.ColumnContent);
            var content = new int[list.Columns.Count];
            for (var i = 0; i < content.Length; i++)
                content[i] = list.Columns[i].Width;
            list.AutoResizeColumns(ColumnHeaderAutoResizeStyle.HeaderSize);
            for (var i = 0; i < content.Length; i++)
                list.Columns[i].Width = System.Math.Max(content[i], list.Columns[i].Width) + LogicalToDeviceUnits(8);
            list.EndUpdate();
        }

        private (IReadOnlyList<string> Columns, IReadOnlyList<CutTimeRow> Rows)? SelectedTable()
        {
            if (report == null)
                return null;
            return tabs.SelectedIndex switch
            {
                1 => (CutTimeReport.BreakdownColumns, report.BreakdownRows),
                2 => (CutTimeReport.PlateColumns, report.PlateRows),
                3 => (CutTimeReport.PartColumns, report.PartRows),
                _ => null,
            };
        }

        private void CopySelectedTable()
        {
            if (SelectedTable() is not { } table)
                return;
            Clipboard.SetText(CutTimeReport.ToTabSeparated(table.Columns, table.Rows));
        }
    }
}
