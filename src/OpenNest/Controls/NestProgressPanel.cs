using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenNest.Desktop;

namespace OpenNest.Controls
{
    /// <summary>
    /// The nest window's workflow checklist under the Drawings and Plates tabs: nest all parts,
    /// plan cut paths, post files and the To Be Cut and Has Been Cut statuses, each with a bar and
    /// its percentage (<see cref="NestWorkflow"/>). Refreshes are coalesced to one per message
    /// loop pass, so a fill that adds parts one by one recomputes once. Clicking a status row
    /// raises <see cref="StatusStepClicked"/>.
    /// </summary>
    internal sealed class NestProgressPanel : Control
    {
        private const int HeaderHeight = 24;
        private const int RowHeight = 28;
        private const int SidePadding = 10;
        private const int IconSize = 14;

        private static readonly Color CompleteColor = Color.FromArgb(46, 160, 67);
        private static readonly Color AttentionColor = Color.FromArgb(200, 40, 40);
        private static readonly Color ProgressColor = Color.FromArgb(0, 120, 215);
        private static readonly Color TrackColor = Color.FromArgb(225, 225, 225);
        private static readonly Color PendingColor = Color.FromArgb(170, 170, 170);

        private readonly Font headerFont;
        private readonly Font percentFont;
        private readonly ToolTip toolTip = new() { InitialDelay = 400, ReshowDelay = 100 };
        private IReadOnlyList<NestWorkflowStep> steps = [];
        private Func<Nest> source;
        private bool refreshPending;
        private int hoverRow = -1;

        public NestProgressPanel()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = SystemColors.Window;
            Dock = DockStyle.Bottom;
            Height = HeaderHeight + 5 * RowHeight + 6;
            headerFont = new Font(Font.FontFamily, 9, FontStyle.Bold);
            percentFont = new Font(Font.FontFamily, 8.25f);
        }

        /// <summary>Raised when the user clicks the To Be Cut or Has Been Cut row.</summary>
        public event EventHandler StatusStepClicked;

        /// <summary>The steps shown, for tests.</summary>
        internal IReadOnlyList<NestWorkflowStep> Steps => steps;

        /// <summary>The nest to follow; read on every refresh, so an undo's swapped-in nest is seen.</summary>
        public void Bind(Func<Nest> nest)
        {
            source = nest;
            RefreshNow();
        }

        /// <summary>Recomputes once the current message is handled.</summary>
        public void RequestRefresh()
        {
            if (refreshPending || IsDisposed)
                return;
            if (!IsHandleCreated)
            {
                RefreshNow();
                return;
            }
            refreshPending = true;
            BeginInvoke(RefreshNow);
        }

        /// <summary>Recomputes and repaints at once.</summary>
        public void RefreshNow()
        {
            refreshPending = false;
            if (IsDisposed)
                return;
            var nest = source?.Invoke();
            steps = nest == null ? [] : NestWorkflow.Of(nest);
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            using (var border = new Pen(Color.FromArgb(210, 210, 210)))
                g.DrawLine(border, 0, 0, Width, 0);
            TextRenderer.DrawText(g, "Progress", headerFont, new Rectangle(SidePadding, 4, Width - 2 * SidePadding, HeaderHeight - 4),
                SystemColors.ControlText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter);

            for (var i = 0; i < steps.Count; i++)
                DrawStep(g, steps[i], RowBounds(i), i == hoverRow && IsStatusRow(i));
        }

