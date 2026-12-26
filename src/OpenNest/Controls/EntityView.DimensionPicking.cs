using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Desktop.Interaction;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    // Dimensioning by clicking, as Tools > Dimension does on the plate view (DimensionPicker).
    // The mode stays on until it is turned off, so several dimensions can be added in a row.
    public partial class EntityView
    {
        private const int SnapMarkPixels = 4;
        private const int HintMarginPixels = 8;
        private static readonly Color DimensionPickColor = Color.FromArgb(255, 200, 90);

        private DimensionPicker dimensionPicker;
        private bool isDimensioning;
        private bool dimensionTargetsStale = true;
        private bool isOverDimension;

        /// <summary>The entities that can be dimensioned: those cut or etched, IDs kept.</summary>
        public Func<IEnumerable<Entity>> DimensionSource { get; set; }

        /// <summary>A dimension was placed by clicking, ready to store on the drawing.</summary>
        public event EventHandler<DrawingDimension> DimensionPlaced;

        /// <summary>
        /// A dimension was pressed; -1 when a click missed them all while dimensioning.
        /// </summary>
        public event EventHandler<int> DimensionPressed;

        /// <summary>Delete was pressed with this dimension selected.</summary>
        public event EventHandler<int> DimensionDeleteRequested;

        /// <summary>Whether clicks dimension the drawing instead of selecting entities.</summary>
        public bool IsDimensioning
        {
            get => isDimensioning;
            set
            {
                isDimensioning = value;
                dimensionTargetsStale = true;
                EndDimensionDrag();
                Picker.Reset();
                Cursor = Cursors.Cross;
                Invalidate();
            }
        }

        private DimensionPicker Picker =>
            dimensionPicker ??= new DimensionPicker(pixels => LengthGuiToWorld((float)pixels));

        /// <summary>
        /// Drops the pick in progress and rereads <see cref="DimensionSource"/> at the next
        /// pointer event. Call it when what is cut changes.
        /// </summary>
        public void RefreshDimensionTargets()
        {
            dimensionTargetsStale = true;
            Picker.Reset();
        }

        private void TrackDimension(Point location)
        {
            if (dimensionTargetsStale)
            {
                Picker.Targets =
                    DimensionTargets.FromEntities(DimensionSource?.Invoke() ?? Array.Empty<Entity>());
                dimensionTargetsStale = false;
            }
            Picker.Track(PointControlToWorld(location));
            var hover = DimensionUnder(location);
            isOverDimension = hover != null;
            if (isOverDimension)
                Picker.ClearHover();
            Cursor = hover is { } index ? DimensionCursor(index) : Cursors.Cross;
            Invalidate();
        }

        // A value covers the geometry; a dimension line yields to geometry in reach.
        private int? DimensionUnder(Point location)
        {
            if (Picker.IsPicking)
                return null;
            return HitTestDimensionLabel(location)
                ?? (Picker.HoverEntity == null ? HitTestDimension(location) : null);
        }

        private void PressDimensioning(Point location)
        {
            TrackDimension(location);
            if (DimensionUnder(location) != null)
            {
                BeginDimensionDrag(location);
                return;
            }
            if (SelectedDimensionIndex >= 0 && !Picker.IsPicking)
            {
                // The owner reloads the dimensions, which drops what was tracked.
                DimensionPressed?.Invoke(this, -1);
                TrackDimension(location);
            }
            if (Picker.Press() is { } pick)
                DimensionPlaced?.Invoke(this, pick.StoredAt(PointControlToWorld(location),
                    Picker.RadialMinimum));
            TrackDimension(location);
        }

        private void HandleDimensioningMouseMove(MouseEventArgs e)
        {
            if (IsDimensioning && draggedDimension == null)
                TrackDimension(e.Location);
        }

        /// <summary>Escape drops a pick in progress before it ends the mode.</summary>
        private bool CancelDimensionPick()
        {
            if (!IsDimensioning || !Picker.IsPicking)
                return false;
            Picker.Reset();
            Invalidate();
            return true;
        }

        private bool DeleteSelectedDimension()
        {
            if (SelectedDimensionIndex < 0 || SelectedDimensionIndex >= DimensionLayouts.Count)
                return false;
            EndDimensionDrag();
            DimensionDeleteRequested?.Invoke(this, SelectedDimensionIndex);
            return true;
        }

        private void DrawDimensionPick(Graphics g)
        {
            if (!IsDimensioning)
                return;
            using var highlight = new Pen(DimensionPickColor, 2f);
            if (Picker.First != null)
                DrawEntityShape(g, Picker.First, highlight);
            if (Picker.HoverEntity != null)
                DrawEntityShape(g, Picker.HoverEntity, highlight);
            if (Picker.HoverSnap is { } snap)
            {
                var at = PointWorldToGraph(snap.Point);
                g.DrawRectangle(highlight, at.X - SnapMarkPixels, at.Y - SnapMarkPixels,
                    SnapMarkPixels * 2, SnapMarkPixels * 2);
            }
            if (Picker.Preview is { IsValid: true } preview)
            {
                using var pen = new Pen(DimensionPickColor);
                using var brush = new SolidBrush(DimensionPickColor);
                DimensionPainter.Draw(g, preview, pen, brush, labelBackBrush);
            }
        }

        // The converter has no status bar, so the next step is written in the view's corner.
        private void DrawDimensionHint(Graphics g)
        {
            if (!IsDimensioning)
                return;
            var step = isOverDimension ? DimensionTool.PlacedHint : Picker.Hint;
            var escape = Picker.IsPicking ? "Esc to cancel" : "Esc to finish";
            var hint = $"Dimension: {step} ({escape})";
            var corner = new PointF(ViewMargins.Left + HintMarginPixels, HintMarginPixels);
            using var brush = new SolidBrush(DimensionPickColor);
            g.FillRectangle(labelBackBrush,
                new RectangleF(corner, g.MeasureString(hint, DimensionPainter.Font)));
            g.DrawString(hint, DimensionPainter.Font, brush, corner);
        }
    }
}
