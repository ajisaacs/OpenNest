using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public sealed class DimensionDragEventArgs : EventArgs
    {
        public DimensionDragEventArgs(int dimension, double offset, double? angle = null,
            double? along = null)
        {
            Dimension = dimension;
            Offset = offset;
            Angle = angle;
            Along = along;
        }

        public int Dimension { get; }

        /// <summary>
        /// The new distance from the part's extents, or from the curve for a radius or diameter,
        /// already kept clear of the part.
        /// </summary>
        public double Offset { get; }

        /// <summary>Radius and diameter: the new leader angle; null for the other kinds.</summary>
        public double? Angle { get; }

        /// <summary>Aligned: <see cref="DrawingDimension.Along"/>; null when centered.</summary>
        public double? Along { get; }
    }

    public partial class EntityView
    {
        private const int DimensionHitPixels = 6;
        private const int DimensionMinimumPixels = 12;

        private DimensionPainter dimensionPainter;
        private int? draggedDimension;

        // A press on a dimension's value: the label's center minus the pressed point, so the label
        // keeps its place under the pointer. For an aligned dimension, the point its placement is
        // read from minus the pressed point, wherever it was pressed. Null when another kind's
        // line was pressed.
        private Vector? draggedDimensionLabelGrab;
        private Graphics measureGraphics;
        private Bitmap measureBitmap;

        /// <summary>Resolved dimensions to draw, in dimension order; invalid entries are not drawn.</summary>
        public IReadOnlyList<DimensionLayout> DimensionLayouts { get; set; } = Array.Empty<DimensionLayout>();

        public int SelectedDimensionIndex { get; set; } = -1;

        public event EventHandler<DimensionDragEventArgs> DimensionDragged;

        private DimensionPainter DimensionPainter =>
            dimensionPainter ??= new DimensionPainter(PointWorldToGraph, LengthGuiToWorld);

        private void RaiseDimensionDragged(int index, Point location)
        {
            var layout = DimensionLayouts.ElementAtOrDefault(index);
            if (layout is not { IsValid: true })
                return;
            var point = PointControlToWorld(location);
            var minimum = LengthGuiToWorld(DimensionMinimumPixels);
            if (draggedDimensionLabelGrab is { } grab)
                point = LeaderEndForLabelAt(layout, point + grab);
            if (layout.IsRadial)
            {
                var (radialOffset, angle) = layout.RadialPlacementAt(point, minimum);
                DimensionDragged?.Invoke(this, new DimensionDragEventArgs(index, radialOffset, angle));
                return;
            }
            if (layout.Measurement is { } measurement)
            {
                var (alignedOffset, along) = measurement.PlacementAt(point);
                DimensionDragged?.Invoke(this,
                    new DimensionDragEventArgs(index, alignedOffset, along: along));
                return;
            }
            var offset = layout.OffsetAt(point, minimum);
            DimensionDragged?.Invoke(this, new DimensionDragEventArgs(index, offset));
        }

        /// <summary>
        /// Selects the dimension under <paramref name="location"/> and starts dragging it, by its
        /// value or its line.
        /// </summary>
        private bool BeginDimensionDrag(Point location)
        {
            if (!GrabDimension(location))
                return false;
            DimensionPressed?.Invoke(this, draggedDimension.Value);
            return true;
        }

        private bool GrabDimension(Point location)
        {
            draggedDimensionLabelGrab = null;
            var label = HitTestDimensionLabel(location);
            draggedDimension = label ?? HitTestDimension(location);
            if (draggedDimension is not { } index)
                return false;
            if (DimensionLayouts[index].Kind == DimensionKind.Aligned)
            {
                draggedDimensionLabelGrab =
                    DimensionLayouts[index].LabelPoint - PointControlToWorld(location);
                return true;
            }
            if (label != null)
            {
                var g = MeasureGraphics();
                var box = DimensionLabelAt(g, DimensionLayouts[index]);
                var labelCenter = new PointF(
                    box.Left + box.Width / 2f, box.Top + box.Height / 2f);
                draggedDimensionLabelGrab =
                    PointGraphToWorld(labelCenter) - PointControlToWorld(location);
            }
            return true;
        }

        private void EndDimensionDrag()
        {
            draggedDimension = null;
            draggedDimensionLabelGrab = null;
        }

        // The overall dimension line runs through its label; a radial label sits past the leader's
        // end, so the leader ends that label reach short of the label's center.
        private Vector LeaderEndForLabelAt(DimensionLayout layout, Vector labelCenter)
        {
            if (!layout.IsRadial)
                return labelCenter;
            var dx = labelCenter.X - layout.Center.X;
            var dy = labelCenter.Y - layout.Center.Y;
            var distance = System.Math.Sqrt(dx * dx + dy * dy);
            if (distance <= 0)
                return labelCenter;
            var g = MeasureGraphics();
            var angle = System.Math.Atan2(dy, dx);
            var reach = LengthGuiToWorld(DimensionPainter.RadialLabelReach(g, layout, angle));
            var leader = System.Math.Max(0, distance - reach);
            return new Vector(layout.Center.X + dx / distance * leader, layout.Center.Y + dy / distance * leader);
        }

        private int? HitTestDimensionLabel(Point location)
        {
            var point = PointControlToGraph(location);
            var g = MeasureGraphics();
            for (var i = DimensionLayouts.Count - 1; i >= 0; i--)
            {
                var layout = DimensionLayouts[i];
                if (layout is not { IsValid: true })
                    continue;
                if (DimensionLabelAt(g, layout).Contains(point))
                    return i;
            }
            return null;
        }

        private int? HitTestDimension(Point location)
        {
            if (HitTestDimensionLabel(location) is { } label)
                return label;
            var point = PointControlToWorld(location);
            var tolerance = LengthGuiToWorld(DimensionHitPixels);
            for (var i = 0; i < DimensionLayouts.Count; i++)
            {
                var layout = DimensionLayouts[i];
                if (layout is not { IsValid: true })
                    continue;
                var line = new Line(layout.LineStart, layout.LineEnd);
                if (point.DistanceTo(line.ClosestPointTo(point)) <= tolerance)
                    return i;
            }
            return null;
        }

        private Cursor DimensionCursor(int index) => DimensionLayouts[index].Kind switch
        {
            DimensionKind.OverallHorizontal => Cursors.SizeNS,
            DimensionKind.OverallVertical => Cursors.SizeWE,
            _ => Cursors.SizeAll,
        };

        // Dimensions sit outside the part, so fitting the part alone would leave them off screen.
        private Box WithDimensions(Box box)
        {
            var valid = DimensionLayouts.Where(l => l is { IsValid: true }).ToList();
            if (valid.Count == 0 && FileDimensions.Count == 0)
                return box;

            var points = new List<Vector>
            {
                new(box.Left, box.Bottom),
                new(box.Right, box.Top),
            };
            foreach (var layout in valid)
            {
                points.Add(layout.LineStart);
                points.Add(layout.LineEnd);
                if (layout.OutsideLabel is { } outside)
                    points.Add(outside);
                if (layout.IsRadial)
                {
                    points.Add(layout.ArrowPoint);
                    points.Add(layout.FarArrowPoint);
                }
            }
            points.AddRange(FileDimensionExtents());
            return points.GetBoundingBox();
        }

        private void DrawDimensions(Graphics g)
        {
            if (DimensionLayouts.Count == 0)
                return;

            var color = Color.FromArgb(120, 220, 160);
            var selectedColor = Color.FromArgb(255, 200, 90);
            using var pen = new Pen(color);
            using var selectedPen = new Pen(selectedColor);
            using var brush = new SolidBrush(color);
            using var selectedBrush = new SolidBrush(selectedColor);

            for (var i = 0; i < DimensionLayouts.Count; i++)
            {
                var layout = DimensionLayouts[i];
                if (layout is not { IsValid: true })
                    continue;
                var selected = i == SelectedDimensionIndex;
                if (selected)
                    DimensionPainter.Draw(g, layout, selectedPen, selectedBrush, labelBackBrush);
                else
                    DimensionPainter.Draw(g, layout, pen, brush, labelBackBrush);
            }
        }

        /// <summary>Where a dimension's value is drawn, in graph coordinates.</summary>
        private RectangleF DimensionLabelAt(Graphics g, DimensionLayout layout) =>
            DimensionPainter.LabelBounds(g, layout);

        // Hit-testing measures labels the way painting does, without waiting for a paint.
        private Graphics MeasureGraphics()
        {
            if (measureGraphics == null || measureGraphics.DpiX != DeviceDpi)
            {
                DisposeDimensionMeasuring();
                measureBitmap = new Bitmap(1, 1);
                measureBitmap.SetResolution(DeviceDpi, DeviceDpi);
                measureGraphics = Graphics.FromImage(measureBitmap);
            }
            return measureGraphics;
        }

        private void DisposeDimensionMeasuring()
        {
            measureGraphics?.Dispose();
            measureBitmap?.Dispose();
            measureGraphics = null;
            measureBitmap = null;
        }
    }
}
