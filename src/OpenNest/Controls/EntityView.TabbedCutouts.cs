using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Geometry;
using OpenNest.TabbedCutouts;

namespace OpenNest.Controls
{
    public sealed class CutoutTabDragEventArgs : EventArgs
    {
        public CutoutTabDragEventArgs(int cutout, List<double> tabCenters, bool finished)
        {
            Cutout = cutout;
            TabCenters = tabCenters;
            Finished = finished;
        }

        public int Cutout { get; }

        /// <summary>
        /// The cutout's tab centers with the dragged tab moved: distances along the hole's
        /// contour, already clamped and ascending.
        /// </summary>
        public List<double> TabCenters { get; }

        public bool Finished { get; }
    }

    public partial class EntityView
    {
        private bool isPickingTabbedCutout;
        private (int Cutout, int Tab)? draggedCutoutTab;

        /// <summary>Resolved tabbed cutouts to draw, in cutout order; invalid entries are not drawn.</summary>
        public IReadOnlyList<TabbedCutoutLayout> TabbedCutoutLayouts { get; set; } = Array.Empty<TabbedCutoutLayout>();

        public int SelectedTabbedCutoutIndex { get; set; } = -1;

        /// <summary>A line, arc or circle was clicked while picking a hole; the point is where.</summary>
        public event EventHandler<(Entity Entity, Vector Point)> TabbedCutoutPicked;
        public event EventHandler<CutoutTabDragEventArgs> CutoutTabDragged;

        public bool IsPickingTabbedCutout
        {
            get => isPickingTabbedCutout;
            set
            {
                isPickingTabbedCutout = value;
                Cursor = value ? Cursors.Hand : Cursors.Cross;
            }
        }

        private bool IsPicking =>
            IsPickingBendLine || IsPickingBreakoff || IsPickingTabbedCutout || IsDimensioning;

        /// <summary>
        /// Whether Escape has something to end here: a pick under way or a selection.
        /// </summary>
        internal bool UsesEscape => Focused && (IsPicking || selectedEntities.Count > 0);

        private bool HandleTabbedCutoutClick(MouseEventArgs e) =>
            HandlePickClick(e, IsPickingTabbedCutout, entity => entity is Line or Arc or Circle, TabbedCutoutPicked);

        // Returns the dragged tab's index, which changes when it crosses the contour's start.
        private (int Cutout, int Tab) RaiseCutoutTabDragged((int Cutout, int Tab) tab, Point location, bool finished)
        {
            var layout = TabbedCutoutLayouts.ElementAtOrDefault(tab.Cutout);
            if (layout is not { IsValid: true } || tab.Tab >= layout.TabCenters.Count)
                return tab;
            var center = layout.ClampTabCenter(tab.Tab, layout.DistanceOf(PointControlToWorld(location)));
            var (centers, index) = layout.MoveTab(tab.Tab, center);
            CutoutTabDragged?.Invoke(this, new CutoutTabDragEventArgs(tab.Cutout, centers, finished));
            return (tab.Cutout, index);
        }

        private (int, int)? HitTestCutoutTab(Point location) =>
            HitTestTabHandle(location, TabbedCutoutLayouts.Count, c => TabbedCutoutLayouts[c] is { IsValid: true } layout
                ? layout.TabCenters.Select(layout.PointAt)
                : Enumerable.Empty<Vector>());

        private void DrawTabbedCutouts(Graphics g)
        {
            if (TabbedCutoutLayouts.Count == 0)
                return;

            using var pens = new FeaturePens();

            for (var c = 0; c < TabbedCutoutLayouts.Count; c++)
            {
                var layout = TabbedCutoutLayouts[c];
                if (layout is not { IsValid: true })
                    continue;
                var selected = c == SelectedTabbedCutoutIndex;

                DrawScrapAndCuts(g, pens, selected, layout.Loop, layout.Pieces);
                DrawPaths(g, pens.Tab, layout.Tabs);

                foreach (var center in layout.TabCenters)
                    DrawTabHandle(g, pens.Handle, pens.HandleOutline, layout.PointAt(center), selected);

                // Each piece is pierced in the slug, at its start.
                foreach (var (entry, slugDirection) in layout.Entries)
                    DrawEntryMark(g, pens.Lead, entry, slugDirection);
            }
        }
    }
}
