using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using OpenNest.Desktop;
using Size = System.Drawing.Size;

namespace OpenNest.Controls
{
    public class DrawingListBox : ListBox
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_ERASEBKGND = 0x0014;

        private readonly Size imageSize;
        private readonly Font nameFont;
        private Point lastClickLocation;
        private Drawing pressedDrawing;
        private Drawing hoveredDrawing;

        public DrawingListBox()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 85;
            HorizontalScrollbar = true;

            imageSize = new Size(ItemHeight, ItemHeight - 10);
            nameFont = new Font(Font.FontFamily, 10, FontStyle.Bold);

            var menu = new ContextMenuStrip();
            var deleteItem = new ToolStripMenuItem("Delete");
            deleteItem.Click += (s, e) =>
            {
                if (SelectedItem is Drawing drawing)
                    DeleteRequested?.Invoke(this, drawing);
            };
            var saveToLibraryItem = new ToolStripMenuItem("Save to Drawing Library...");
            saveToLibraryItem.Click += (s, e) =>
            {
                if (SelectedItem is Drawing drawing)
                    SaveToLibraryRequested?.Invoke(this, drawing);
            };
            var addToSetItem = new ToolStripMenuItem("Add Library Drawings to Set...");
            addToSetItem.Click += (s, e) => AddToSetRequested?.Invoke(this, EventArgs.Empty);
            var updateDrawingsItem = new ToolStripMenuItem("Update Drawings...") { Name = "mnuUpdateDrawings" };
            updateDrawingsItem.Click += (s, e) => UpdateDrawingsRequested?.Invoke(this, SelectedItem as Drawing);
            var saveToLibrarySeparator = new ToolStripSeparator();
            var openInConverterItem = new ToolStripMenuItem("Open in CAD Converter...");
            openInConverterItem.Click += (s, e) =>
            {
                if (SelectedItem is Drawing drawing)
                    OpenInConverterRequested?.Invoke(this, drawing);
            };
            var openInConverterSeparator = new ToolStripSeparator();
            var fixItem = new ToolStripMenuItem(OutlineGapText.FixCommand + "...") { Name = "mnuFixDrawing" };
            fixItem.Click += (s, e) =>
            {
                if (SelectedItem is Drawing drawing)
                    FixRequested?.Invoke(this, drawing);
            };
            var fixSeparator = new ToolStripSeparator();
            var printoutItem = new ToolStripMenuItem("View Part Printout...") { Name = "mnuPartPrintout" };
            printoutItem.Click += (s, e) =>
            {
                if (SelectedItem is Drawing drawing)
                    PartPrintoutRequested?.Invoke(this, drawing);
            };
            var printoutSeparator = new ToolStripSeparator();
            var removeUnusedSeparator = new ToolStripSeparator();
            var removeUnusedItem = new ToolStripMenuItem("Remove Unused Drawings...") { Name = "mnuRemoveUnusedDrawings" };
            removeUnusedItem.Click += (s, e) => RemoveUnusedRequested?.Invoke(this, EventArgs.Empty);
            menu.ShowItemToolTips = true;
            menu.Opening += (s, e) =>
            {
                // Commands on the selected drawing need one; whole-nest commands do not.
                var hasDrawing = SelectedItem != null;

                // Only hosts that handle the request offer it.
                saveToLibraryItem.Available = hasDrawing && SaveToLibraryRequested != null;
                saveToLibraryItem.Enabled = SaveToLibraryUnavailableReason == null;
                saveToLibraryItem.ToolTipText = SaveToLibraryUnavailableReason ?? "";
                updateDrawingsItem.Available = UpdateDrawingsRequested != null;
                updateDrawingsItem.Enabled = SaveToLibraryUnavailableReason == null;
                updateDrawingsItem.ToolTipText = SaveToLibraryUnavailableReason ?? "";
                addToSetItem.Available = AddToSetRequested != null;
                addToSetItem.Enabled = SaveToLibraryUnavailableReason == null;
                addToSetItem.ToolTipText = SaveToLibraryUnavailableReason ?? "";
                fixItem.Available = FixRequested != null && SelectedItem is Drawing selected
                    && OutlineGaps.Find(selected, Units).Count > 0;
                openInConverterItem.Available = hasDrawing && OpenInConverterRequested != null;
                printoutItem.Available = hasDrawing && PartPrintoutRequested != null;
                deleteItem.Available = hasDrawing;
                removeUnusedItem.Available = RemoveUnusedRequested != null;

                TidySeparators(menu);
                e.Cancel = !menu.Items.Cast<ToolStripItem>().Any(item => item.Available);
            };
            menu.Items.Add(fixItem);
            menu.Items.Add(fixSeparator);
            menu.Items.Add(saveToLibraryItem);
            menu.Items.Add(updateDrawingsItem);
            menu.Items.Add(addToSetItem);
            menu.Items.Add(saveToLibrarySeparator);
            menu.Items.Add(openInConverterItem);
            menu.Items.Add(openInConverterSeparator);
            menu.Items.Add(printoutItem);
            menu.Items.Add(printoutSeparator);
            menu.Items.Add(deleteItem);
            menu.Items.Add(removeUnusedSeparator);
            menu.Items.Add(removeUnusedItem);
            ContextMenuStrip = menu;
        }

        /// <summary>Shows only the separators that sit between two shown commands.</summary>
        private static void TidySeparators(ToolStrip menu)
        {
            ToolStripSeparator pending = null;
            var anyShown = false;

            foreach (ToolStripItem item in menu.Items)
            {
                if (item is ToolStripSeparator separator)
                {
                    separator.Available = false;
                    if (anyShown)
                        pending = separator;
                    continue;
                }

                if (!item.Available)
                    continue;

                if (pending != null)
                    pending.Available = true;
                pending = null;
                anyShown = true;
            }
        }

        public event EventHandler<Drawing> DeleteRequested;

        /// <summary>Raised when Save to Drawing Library is chosen for the selected drawing.</summary>
        public event EventHandler<Drawing> SaveToLibraryRequested;

        /// <summary>
        /// Raised when Update Drawings is chosen, with the selected drawing or null: the command
        /// lists the whole nest and starts with that drawing checked.
        /// </summary>
        public event EventHandler<Drawing> UpdateDrawingsRequested;

        /// <summary>
        /// Raised when Add Library Drawings to Set is chosen; it acts on the whole nest, not the
        /// selected drawing.
        /// </summary>
        public event EventHandler AddToSetRequested;

        /// <summary>
        /// Why the library commands (Save to Drawing Library, Update Drawings and Add Library
        /// Drawings to Set) are disabled, shown as their tooltip; null enables them.
        /// </summary>
        public string SaveToLibraryUnavailableReason { get; set; }

        /// <summary>
        /// Raised when Remove Unused Drawings is chosen; it acts on the whole nest, not the
        /// selected drawing.
        /// </summary>
        public event EventHandler RemoveUnusedRequested;

        /// <summary>Raised when Open in CAD Converter is chosen for the selected drawing.</summary>
        public event EventHandler<Drawing> OpenInConverterRequested;

        /// <summary>Raised when Fix Drawing is chosen for the selected drawing, whose outline is open.</summary>
        public event EventHandler<Drawing> FixRequested;

        /// <summary>Raised when View Part Printout is chosen for the selected drawing.</summary>
        public event EventHandler<Drawing> PartPrintoutRequested;

        /// <summary>
        /// Raised when the left button is pressed on a drawing's row.
        /// </summary>
        public event EventHandler<Drawing> DrawingPickedUp;

        /// <summary>
        /// Raised when a drawing dragged out of the list was accepted by a drop target.
        /// </summary>
        public event EventHandler<Drawing> DrawingDropped;

        public Units Units { get; set; }

        public bool HideDepletedParts { get; set; }

        public bool HideQuantity { get; set; }

        /// <summary>
        /// The plate shown beside the list; each drawing's count on it prefixes the nested
        /// quantity. Null omits the count.
        /// </summary>
        public Plate Plate { get; set; }

        private string emptyText;

        /// <summary>
        /// A note drawn in the middle of the list while it has no rows; null draws nothing.
        /// Clicking the empty list while the note shows raises <see cref="EmptyTextClicked"/>.
        /// </summary>
        public string EmptyText
        {
            get => emptyText;
            set
            {
                if (emptyText == value)
                    return;

                emptyText = value;
                Invalidate();
            }
        }

        /// <summary>Raised when the empty list is clicked while <see cref="EmptyText"/> shows.</summary>
        public event EventHandler EmptyTextClicked;

        private bool IsShowingEmptyText => Items.Count == 0 && !string.IsNullOrEmpty(emptyText);

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            if (e.Index >= Items.Count || e.Index <= -1)
                return;

            var dwg = Items[e.Index] as Drawing;

            if (dwg == null)
                return;

            var isSelected = (e.State & DrawItemState.Selected) != 0;
            var row = DrawingListRow.For(dwg, Plate, Units, HideQuantity);
            var bgBrush = row.IsHighlighted ? SystemBrushes.Info : Brushes.White;

            // Scrolled sideways, the row starts left of the client area; it still fills it.
            var bounds = Rectangle.FromLTRB(
                e.Bounds.Left,
                e.Bounds.Top,
                System.Math.Max(e.Bounds.Right, ClientSize.Width),
                e.Bounds.Bottom
            );

            e.Graphics.FillRectangle(bgBrush, bounds);

            if (isSelected)
            {
                var borderRect = new Rectangle(
                    bounds.X,
                    bounds.Y,
                    bounds.Width - 1,
                    bounds.Height - 1
                );
                using var borderPen = new Pen(SystemColors.Highlight, 2);
                e.Graphics.DrawRectangle(borderPen, borderRect);
            }

            if (row.Bar != DrawingQuantityBar.None)
            {
                var barWidth = 4;
                var barColor =
                    row.Bar == DrawingQuantityBar.Complete
                        ? Color.FromArgb(76, 175, 80)
                        : Color.FromArgb(255, 152, 0);
                using var barBrush = new SolidBrush(barColor);
                e.Graphics.FillRectangle(
                    barBrush,
                    bounds.X,
                    bounds.Y,
                    barWidth,
                    bounds.Height
                );
            }

            var pt = new PointF(bounds.X + ImageLeft, bounds.Y + 5);

            var brush = new SolidBrush(dwg.Color);
            var pen = new Pen(ColorScheme.Default.GetPartOutlineColor(dwg.Color));

            using var img = dwg.Program.GetImage(imageSize, pen, brush);

            pen.Dispose();
            brush.Dispose();

            e.Graphics.DrawImage(img, pt);

            pt.X = bounds.X + TextLeft;

            var textBrush = Brushes.Black;
            var detailBrush = Brushes.Gray;

            e.Graphics.DrawString(row.Name, nameFont, textBrush, pt);

            if (row.Quantity != null)
            {
                pt.Y += 22;
                e.Graphics.DrawString(row.Quantity, Font, detailBrush, pt);
                pt.Y += 18;
            }
            else
            {
                pt.Y += 22;
            }

            e.Graphics.DrawString(row.Size, Font, detailBrush, pt);
            pt.Y += 18;
            // The warning takes the area's line: an open outline has no area to trust.
            if (row.Warning == null)
                e.Graphics.DrawString(row.Area, Font, detailBrush, pt);
            else
                DrawWarning(e.Graphics, row.Warning, pt);

            using var separatorPen = new Pen(Color.LightGray);
            var separatorY = bounds.Bottom - 1;
            e.Graphics.DrawLine(separatorPen, bounds.X, separatorY, bounds.Right, separatorY);
        }

        private void DrawWarning(Graphics graphics, string warning, PointF location)
        {
            const int iconSize = 14;
            graphics.DrawIcon(SystemIcons.Warning,
                new Rectangle((int)location.X + 1, (int)location.Y, iconSize, iconSize));
            using var brush = new SolidBrush(WarningColor);
            graphics.DrawString(warning, Font, brush, location.X + iconSize + 4, location.Y);
        }

        // Dark amber, readable on the white and pale yellow rows.
        private static readonly Color WarningColor = Color.FromArgb(150, 84, 0);

        private readonly ToolTip warningToolTip = new();

        /// <summary>Shows a warned row's explanation while the pointer is on it.</summary>
        private void UpdateWarningTip(Point location)
        {
            var hovered = DrawingAt(location);
            if (ReferenceEquals(hovered, hoveredDrawing))
                return;

            hoveredDrawing = hovered;
            warningToolTip.SetToolTip(this,
                hovered == null ? null : OutlineGapText.Tip(OutlineGaps.Find(hovered, Units), Units));
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                warningToolTip.Dispose();
            base.Dispose(disposing);
        }

        private const int ImageLeft = 5;

        /// <summary>Where a row's text starts, right of its thumbnail.</summary>
        private int TextLeft => ImageLeft + imageSize.Width + 10;

        /// <summary>
        /// Sizes the horizontal scrollbar to the widest drawing name, so a name too long for the
        /// panel can be scrolled into view; the bar hides while every name fits.
        /// </summary>
        private void UpdateHorizontalExtent()
        {
            const int rightMargin = 10;
            var widest = 0;

            foreach (var item in Items)
            {
                if (item is Drawing drawing)
                {
                    var width = TextRenderer.MeasureText(drawing.Name, nameFont).Width;
                    widest = System.Math.Max(widest, width);
                }
            }

            var extent = widest == 0 ? 0 : TextLeft + widest + rightMargin;

            if (HorizontalExtent != extent)
                HorizontalExtent = extent;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            UpdateWarningTip(e.Location);

            Cursor = IsShowingEmptyText && EmptyTextClicked != null ? Cursors.Hand : Cursors.Default;

            var drawing = pressedDrawing;

            if (drawing == null || e.Button != MouseButtons.Left)
                return;

            if (e.Location.DistanceTo(lastClickLocation) <= 3)
                return;

            pressedDrawing = null;

            if (DoDragDrop(drawing, DragDropEffects.Copy) != DragDropEffects.None)
                DrawingDropped?.Invoke(this, drawing);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            lastClickLocation = e.Location;

            // A list box selects only on a left press; the context menu acts on the selected
            // drawing, so select the row under the pointer before the menu opens.
            if (e.Button == MouseButtons.Right && DrawingAt(e.Location) is Drawing rightPressed)
                SelectedItem = rightPressed;

            // Pick the part up on the press. Waiting for Click loses the pickup
            // whenever the mouse moves a few pixels first: the drag that starts
            // takes mouse capture and the list never raises Click.
            pressedDrawing =
                e.Button == MouseButtons.Left && e.Clicks == 1 ? DrawingAt(e.Location) : null;

            if (pressedDrawing != null)
                DrawingPickedUp?.Invoke(this, pressedDrawing);
        }

        /// <summary>Forgets a drawing pressed but not yet dragged, e.g. when the nest is swapped.</summary>
        internal void CancelPickup() => pressedDrawing = null;

        protected override void OnMouseUp(MouseEventArgs e)
        {
            pressedDrawing = null;
            base.OnMouseUp(e);

            if (e.Button == MouseButtons.Left && IsShowingEmptyText)
                EmptyTextClicked?.Invoke(this, EventArgs.Empty);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            // The note wraps to the width, so a resize must repaint all of it.
            if (IsShowingEmptyText)
                Invalidate();
        }

        private void DrawEmptyText()
        {
            using var g = CreateGraphics();
            var bounds = Rectangle.Inflate(ClientRectangle, -12, -12);

            TextRenderer.DrawText(
                g,
                emptyText,
                Font,
                bounds,
                SystemColors.GrayText,
                TextFormatFlags.HorizontalCenter
                    | TextFormatFlags.Top
                    | TextFormatFlags.WordBreak
                    | TextFormatFlags.TextBoxControl
            );
        }

        /// <summary>
        /// The drawing whose row contains <paramref name="location"/>, or null
        /// when the point is in the empty area below the last row.
        /// </summary>
        internal Drawing DrawingAt(Point location)
        {
            var index = IndexFromPoint(location);

            if (index < 0 || index >= Items.Count)
                return null;

            return GetItemRectangle(index).Contains(location) ? Items[index] as Drawing : null;
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_ERASEBKGND)
            {
                // Windows erases a resized window before WinForms hears the new size, so the
                // cached ClientSize still holds the old one; filling to it left the newly
                // exposed strip unpainted (and validated, so nothing repainted it later).
                GetClientRect(Handle, out var client);
                var clientWidth = client.Right - client.Left;
                var clientHeight = client.Bottom - client.Top;
                var itemBottom = 0;

                if (Items.Count > 0)
                {
                    var lastVisible = System.Math.Min(
                        TopIndex + (clientHeight / ItemHeight),
                        Items.Count - 1
                    );
                    itemBottom = GetItemRectangle(lastVisible).Bottom;
                }

                if (itemBottom < clientHeight)
                {
                    using var g = Graphics.FromHdc(m.WParam);
                    g.FillRectangle(
                        Brushes.White,
                        0,
                        itemBottom,
                        clientWidth,
                        clientHeight - itemBottom
                    );
                }

                m.Result = (IntPtr)1;
                return;
            }
            // Rows change (added, renamed, filtered) without telling the list, so size the
            // scrollbar to them each time it paints; it only repaints when the width changes.
            if (m.Msg == WM_PAINT)
                UpdateHorizontalExtent();

            base.WndProc(ref m);

            // An owner-drawn list paints nothing when empty, so the note goes on top afterward.
            if (m.Msg == WM_PAINT && IsShowingEmptyText)
                DrawEmptyText();
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);
    }

    public static class PointExtensions
    {
        public static double DistanceTo(this Point pt1, Point pt2)
        {
            var x = pt2.X - pt1.X;
            var y = pt2.Y - pt1.Y;

            return System.Math.Sqrt(x * x + y * y);
        }
    }
}
