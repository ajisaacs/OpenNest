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
    // The Drawing tab: the file as it was read, never changed, where the view that is the part is
    // picked. The view the dimensions measure is proposed. See docs/extract-part.md.
    public partial class CadConverterForm
    {
        private static readonly Color OutsidePartColor = Color.LightGray;

        private TabPage tabDrawing;
        private EntityView sourceView;
        private Button btnUsePart;
        private Label lblPickHint;
        private DrawingViews currentViews;
        private FileListItem viewsItem;
        private int viewsVersion;
        private DrawingView pickedView;

        /// <summary>
        /// The views found on the shown file, once the background search has finished; null
        /// before, and for a drawing with no file.
        /// </summary>
        internal DrawingViews CurrentViews => viewsItem == CurrentItem ? currentViews : null;

        /// <summary>Completes when the search started by showing the last file has finished.</summary>
        internal Task ViewsSearch { get; private set; } = Task.CompletedTask;

        /// <summary>The view Use This Part would take; null when none was found.</summary>
        internal DrawingView PickedView => pickedView;

        private void InitializeDrawingTab()
        {
            sourceView = new EntityView
            {
                Dock = DockStyle.Fill,
                IsReadOnly = true,
                Name = nameof(sourceView),
            };
            sourceView.EntityClicked += (_, clicked) => PickView(clicked);

            btnUsePart = new Button
            {
                AutoSize = true,
                Font = btnSeparate.Font,
                Margin = new Padding(0, 0, 4, 0),
                Name = nameof(btnUsePart),
                Size = new System.Drawing.Size(105, 27),
                Text = "Use This Part",
            };
            FlatButtonStyle.Confirm(btnUsePart);
            btnUsePart.Click += (_, _) => UsePart();
            lblPickHint = new Label
            {
                AutoSize = true,
                Margin = new Padding(4, 6, 0, 0),
                Name = nameof(lblPickHint),
            };

            var bar = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = detailBar.BackColor,
                Dock = DockStyle.Bottom,
                Name = "drawingBar",
                Padding = new Padding(4, 6, 4, 4),
            };
            bar.Controls.AddRange(new Control[] { btnUsePart, lblPickHint });

            tabDrawing = new TabPage("Drawing")
            {
                Name = nameof(tabDrawing),
                UseVisualStyleBackColor = true,
            };
            tabDrawing.Controls.Add(sourceView);
            tabDrawing.Controls.Add(bar);
            // The tab leaves the window for a drawing with no file, so the form would not dispose it.
            components ??= new System.ComponentModel.Container();
            components.Add(tabDrawing);
            var tips = new ToolTip(components);
            tips.SetToolTip(btnUsePart, "Put only the colored view on the Part tab");
            tips.SetToolTip(
                lblLeftOut,
                "Lines inside the part that close nothing are gray and aren't cut. To cut one, "
                    + "right-click it and choose Include.");
        }

        // Shows the item's file and looks for its views off the UI thread. A file with a part to
        // pick opens here, and any other on the Part tab.
        internal void ShowDrawing(FileListItem item)
        {
            var version = ++viewsVersion;
            var source = item?.Source;
            currentViews = null;
            viewsItem = null;
            pickedView = null;
            SetHasDrawingTab(source != null);
            LoadSource(source);
            ShowPickable(false);
            if (source == null)
            {
                ViewsSearch = Task.CompletedTask;
                return;
            }

            var tab = viewTabs.SelectedTab;
            var picked = item.PickedView;
            ViewsSearch = Task.Run(() =>
                {
                    var views = source.FindViews();
                    var view = picked ?? views.Proposed;
                    return (
                        Views: views,
                        View: view,
                        Preview: view == null ? null : BuildPickPreview(source, view),
                        Differs: view != null && source.DiffersFrom(view));
                })
                .ContinueWith(
                    t =>
                    {
                        if (version != viewsVersion || item != CurrentItem
                            || !t.IsCompletedSuccessfully)
                            return;
                        currentViews = t.Result.Views;
                        viewsItem = item;
                        pickedView = t.Result.View;
                        sourceView.PartPreview = t.Result.Preview;
                        ShowPickable(t.Result.Differs);

                        // Whoever chose a tab meanwhile, or is going through programs, stays there.
                        if (viewTabs.SelectedTab == tab && tab != tabProgram)
                            viewTabs.SelectedTab = t.Result.Differs && NeedsPick(item)
                                ? tabDrawing
                                : tabPart;
                    },
                    CancellationToken.None,
                    TaskContinuationOptions.None,
                    TaskScheduler.FromCurrentSynchronizationContext());
        }

        private static bool NeedsPick(FileListItem item) =>
            item.PickedView == null && !item.IsPartEdited;

        private void SetHasDrawingTab(bool has)
        {
            if (viewTabs.TabPages.Contains(tabDrawing) == has)
                return;

            var selected = viewTabs.SelectedTab;
            if (has)
            {
                // Without its handle the control adds the page last, wherever it is inserted.
                _ = viewTabs.Handle;
                viewTabs.TabPages.Insert(0, tabDrawing);
            }
            else
            {
                viewTabs.TabPages.Remove(tabDrawing);
            }
            viewTabs.SelectedTab = selected == null || selected == tabDrawing ? tabPart : selected;
        }

        private void LoadSource(DrawingSource source)
        {
            sourceView.ClearPenCache();
            sourceView.PartPreview = null;
            sourceView.Entities.Clear();
            sourceView.Entities.AddRange(source?.Entities ?? []);
            sourceView.Bends = source?.Bends.ToList() ?? [];
            sourceView.Texts = source?.Texts.ToList() ?? [];
            sourceView.FileDimensions = source?.FileDimensions ?? [];
            sourceView.ZoomToFit();
        }

        private void ShowPickable(bool differs)
        {
            var geometry = pickedView == null ? null : CurrentItem.Source.GeometryOf(pickedView);
            btnUsePart.Enabled = pickedView != null;
            lblPickHint.Text =
                currentViews == null ? ""
                : currentViews.Views.Count == 0
                    ? "No separate part was found. The Part tab holds the whole drawing."
                : pickedView == null ? "Click a line of the view that is the part"
                : (geometry.Symbols.Count > 0
                    ? "Hardware on its holes is gray and won't be cut. "
                    : "")
                    + geometry.OpenLines.Count switch
                    {
                        0 => "",
                        1 => "1 open line inside is gray and won't be cut. ",
                        var count => $"{count} open lines inside are gray and won't be cut. ",
                    }
                    + (differs
                        ? "Click a line of another view to pick it instead"
                        : "The whole drawing is the part.");
        }

        private void ShowLeftOut(FileListItem item) =>
            lblLeftOut.Text = item.LeftOutCount switch
            {
                0 => "",
                1 => "1 open line left out",
                var count => $"{count} open lines left out",
            };

        /// <summary>
        /// Makes the view holding <paramref name="clicked"/> the one to use. Returns false when no
        /// other view holds it.
        /// </summary>
        internal bool PickView(Entity clicked)
        {
            var views = CurrentViews;
            if (views == null || clicked == null)
                return false;
            var view = views.Views.FirstOrDefault(v => DrawingViews.Holds(v, clicked));
            if (view == null || view == pickedView)
                return false;

            pickedView = view;
            sourceView.PartPreview = BuildPickPreview(CurrentItem.Source, view);
            ShowPickable(true);
            return true;
        }

        /// <summary>
        /// Makes the picked view the part, in place of what the Part tab holds, and shows it
        /// there. Returns false without a view, or when the user keeps the edits it would lose.
        /// </summary>
        internal bool UsePart()
        {
            var item = CurrentItem;
            var view = pickedView;
            if (item?.Source == null || view == null)
                return false;
            if ((item.IsPartEdited || programEditor.IsDirty) && !ConfirmNewPart(
                    "The Part tab starts over from the drawing, so what you changed there will be "
                        + "lost. Go on?"))
                return false;

            simplifierViewer?.Close();
            CancelSeparate();
            item.Source.MakePart(item, view);
            BringToFullSize(item);
            programEditor.Clear();
            LoadItem(item);
            ReloadProgram();
            RefreshDimensionCheck();
            fileList.RefreshItems();
            viewTabs.SelectedTab = tabPart;
            return true;
        }

        internal virtual bool ConfirmNewPart(string message) =>
            MessageBox.Show(
                this, message, "CAD Converter", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning)
                    == DialogResult.OK;

        // Keeps the file as it was read before anything is done to the item made from it.
        internal static void KeepSource(FileListItem item, IReadOnlyList<BlockPart> blocks)
        {
            item.Source = new DrawingSource(item, blocks);
            // On a sheet of several views the scale may be a detail's, so it waits for the pick.
            if (item.DimensionFindings.FullSizeFactor != null && item.Source.IsOnlyAPart())
                BringToFullSize(item);
            else
                item.StartPart();
        }

        // A part drawn to a scale its dimensions agree on is made the size they state.
        private static void BringToFullSize(FileListItem item)
        {
            var check = item.DimensionFindings;
            if (check.FullSizeFactor is { } factor && PartBounds(item) is { } part)
            {
                var drawnAt = check.Scales[0].Label;
                Move(item, DrawingTransform.Scale(factor, part.Location));
                item.DrawnAt = drawnAt;
            }
            item.StartPart();
        }

        private static bool IsShown(Entity entity) =>
            entity.Layer is { IsVisible: true } && entity.IsVisible;

        private void ShowEntities(FileListItem item)
        {
            entityView1.Entities.Clear();
            entityView1.Entities.AddRange(item.Entities);
        }

        internal static PartPreview BuildPickPreview(DrawingSource source, DrawingView view)
        {
            var partColor = HoleTableForm.ColorFor(0);
            var geometry = source.GeometryOf(view);
            var notCut = geometry.Symbols.Concat(geometry.OpenLines).ToHashSet();
            var colors = new Dictionary<Guid, Color>();
            foreach (var entity in source.Entities)
                colors.TryAdd(
                    entity.Id,
                    DrawingViews.Holds(view, entity) && !notCut.Contains(entity)
                        ? partColor
                        : OutsidePartColor);

            var anchor = new Vector(view.Bounds.Center.X, view.Bounds.Top);
            var labels = new List<PartPreviewLabel> { new("Part", anchor, partColor) };
            return new PartPreview(colors, labels);
        }
    }
}
