using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenNest.Reporting;

namespace OpenNest.Controls
{
    /// <summary>
    /// A label sheet drawn small: click a label to start printing there. Labels before it are
    /// shown used (gray); the start is highlighted. Arrow keys move the start too.
    /// </summary>
    public class LabelSheetPicker : Control
    {
        private LabelSheetLayout layout = LabelSheetLayout.Avery5160;
        private int startRow = 1;
        private int startColumn = 1;

        public LabelSheetPicker()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            TabStop = true;
        }

        /// <summary>Raised when the start row or column changes.</summary>
        public event EventHandler StartChanged;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public LabelSheetLayout SheetLayout
        {
            get => layout;
            set
            {
                layout = value ?? LabelSheetLayout.Avery5160;
                SetStart(System.Math.Min(startRow, layout.Rows), System.Math.Min(startColumn, layout.Columns));
                Invalidate();
            }
        }

        /// <summary>The first label to print, counted from 1.</summary>
        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int StartRow => startRow;

        [Browsable(false)]
        [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int StartColumn => startColumn;

        /// <summary>Moves the start; a position off the sheet is clamped onto it.</summary>
        public void SetStart(int row, int column)
        {
            row = System.Math.Clamp(row, 1, layout.Rows);
            column = System.Math.Clamp(column, 1, layout.Columns);
            if (row == startRow && column == startColumn)
                return;
            startRow = row;
            startColumn = column;
            Invalidate();
            StartChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>The page drawn to fit, centered.</summary>
        private RectangleF Page
        {
            get
            {
                var scale = System.Math.Min((Width - 4) / layout.PageWidth, (Height - 4) / layout.PageHeight);
                var width = (float)(layout.PageWidth * scale);
                var height = (float)(layout.PageHeight * scale);
                return new RectangleF((Width - width) / 2, (Height - height) / 2, width, height);
            }
        }

        private RectangleF CellRect(int row, int column)
        {
            var page = Page;
            var scale = page.Width / layout.PageWidth;
            var cell = layout.Cell(row, column);
            return new RectangleF(page.X + (float)(cell.Left * scale), page.Y + (float)(cell.Top * scale),
                (float)(cell.Width * scale), (float)(cell.Height * scale));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            var page = Page;
            g.FillRectangle(Brushes.White, page);
            g.DrawRectangle(Pens.Gray, page.X, page.Y, page.Width, page.Height);
            var start = (startRow - 1) * layout.Columns + startColumn - 1;
            using var used = new SolidBrush(Color.FromArgb(210, 210, 210));
            using var free = new SolidBrush(Color.FromArgb(240, 246, 255));
            using var outline = new Pen(Color.FromArgb(120, 120, 120));
            using var chosen = new Pen(Color.FromArgb(0, 90, 200), 2);
            for (var row = 0; row < layout.Rows; row++)
            {
                for (var column = 0; column < layout.Columns; column++)
                {
                    var rect = CellRect(row, column);
                    var position = row * layout.Columns + column;
                    g.FillRectangle(position < start ? used : free, rect);
                    g.DrawRectangle(position == start ? chosen : outline, rect.X, rect.Y, rect.Width, rect.Height);
                }
            }
            if (Focused)
                ControlPaint.DrawFocusRectangle(g, ClientRectangle);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
            for (var row = 0; row < layout.Rows; row++)
            {
                for (var column = 0; column < layout.Columns; column++)
                {
                    if (CellRect(row, column).Contains(e.Location))
                    {
                        SetStart(row + 1, column + 1);
                        return;
                    }
                }
            }
        }

        protected override bool IsInputKey(Keys keyData) =>
            keyData is Keys.Left or Keys.Right or Keys.Up or Keys.Down || base.IsInputKey(keyData);

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            switch (e.KeyCode)
            {
                case Keys.Left: SetStart(startRow, startColumn - 1); break;
                case Keys.Right: SetStart(startRow, startColumn + 1); break;
                case Keys.Up: SetStart(startRow - 1, startColumn); break;
                case Keys.Down: SetStart(startRow + 1, startColumn); break;
                default: return;
            }
            e.Handled = true;
        }

        protected override void OnGotFocus(EventArgs e)
        {
            base.OnGotFocus(e);
            Invalidate();
        }

        protected override void OnLostFocus(EventArgs e)
        {
            base.OnLostFocus(e);
            Invalidate();
        }
    }
}
