using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Forms
{
    // Extracting the part from a full drawing: a sheet with a border, a title block and several
    // views. The view the dimensions measure is proposed, the user confirms or picks another,
    // and everything else is excluded, never deleted. Block inserts that could be the part are
    // not in the item: the preview shows them, and Keep Part brings in the one it keeps.
    public partial class CadConverterForm
    {
        private static readonly Color OutsidePartColor = Color.LightGray;

        private FlowLayoutPanel extractGroup;
        private Button btnExtract;
        private Button btnKeepPart;
        private Button btnCancelExtract;
        private Label lblExtractHint;
        private DrawingViews currentViews;
        private FileListItem viewsItem;
        private int viewsVersion;
        private bool hasEntitiesOutsidePart;
        private DrawingView pickedView;
        private HashSet<Entity> previewedBlocks = new();

        /// <summary>
        /// The views found on the shown item, once the background search has finished; null
        /// before.
        /// </summary>
        internal DrawingViews CurrentViews => viewsItem == CurrentItem ? currentViews : null;

        /// <summary>
        /// Completes when the views search started by the last item load or filter change has
        /// finished.
        /// </summary>
        internal Task ViewsSearch { get; private set; } = Task.CompletedTask;

        /// <summary>
        /// Whether the shown item has a proposed part and something to do about it: the item
        /// shows something outside it, or the file has block inserts not yet brought in.
        /// </summary>
        internal bool CanExtract => CurrentViews?.Proposed != null && hasEntitiesOutsidePart;

        /// <summary>Whether the extract preview is showing.</summary>
        internal bool IsExtracting => pickedView != null;

        /// <summary>The view Keep Part would keep; null outside the preview.</summary>
        internal DrawingView PickedView => pickedView;

        private void InitializeExtract()
        {
            btnExtract = ExtractButton("Extract Part", accented: true);
            btnKeepPart = ExtractButton("Keep Part", accented: true);
            btnCancelExtract = ExtractButton("Cancel", accented: false);
            btnExtract.Click += (_, _) => BeginExtract();
            btnKeepPart.Click += (_, _) => KeepPart();
            btnCancelExtract.Click += (_, _) => CancelExtract();
            entityView1.EntityClicked += (_, clicked) => PickView(clicked);

            extractGroup = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = separateGroup.Margin,
                Name = "extractGroup",
                Visible = false,
                WrapContents = false,
            };
            lblExtractHint = new Label
            {
                AutoSize = true,
                Margin = new Padding(4, 6, 0, 0),
                Text = "Click a line of another view to pick it instead",
            };
            extractGroup.Controls.AddRange(
                new Control[] { btnExtract, btnKeepPart, btnCancelExtract, lblExtractHint });
            detailBar.Controls.Add(extractGroup);
            detailBar.Controls.SetChildIndex(
                extractGroup, detailBar.Controls.GetChildIndex(separateGroup) + 1);
            SetExtractToolTips();
            ShowExtractable();
        }

        private Button ExtractButton(string text, bool accented)
        {
            var button = new Button
            {
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Font = btnSeparate.Font,
                Margin = new Padding(0, 0, 4, 0),
                Size = new System.Drawing.Size(85, 27),
                Text = text,
            };
            if (accented)
            {
                button.BackColor = Color.FromArgb(60, 120, 60);
                button.FlatAppearance.BorderColor = button.BackColor;
                button.ForeColor = Color.White;
                button.UseVisualStyleBackColor = false;
            }
            return button;
        }

        private void SetExtractToolTips()
        {
            components ??= new System.ComponentModel.Container();
            var tips = new ToolTip(components);
            tips.SetToolTip(btnExtract,
                "Show the part found on this drawing, apart from its border, title block and "
                    + "other views");
            tips.SetToolTip(btnKeepPart,
                "Exclude everything outside the colored view; click another view to pick it");
            tips.SetToolTip(btnCancelExtract, "Leave the drawing as it is");
        }

        // Finds the item's views off the UI thread, as the parts search does, and offers
        // Extract Part when a view is proposed and there is something to do about it.
        internal void RefreshExtractable(FileListItem item)
        {
            var version = ++viewsVersion;
            currentViews = null;
            viewsItem = null;
            hasEntitiesOutsidePart = false;
            EndExtractPreview();
            if (item == null)
            {
                ViewsSearch = Task.CompletedTask;
                return;
            }

            var outlines = Outlines(item);
            var points = DimensionPoints(item);
            var texts = TextPoints(item);
            var blocks = BlockOutlines(item);
            var shown = item.Entities.Where(IsShown).ToList();
            ViewsSearch = Task.Run(() => FindViews(outlines, points, texts, blocks, shown))
                .ContinueWith(
                    t =>
                    {
                        if (version != viewsVersion || item != CurrentItem
                            || !t.IsCompletedSuccessfully)
                            return;
                        currentViews = t.Result.Views;
                        hasEntitiesOutsidePart = t.Result.AnyOutside;
                        viewsItem = item;
                        ShowExtractable();
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.FromCurrentSynchronizationContext());
        }

        private static (DrawingViews Views, bool AnyOutside) FindViews(
            List<Entity> outlines,
            List<Vector> points,
            List<Vector> texts,
            List<List<Entity>> blocks,
            List<Entity> shown)
        {
            var views = DrawingViews.Find(outlines, points, texts, blocks);
            var proposed = views.Proposed;
            // Block inserts are not in the item yet: Keep Part brings in or drops each one.
            var anyOutside = proposed != null
                && (blocks.Count > 0
                    || shown.Any(entity => !DrawingViews.Holds(proposed, entity)));
            return (views, anyOutside);
        }

        // The model-space points the file's own dimensions measure from.
        private static List<Vector> DimensionPoints(FileListItem item) =>
            item.DimensionFindings?.Findings
                .SelectMany(finding => finding.Dimension.ModelPoints)
                .ToList() ?? new List<Vector>();

        // Where the file's texts sit. Bend notes are the part's own, never a title block's.
        private static List<Vector> TextPoints(FileListItem item) =>
            item.Texts?
                .Where(text => !text.IsReplacedByBendNote(item.Bends))
                .Select(text => text.Position)
                .ToList() ?? new List<Vector>();

        private static IEnumerable<Entity> BlockEntities(FileListItem item) =>
            item.BlockParts.SelectMany(part => part.Entities);

        // What each block insert draws that could outline a part, one list an insert.
        private static List<List<Entity>> BlockOutlines(FileListItem item) =>
            item.BlockParts
                .Select(part => part.Entities.Where(EntityRoles.CanOutline).ToList())
                .ToList();

        // The item's own entities are all shown when it loads, whatever the file hides.
        private static void Show(Entity entity)
        {
            entity.IsVisible = true;
            entity.Layer.IsVisible = true;
        }

        private static bool IsShown(Entity entity) =>
            entity.Layer is { IsVisible: true } && entity.IsVisible;

        private void ShowExtractable()
        {
            extractGroup.Visible = IsExtracting || CanExtract;
            btnExtract.Visible = !IsExtracting;
            btnKeepPart.Visible = IsExtracting;
            btnCancelExtract.Visible = IsExtracting;
            lblExtractHint.Visible = IsExtracting;
        }

        /// <summary>
        /// Shows the proposed part in color and the rest of the drawing in gray, changing
        /// nothing in the item. Returns false when there is nothing to extract.
        /// </summary>
        internal bool BeginExtract()
        {
            if (!CanExtract || IsExtracting)
                return false;
            previewedBlocks = BlockEntities(CurrentItem).ToHashSet();
            foreach (var entity in previewedBlocks)
                Show(entity);
            entityView1.Entities.AddRange(previewedBlocks);
            ShowPicked(CurrentViews.Proposed);
            return true;
        }

        /// <summary>
        /// During the preview, makes the view holding <paramref name="clicked"/> the one to
        /// keep. Returns false when no other view holds it.
        /// </summary>
        internal bool PickView(Entity clicked)
        {
            var views = CurrentViews;
            if (!IsExtracting || views == null || clicked == null)
                return false;
            var view = views.Views.FirstOrDefault(v => DrawingViews.Holds(v, clicked));
            if (view == null || view == pickedView)
                return false;
            ShowPicked(view);
            return true;
        }

        /// <summary>
        /// Excludes every shown entity outside the picked view, as excluding them by hand does,
        /// so including them again brings them back. What a layer filter hides is left alone.
        /// A block insert drawing any of the view joins the item first; the other inserts are
        /// dropped, as import dropped them. Returns false outside the preview.
        /// </summary>
        internal bool KeepPart()
        {
            var item = CurrentItem;
            var view = pickedView;
            if (item == null || view == null)
                return false;

            var kept = BlocksDrawing(view, item);
            var hadBlocks = item.BlockParts.Count > 0;
            EndExtractPreview();
            item.BlockParts = new List<BlockPart>();
            BringIn(item, kept);

            var outside = item.Entities
                .Where(entity => IsShown(entity) && !DrawingViews.Holds(view, entity))
                .ToList();
            if (outside.Count > 0)
                OnEntityActionRequested(
                    this, new EntityActionEventArgs(EntityAction.Exclude, outside));
            else if (hadBlocks)
                OnFilterChanged(this, EventArgs.Empty);
            return true;
        }

        // What the inserts drawing any of the view draw: the view itself, or a hole in it.
        private static List<Entity> BlocksDrawing(DrawingView view, FileListItem item) =>
            item.BlockParts
                .Where(part => part.Entities.Any(entity => DrawingViews.Holds(view, entity)))
                .SelectMany(part => part.Entities)
                .ToList();

        // Shows the item's entities, with the block inserts while they are previewed.
        private void ShowEntities(FileListItem item)
        {
            entityView1.Entities.Clear();
            entityView1.Entities.AddRange(item.Entities);
            entityView1.Entities.AddRange(previewedBlocks);
        }

        // Adds block geometry to the item for good, as converting a text to geometry does.
        private void BringIn(FileListItem item, List<Entity> entities)
        {
            if (entities.Count == 0)
                return;

            item.Entities.AddRange(entities);
            item.OriginalEntities?.AddRange(entities);
            item.EntityCount = item.Entities.Count;
            item.Bounds = item.Entities.GetBoundingBox();
            ShowEntities(item);
            filterPanel.LoadItem(item.Entities, item.Bends);
            lblDimensions.Text = $"{item.Bounds.Width:0.#} x {item.Bounds.Length:0.#}";
            lblEntityCount.Text = $"{item.EntityCount} entities";
        }

        /// <summary>Leaves the preview with the item as it was.</summary>
        internal void CancelExtract() => EndExtractPreview();

        private void ShowPicked(DrawingView view)
        {
            pickedView = view;
            entityView1.PartPreview = BuildExtractPreview(CurrentItem, view);
            ShowExtractable();
        }

        private void EndExtractPreview()
        {
            if (!IsExtracting)
            {
                ShowExtractable();
                return;
            }
            pickedView = null;
            entityView1.Entities.RemoveAll(previewedBlocks.Contains);
            previewedBlocks = new HashSet<Entity>();
            ShowExtractable();
            RefreshPartPreview();
        }

        internal static PartPreview BuildExtractPreview(FileListItem item, DrawingView view)
        {
            var partColor = HoleTableForm.ColorFor(0);
            var colors = new Dictionary<Guid, Color>();
            foreach (var entity in item.Entities.Concat(BlockEntities(item)))
                colors.TryAdd(
                    entity.Id, DrawingViews.Holds(view, entity) ? partColor : OutsidePartColor);

            var anchor = new Vector(view.Bounds.Center.X, view.Bounds.Top);
            var labels = new List<PartPreviewLabel> { new("Part", anchor, partColor) };
            return new PartPreview(colors, labels);
        }
    }
}
