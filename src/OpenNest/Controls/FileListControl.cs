// src/OpenNest/Controls/FileListControl.cs
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Desktop;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public class FileListItem
    {
        public string Name { get; set; }
        public string Customer { get; set; }
        public int Quantity { get; set; } = 1;
        public string Path { get; set; }
        public List<Entity> Entities { get; set; } = new();

        /// <summary>The cleaned entities before Simplify replaced them; Simplify always restarts from these.</summary>
        public List<Entity> OriginalEntities { get; set; }

        /// <summary>
        /// The IDs of <see cref="Entities"/> when Simplify last started or was applied, which tell
        /// what was added or removed since; null before the first time.
        /// </summary>
        public HashSet<Guid> SimplifyIds { get; set; }

        /// <summary>The source file's geometry before import cleanup, for the Original overlay; null when no file was read.</summary>
        public List<Entity> RawEntities { get; set; }

        /// <summary>What the Original overlay shows: a drawing reopened from a nest has only its pre-Simplify entities.</summary>
        public List<Entity> OverlayEntities => RawEntities ?? OriginalEntities;

        public List<Bend> Bends { get; set; } = new();
        public List<Breakoffs.Breakoff> Breakoffs { get; set; } = new();
        public List<TabbedCutouts.TabbedCutout> TabbedCutouts { get; set; } = new();
        public List<Dimensions.DrawingDimension> Dimensions { get; set; } = new();

        /// <summary>Where the part number label would be etched, in the entities' frame; null when none is set.</summary>
        public Labels.LabelBox LabelBox { get; set; }

        /// <summary>
        /// True when the part has been turned over, to be cut bottom side up; everything here is
        /// already turned over.
        /// </summary>
        public bool IsFlipped { get; set; }

        /// <summary>The side the tread is on as the part is shown (<see cref="Drawing.TreadSide"/>).</summary>
        public TreadSide TreadSide { get; set; }

        /// <summary>
        /// True when a filter hid all the bend marks it last had, so ones made later are hidden.
        /// </summary>
        public bool HidesBendEtch { get; set; }

        /// <summary>
        /// True when the user excluded all the bend marks it last had, so ones made later are too.
        /// </summary>
        public bool ExcludesBendEtch { get; set; }

        /// <summary>The drawing's cut pins, in the entities' frame; null for a file.</summary>
        public List<CNC.CuttingStrategy.ContourCutPin> CutPins { get; set; }
        public HashSet<Guid> SuppressedEntityIds { get; set; }

        /// <summary>Entities the user excluded one by one; they stay excluded whatever the filters show.</summary>
        public HashSet<Guid> ExcludedEntityIds { get; set; } = new();

        /// <summary>
        /// The lines inside a picked part that close nothing, which were excluded when it was made.
        /// </summary>
        public HashSet<Guid> LeftOutIds { get; set; } = new();

        /// <summary>
        /// How many of <see cref="LeftOutIds"/> are still excluded and not made bend lines.
        /// </summary>
        public int LeftOutCount =>
            Entities.Count(entity =>
                LeftOutIds.Contains(entity.Id)
                && ExcludedEntityIds.Contains(entity.Id)
                && !Bends.Exists(bend => bend.SourceEntity == entity));

        /// <summary>Role overrides by entity ID; entities not listed keep their layer's role.</summary>
        public Dictionary<Guid, Converters.EntityRole> EntityRoles { get; set; } = new();
        public Box Bounds { get; set; }
        public int EntityCount { get; set; }
        public List<CadText> Texts { get; set; } = new();

        /// <summary>The dimensions the source file draws, shown but never cut or stored.</summary>
        public List<FileDimension> FileDimensions { get; set; } = new();

        /// <summary>Names the source file gives to regions of its geometry; they name the parts it separates into.</summary>
        public List<LabeledRegion> Labels { get; set; } = new();

        /// <summary>
        /// The file as it was read, which this part was made from; null for a drawing opened from
        /// a nest, which does not keep its file.
        /// </summary>
        public DrawingSource Source { get; set; }

        /// <summary>The view of the file this part is; null while it is the whole file.</summary>
        public DrawingView PickedView { get; set; }

        /// <summary>How many times larger the part is than its file draws it.</summary>
        public double AppliedScale { get; set; } = 1;

        /// <summary>
        /// As <see cref="AppliedScale"/>, with changes of units, which make a part no larger.
        /// </summary>
        public double TotalFactor { get; set; } = 1;

        /// <summary>
        /// The scale the file is drawn at ("1:2") when the part was brought to full size from it
        /// without asking; null otherwise.
        /// </summary>
        public string DrawnAt { get; set; }

        /// <summary>
        /// The dimensions the source file carries, compared with its geometry at import; a file
        /// with one that differs is flagged in the list.
        /// </summary>
        public DimensionCheckResult DimensionFindings { get; set; } = DimensionCheckResult.None;

        /// <summary>
        /// Whether the user made a corner rounded or sharp since <see cref="StartPart"/>, which
        /// moves edges without changing their IDs.
        /// </summary>
        public bool HasChangedCorners { get; set; }

        private HashSet<Guid> startIds;
        private HashSet<Guid> startExcluded = new();
        private List<(Vector, Vector, BendDirection, double?, double?)> startBends;
        private double startFactor = 1;
        private TreadSide startTreadSide;

        /// <summary>Takes the part as it is now for one nobody has changed yet.</summary>
        public void StartPart()
        {
            startIds = Entities.Select(entity => entity.Id).ToHashSet();
            startExcluded = ExcludedEntityIds.ToHashSet();
            startBends = BendSettings();
            startFactor = TotalFactor;
            startTreadSide = TreadSide;
            HasChangedCorners = false;
        }

        /// <summary>
        /// Whether the user changed the part since <see cref="StartPart"/>, so making it again from
        /// the file would lose something. A part separated from another counts as changed.
        /// </summary>
        public bool IsPartEdited =>
            startIds == null
            || IsFlipped
            || HasChangedCorners
            || TreadSide != startTreadSide
            || System.Math.Abs(TotalFactor / startFactor - 1) > 1e-9
            || LabelBox != null
            || Breakoffs.Count + TabbedCutouts.Count + Dimensions.Count > 0
            || EntityRoles.Count > 0
            || !startExcluded.SetEquals(ExcludedEntityIds)
            || SuppressedEntityIds?.IsSubsetOf(startExcluded) == false
            || !startIds.SetEquals(Entities.Select(entity => entity.Id))
            || !startBends.SequenceEqual(BendSettings());

        private List<(Vector, Vector, BendDirection, double?, double?)> BendSettings() =>
            Bends
                .Select(b => (b.StartPoint, b.EndPoint, b.Direction, b.Angle, b.Radius))
                .ToList();
    }

    public class FileListControl : Control
    {
        private readonly List<FileListItem> items = new();
        private int selectedIndex = -1;
        private int hoveredIndex = -1;
        private int scrollOffset;
        private int horizontalOffset;

        // The rows' full width with their widest name, which can exceed the view's.
        private int rowsWidth;
        private const int ItemHeight = 48;
        private const int AccentBarWidth = 3;
        private const int TextLeft = AccentBarWidth + 8;

        // Room right of a row's text, for the quantity badge.
        private const int QuantityRoom = 59;

        private readonly SolidBrush selectedBrush = new SolidBrush(Color.FromArgb(230, 238, 255));
        private readonly SolidBrush hoveredBrush = new SolidBrush(Color.FromArgb(242, 245, 250));

        // A file whose dimensions disagree with its geometry: light red, a shade deeper when
        // selected so the selection still shows.
        internal static readonly Color FlaggedColor = Color.FromArgb(255, 226, 224);
        internal static readonly Color FlaggedSelectedColor = Color.FromArgb(250, 200, 198);
        private static readonly Color FlaggedTextColor = Color.FromArgb(170, 30, 30);
        private static readonly Color DetailTextColor = Color.FromArgb(130, 130, 130);
        private readonly SolidBrush flaggedBrush = new SolidBrush(FlaggedColor);
        private readonly SolidBrush flaggedSelectedBrush = new SolidBrush(FlaggedSelectedColor);
        private readonly SolidBrush accentBrush = new SolidBrush(Color.FromArgb(60, 120, 216));
        private readonly Pen separatorPen = new Pen(Color.FromArgb(230, 230, 230));
        private readonly SolidBrush emptyStateBrush = new SolidBrush(Color.FromArgb(160, 160, 160));

        private readonly VScrollBar scrollBar = new VScrollBar();
        private readonly HScrollBar horizontalScrollBar = new HScrollBar();

        public event EventHandler<int> SelectedIndexChanged;
        public event EventHandler<FileListItem> ItemRightClicked;

        public FileListControl()
        {
            SetStyle(
                ControlStyles.AllPaintingInWmPaint
                    | ControlStyles.OptimizedDoubleBuffer
                    | ControlStyles.UserPaint
                    | ControlStyles.ResizeRedraw
                    | ControlStyles.Selectable,
                true
            );

            BackColor = Color.White;
            Font = new Font("Segoe UI", 9f);

            scrollBar.Dock = DockStyle.Right;
            scrollBar.Visible = false;
            scrollBar.Scroll += (s, e) =>
            {
                scrollOffset = e.NewValue;
                Invalidate();
            };
            Controls.Add(scrollBar);

            horizontalScrollBar.Dock = DockStyle.Bottom;
            horizontalScrollBar.Visible = false;
            horizontalScrollBar.Scroll += (s, e) =>
            {
                horizontalOffset = e.NewValue;
                Invalidate();
            };
            Controls.Add(horizontalScrollBar);
        }

        public IReadOnlyList<FileListItem> Items => items;
        public int SelectedIndex => selectedIndex;

        public FileListItem SelectedItem =>
            selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null;

        private static readonly Comparer<FileListItem> ByName = Comparer<FileListItem>.Create(
            (a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        private int InsertSorted(FileListItem item)
        {
            var index = items.BinarySearch(item, ByName);
            if (index < 0)
                index = ~index;
            items.Insert(index, item);
            return index;
        }

        /// <summary>Replaces the item at <paramref name="index"/> with others, selecting the first of them.</summary>
        public void ReplaceItem(int index, IReadOnlyList<FileListItem> replacements)
        {
            items.RemoveAt(index);
            foreach (var item in replacements)
                InsertSorted(item);
            selectedIndex = replacements.Count > 0 ? items.IndexOf(replacements[0]) : System.Math.Min(index, items.Count - 1);
            UpdateScrollBar();
            EnsureVisible(selectedIndex);
            Invalidate();
            SelectedIndexChanged?.Invoke(this, selectedIndex);
        }

        public void AddItem(FileListItem item)
        {
            var index = InsertSorted(item);

            if (items.Count == 1)
            {
                selectedIndex = 0;
                SelectedIndexChanged?.Invoke(this, selectedIndex);
            }
            else if (selectedIndex >= 0 && index <= selectedIndex)
            {
                selectedIndex++;
            }
            UpdateScrollBar();
            Invalidate();
        }

        /// <summary>Shows a change to an item already in the list.</summary>
        public void RefreshItems()
        {
            UpdateScrollBar();
            Invalidate();
        }

        public void RemoveAt(int index)
        {
            items.RemoveAt(index);
            if (selectedIndex >= items.Count)
                selectedIndex = items.Count - 1;
            UpdateScrollBar();
            Invalidate();
            SelectedIndexChanged?.Invoke(this, selectedIndex);
        }

        public void Clear()
        {
            items.Clear();
            selectedIndex = -1;
            scrollOffset = 0;
            UpdateScrollBar();
            Invalidate();
        }

        public void InsertItems(int index, IEnumerable<FileListItem> newItems)
        {
            items.InsertRange(index, newItems);
            UpdateScrollBar();
            Invalidate();
        }

        private int ViewWidth => Width - (scrollBar.Visible ? scrollBar.Width : 0);

        private int ViewHeight =>
            Height - (horizontalScrollBar.Visible ? horizontalScrollBar.Height : 0);

        /// <summary>
        /// Shows the vertical bar when the rows are taller than the view and the horizontal bar
        /// when a name is too wide for it, so every name can be scrolled into view.
        /// </summary>
        private void UpdateScrollBar()
        {
            rowsWidth = MeasureRowsWidth();
            var totalHeight = items.Count * ItemHeight;

            // Each bar takes room from the other direction, so settle them together.
            var showVertical = false;
            var showHorizontal = false;
            for (var pass = 0; pass < 2; pass++)
            {
                var barHeight = showHorizontal ? horizontalScrollBar.Height : 0;
                showVertical = totalHeight > Height - barHeight;
                showHorizontal = rowsWidth > Width - (showVertical ? scrollBar.Width : 0);
            }

            scrollBar.Visible = showVertical;
            horizontalScrollBar.Visible = showHorizontal;

            if (showVertical)
            {
                scrollBar.Maximum = totalHeight;
                scrollBar.LargeChange = ViewHeight;
                scrollBar.SmallChange = ItemHeight;
            }
            else
            {
                scrollOffset = 0;
            }

            if (showHorizontal)
            {
                horizontalScrollBar.Maximum = rowsWidth;
                horizontalScrollBar.LargeChange = ViewWidth;
                horizontalScrollBar.SmallChange = ItemHeight / 3;
                horizontalOffset = System.Math.Min(horizontalOffset, rowsWidth - ViewWidth);
                horizontalScrollBar.Value = horizontalOffset;
            }
            else
            {
                horizontalOffset = 0;
            }
        }

        /// <summary>The width a row needs to show its name and details whole.</summary>
        private int MeasureRowsWidth()
        {
            if (items.Count == 0)
                return 0;

            using var nameFont = new Font(Font, FontStyle.Bold);
            using var detailFont = new Font("Segoe UI", 8f);
            var widest = items.Max(item =>
                System.Math.Max(
                    TextRenderer.MeasureText(item.Name, nameFont).Width,
                    TextRenderer.MeasureText(DetailText(item), detailFont).Width
                )
            );

            return TextLeft + widest + QuantityRoom;
        }

        /// <summary>
        /// A row's second line: the part's size and its entity count. A flagged row first says
        /// what its dimensions disagree with the geometry about, so the reason is in words too
        /// and stays in view in a narrow list. A flipped part says so next, and one whose tread
        /// side is known says that.
        /// </summary>
        internal static string DetailText(FileListItem item)
        {
            var bounds = item.Bounds;
            var detail = bounds != null
                ? $"{bounds.Width:0.#} x {bounds.Length:0.#} — {item.EntityCount} entities"
                : $"{item.EntityCount} entities";
            if (item.TreadSide != TreadSide.NotSet)
                detail = $"{TreadPlate.Label(item.TreadSide).ToLowerInvariant()} — {detail}";
            if (item.IsFlipped)
                detail = $"flipped — {detail}";
            if (DrawingScale.AppliedText(item.AppliedScale) is { } scaled)
                detail = $"{scaled} — {detail}";
            var flagged = DimensionCheckText.Flagged(item.DimensionFindings);
            return flagged == null ? detail : $"{flagged} — {detail}";
        }

        private static bool IsFlagged(FileListItem item) => item.DimensionFindings.Issues > 0;

        private void EnsureVisible(int index)
        {
            if (index < 0 || index >= items.Count)
                return;
            var itemTop = index * ItemHeight;
            var itemBottom = itemTop + ItemHeight;

            if (itemTop < scrollOffset)
                scrollOffset = itemTop;
            else if (itemBottom > scrollOffset + ViewHeight)
                scrollOffset = itemBottom - ViewHeight;

            if (scrollBar.Visible)
                scrollBar.Value = System.Math.Min(
                    scrollOffset,
                    scrollBar.Maximum - scrollBar.LargeChange + 1
                );
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            UpdateScrollBar();
        }

        public void ProcessArrowKey(Keys keyData)
        {
            if (items.Count == 0)
                return;

            var newIndex = selectedIndex;
            if (keyData == Keys.Down)
                newIndex = System.Math.Min(selectedIndex + 1, items.Count - 1);
            else if (keyData == Keys.Up)
                newIndex = System.Math.Max(selectedIndex - 1, 0);
            else
                return;

            if (newIndex != selectedIndex)
            {
                selectedIndex = newIndex;
                EnsureVisible(selectedIndex);
                Invalidate();
                SelectedIndexChanged?.Invoke(this, selectedIndex);
            }
        }

        protected override bool IsInputKey(Keys keyData)
        {
            if (keyData == Keys.Up || keyData == Keys.Down)
                return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Up || e.KeyCode == Keys.Down)
            {
                ProcessArrowKey(e.KeyCode);
                e.Handled = true;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.HighQuality;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            if (items.Count == 0)
            {
                DrawEmptyState(g);
                return;
            }

            var boldFont = new Font(Font, FontStyle.Bold);
            var smallFont = new Font("Segoe UI", 8f);
            var mutedBrush = new SolidBrush(Color.FromArgb(130, 130, 130));
            var textBrush = new SolidBrush(ForeColor);
            var contentWidth = System.Math.Max(ViewWidth, rowsWidth);
            var left = -horizontalOffset;

            for (var i = 0; i < items.Count; i++)
            {
                var y = i * ItemHeight - scrollOffset;
                if (y + ItemHeight < 0 || y > Height)
                    continue;

                var item = items[i];
                var rect = new Rectangle(left, y, contentWidth, ItemHeight);

                // Background
                var flagged = IsFlagged(item);
                if (flagged)
                    g.FillRectangle(i == selectedIndex ? flaggedSelectedBrush : flaggedBrush, rect);
                else if (i == selectedIndex)
                    g.FillRectangle(selectedBrush, rect);
                else if (i == hoveredIndex)
                    g.FillRectangle(hoveredBrush, rect);

                // Accent bar
                if (i == selectedIndex)
                    g.FillRectangle(accentBrush, left, y, AccentBarWidth, ItemHeight);

                // Name
                var textWidth = contentWidth - TextLeft - QuantityRoom;
                var nameRect = new Rectangle(left + TextLeft, y + 6, textWidth, 20);
                TextRenderer.DrawText(
                    g,
                    item.Name,
                    boldFont,
                    nameRect,
                    ForeColor,
                    TextFormatFlags.Left | TextFormatFlags.EndEllipsis
                );

                // Dimensions + entity count
                var dimRect = new Rectangle(left + TextLeft, y + 26, textWidth, 16);
                TextRenderer.DrawText(
                    g,
                    DetailText(item),
                    smallFont,
                    dimRect,
                    flagged ? FlaggedTextColor : DetailTextColor,
                    TextFormatFlags.Left
                );

                // Quantity badge
                var qtyText = $"x{item.Quantity}";
                var qtyRect = new Rectangle(left + contentWidth - 50, y + 12, 40, 24);
                TextRenderer.DrawText(
                    g,
                    qtyText,
                    Font,
                    qtyRect,
                    Color.FromArgb(100, 100, 100),
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter
                );

                // Separator
                if (i < items.Count - 1)
                    g.DrawLine(
                        separatorPen,
                        left + TextLeft,
                        y + ItemHeight - 1,
                        left + contentWidth - 8,
                        y + ItemHeight - 1
                    );
            }

            boldFont.Dispose();
            smallFont.Dispose();
            mutedBrush.Dispose();
            textBrush.Dispose();
        }

        private void DrawEmptyState(Graphics g)
        {
            var text = "Drop DXF files here\nor click Add Files...";
            var size = g.MeasureString(text, Font);
            var x = (Width - size.Width) / 2;
            var y = (Height - size.Height) / 2;
            g.DrawString(
                text,
                Font,
                emptyStateBrush,
                x,
                y,
                new StringFormat { Alignment = StringAlignment.Center }
            );
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            var index = GetIndexAt(e.Y);
            if (index < 0 || index >= items.Count)
                return;

            if (e.Button == MouseButtons.Right)
            {
                selectedIndex = index;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, selectedIndex);
                ItemRightClicked?.Invoke(this, items[index]);
                return;
            }

            if (index != selectedIndex)
            {
                selectedIndex = index;
                Invalidate();
                SelectedIndexChanged?.Invoke(this, selectedIndex);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            var index = GetIndexAt(e.Y);
            if (index != hoveredIndex)
            {
                hoveredIndex = index;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            hoveredIndex = -1;
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var maxScroll = System.Math.Max(0, items.Count * ItemHeight - ViewHeight);
            scrollOffset = System.Math.Max(0, System.Math.Min(maxScroll, scrollOffset - e.Delta));
            if (scrollBar.Visible)
                scrollBar.Value = System.Math.Min(
                    scrollOffset,
                    scrollBar.Maximum - scrollBar.LargeChange + 1
                );
            Invalidate();
        }

        private int GetIndexAt(int y) => (y + scrollOffset) / ItemHeight;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                selectedBrush.Dispose();
                hoveredBrush.Dispose();
                flaggedBrush.Dispose();
                flaggedSelectedBrush.Dispose();
                accentBrush.Dispose();
                separatorPen.Dispose();
                emptyStateBrush.Dispose();
                scrollBar.Dispose();
                horizontalScrollBar.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