        private void DrawStep(Graphics g, NestWorkflowStep step, Rectangle row, bool hover)
        {
            var accent = step.NeedsAttention ? AttentionColor
                : step.IsComplete ? CompleteColor
                : step.Done > 0 ? ProgressColor
                : PendingColor;

            var icon = new Rectangle(SidePadding, row.Top + (row.Height - IconSize) / 2 - 2, IconSize, IconSize);
            DrawIcon(g, icon, step, accent);

            var percentText = step.Total > 0 ? $"{step.Percent}%" : "—";
            var percentSize = TextRenderer.MeasureText(g, "100%", percentFont);
            var percentBounds = new Rectangle(row.Right - SidePadding - percentSize.Width, row.Top, percentSize.Width, row.Height - 8);
            TextRenderer.DrawText(g, percentText, percentFont, percentBounds,
                step.Total > 0 ? accent : PendingColor, TextFormatFlags.Right | TextFormatFlags.VerticalCenter);

            var textLeft = icon.Right + 8;
            var titleBounds = new Rectangle(textLeft, row.Top, percentBounds.Left - textLeft - 4, row.Height - 8);
            var titleFont = hover ? new Font(Font, FontStyle.Underline) : Font;
            try
            {
                TextRenderer.DrawText(g, step.Title, titleFont, titleBounds,
                    step.IsComplete ? SystemColors.GrayText : SystemColors.ControlText,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            }
            finally
            {
                if (!ReferenceEquals(titleFont, Font))
                    titleFont.Dispose();
            }

            var track = new Rectangle(textLeft, row.Bottom - 7, row.Right - SidePadding - textLeft, 4);
            using (var trackBrush = new SolidBrush(TrackColor))
                g.FillRectangle(trackBrush, track);
            var filled = (int)System.Math.Round(track.Width * step.Percent / 100.0);
            if (filled > 0)
            {
                using var fillBrush = new SolidBrush(accent);
                g.FillRectangle(fillBrush, track.Left, track.Top, filled, track.Height);
            }
        }

        private static void DrawIcon(Graphics g, Rectangle icon, NestWorkflowStep step, Color accent)
        {
            if (step.IsComplete && !step.NeedsAttention)
            {
                using var fill = new SolidBrush(accent);
                g.FillEllipse(fill, icon);
                using var tick = new Pen(Color.White, 2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
                g.DrawLines(tick,
                [
                    new PointF(icon.Left + icon.Width * 0.27f, icon.Top + icon.Height * 0.52f),
                    new PointF(icon.Left + icon.Width * 0.44f, icon.Top + icon.Height * 0.70f),
                    new PointF(icon.Left + icon.Width * 0.74f, icon.Top + icon.Height * 0.33f),
                ]);
                return;
            }

            using var ring = new Pen(accent, 1.6f);
            g.DrawEllipse(ring, icon.Left + 0.8f, icon.Top + 0.8f, icon.Width - 1.6f, icon.Height - 1.6f);
            if (step.NeedsAttention)
            {
                using var mark = new SolidBrush(accent);
                g.FillRectangle(mark, icon.Left + icon.Width / 2f - 1, icon.Top + 3, 2, icon.Height - 8);
                g.FillRectangle(mark, icon.Left + icon.Width / 2f - 1, icon.Bottom - 4, 2, 2);
            }
            else if (step.Done > 0)
            {
                // Partly done: a half-filled disc.
                using var fill = new SolidBrush(accent);
                g.FillPie(fill, icon.Left + 3, icon.Top + 3, icon.Width - 6, icon.Height - 6, -90, 360f * step.Percent / 100f);
            }
        }

        private Rectangle RowBounds(int index) =>
            new(0, HeaderHeight + index * RowHeight, Width, RowHeight);

        private int RowAt(Point point)
        {
            if (point.Y < HeaderHeight)
                return -1;
            var index = (point.Y - HeaderHeight) / RowHeight;
            return index < steps.Count ? index : -1;
        }

        private bool IsStatusRow(int index) =>
            index >= 0 && index < steps.Count
            && steps[index].Kind is NestWorkflowStepKind.ToBeCut or NestWorkflowStepKind.HasBeenCut;

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var row = RowAt(e.Location);
            if (row == hoverRow)
                return;
            hoverRow = row;
            Cursor = IsStatusRow(row) ? Cursors.Hand : Cursors.Default;
            toolTip.SetToolTip(this, row >= 0 ? steps[row].ToolTip : null);
            Invalidate();
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoverRow = -1;
            Cursor = Cursors.Default;
            toolTip.SetToolTip(this, null);
            Invalidate();
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button == MouseButtons.Left && IsStatusRow(RowAt(e.Location)))
                StatusStepClicked?.Invoke(this, EventArgs.Empty);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                headerFont.Dispose();
                percentFont.Dispose();
                toolTip.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
