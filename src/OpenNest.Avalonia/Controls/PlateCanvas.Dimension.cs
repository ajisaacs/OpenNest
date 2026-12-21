using System.Collections.Generic;
using System.Linq;
using OpenNest.Desktop.Interaction;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using SkiaSharp;

namespace OpenNest.Avalonia.Controls
{
    /// <summary>
    /// Tools &gt; Dimension: the shared <see cref="DimensionTool"/> measuring the plate's lines,
    /// circles and arcs, drawn as the CAD Converter draws dimensions. Placed dimensions are
    /// green; the one following the pointer and the picked or hovered geometry are amber.
    /// </summary>
    public sealed partial class PlateCanvas
    {
        private const int CurveSegments = 64;

        /// <summary>
        /// Tools &gt; Dimension: starts the tool. It never edits the plate, so locked edits do
        /// not stop it.
        /// </summary>
        public void StartDimension()
        {
            if (plate != null)
                tools.SetTool(new DimensionTool(this));
        }

        /// <summary>
        /// Ctrl+Z inside Tools &gt; Dimension: removes the last placed dimension.
        /// </summary>
        /// <returns>
        /// Whether one was removed; when not, Ctrl+Z undoes the nest's last step.
        /// </returns>
        public bool TryUndoToolStep() => tools.Current is DimensionTool tool && tool.TryUndoStep();

        // Copied out of the tool, since the scene is read on the render thread.
        private static void BuildDimensionOverlays(Scene scene, DimensionTool tool)
        {
            scene.Dimensions = tool.Placed.ToList();
            scene.DimensionPreview = tool.Preview is { IsValid: true } preview ? preview : null;
            AddDimensionHighlight(scene, tool.First);
            AddDimensionHighlight(scene, tool.HoverEntity);
            scene.DimensionSnap = tool.HoverSnap?.Point;
        }

        private static void AddDimensionHighlight(Scene scene, Entity entity)
        {
            IReadOnlyList<Vector> points = entity switch
            {
                Line line => new[] { line.StartPoint, line.EndPoint },
                Circle circle => circle.ToPoints(CurveSegments),
                Arc arc => arc.ToPoints(CurveSegments),
                _ => null,
            };
            if (points != null)
                scene.DimensionHighlights.Add(points);
        }

        private sealed partial class Scene
        {
            public IReadOnlyList<DimensionLayout> Dimensions;
            public DimensionLayout DimensionPreview;
            public readonly List<IReadOnlyList<Vector>> DimensionHighlights = new();
            public Vector? DimensionSnap;
        }

        /// <summary>The CAD Converter's dimension look, in screen pixels.</summary>
        private sealed partial class PlatePainter
        {
            private const float DimensionGap = 6;
            private const float DimensionOvershoot = 5;
            private const float ArrowLength = 9;
            private const float ArrowHalfWidth = 3;
            private const float CenterMark = 4;
            private const float SnapMark = 4;
            // The WinForms 9 pt label.
            private const float DimensionTextSize = 12;
            private static readonly SKColor PlacedDimension = new(120, 220, 160);
            private static readonly SKColor PreviewDimension = new(255, 200, 90);
            // The CAD Converter's dark label box, which keeps the light value readable on the
            // white sheet as on the view's background.
            private static readonly SKColor DimensionLabelBack = new(33, 40, 48);

            private void DrawDimensions()
            {
                using var highlight = Stroke(PreviewDimension, 2);
                foreach (var points in scene.DimensionHighlights)
                    DrawPolyline(points, highlight);
                if (scene.DimensionSnap is { } snap)
                {
                    var at = Screen(snap);
                    canvas.DrawRect(SKRect.Create(at.X - SnapMark, at.Y - SnapMark,
                        2 * SnapMark, 2 * SnapMark), highlight);
                }
                foreach (var layout in scene.Dimensions ?? Enumerable.Empty<DimensionLayout>())
                    DrawDimension(layout, PlacedDimension);
                if (scene.DimensionPreview is { } preview)
                    DrawDimension(preview, PreviewDimension);
            }

            private void DrawPolyline(IReadOnlyList<Vector> points, SKPaint pen)
            {
                using var path = new SKPath();
                path.MoveTo(Screen(points[0]));
                foreach (var point in points.Skip(1))
                    path.LineTo(Screen(point));
                canvas.DrawPath(path, pen);
            }

            private void DrawDimension(DimensionLayout layout, SKColor color)
            {
                if (!layout.IsValid)
                    return;
                using var pen = Stroke(color);
                using var brush = Fill(color);
                using var text = new SKPaint
                {
                    Color = color,
                    IsAntialias = true,
                    TextSize = DimensionTextSize,
                };
                if (layout.IsRadial)
                    DrawRadialDimension(layout, pen, brush, text);
                else
                    DrawAlignedDimension(layout, pen, brush, text);
            }

            // Extension lines from the measured points, the dimension line with an arrow at each
            // end, and the value along the line, turned so it never reads upside down.
            private void DrawAlignedDimension(DimensionLayout layout, SKPaint pen, SKPaint brush,
                SKPaint text)
            {
                var from = Screen(layout.LineStart);
                var to = Screen(layout.LineEnd);
                if (Unit(to - from) is not { } along)
                    return;
                DrawExtensionLine(Screen(layout.ExtensionStart), from, pen);
                DrawExtensionLine(Screen(layout.ExtensionEnd), to, pen);
                canvas.DrawLine(from, to, pen);
                DrawArrow(from, along, brush);
                DrawArrow(to, new SKPoint(-along.X, -along.Y), brush);

                var degrees = System.Math.Atan2(along.Y, along.X) * 180 / System.Math.PI;
                if (degrees > 90)
                    degrees -= 180;
                else if (degrees <= -90)
                    degrees += 180;
                var mid = Screen(layout.MidPoint);
                canvas.Save();
                canvas.Translate(mid.X, mid.Y);
                canvas.RotateDegrees((float)degrees);
                DrawDimensionLabel(layout.DisplayText, SKPoint.Empty, text);
                canvas.Restore();
            }

            // A leader from the center (radius) or the far side (diameter) out to the label, with
            // arrows on the curve, and the label past the leader's end away from the center.
            private void DrawRadialDimension(DimensionLayout layout, SKPaint pen, SKPaint brush,
                SKPaint text)
            {
                var label = Screen(layout.LineEnd);
                var center = Screen(layout.Center);
                canvas.DrawLine(Screen(layout.LineStart), label, pen);
                var arrow = Screen(layout.ArrowPoint);
                if (layout.Kind == DimensionKind.Diameter)
                {
                    DrawArrowToward(arrow, center, brush);
                    DrawArrowToward(Screen(layout.FarArrowPoint), center, brush);
                }
                else
                {
                    var outside = layout.LineEnd.DistanceTo(layout.Center) >= layout.Radius;
                    DrawArrowToward(arrow, outside ? label : center, brush);
                    canvas.DrawLine(center.X - CenterMark, center.Y, center.X + CenterMark,
                        center.Y, pen);
                    canvas.DrawLine(center.X, center.Y - CenterMark, center.X,
                        center.Y + CenterMark, pen);
                }

                var outward = Unit(label - center) ?? new SKPoint(
                    (float)System.Math.Cos(layout.Angle), -(float)System.Math.Sin(layout.Angle));
                var metrics = text.FontMetrics;
                var reach = System.Math.Abs(outward.X) * text.MeasureText(layout.DisplayText) / 2
                    + System.Math.Abs(outward.Y) * (metrics.Descent - metrics.Ascent) / 2 + 2;
                DrawDimensionLabel(layout.DisplayText,
                    new SKPoint(label.X + outward.X * reach, label.Y + outward.Y * reach), text);
            }

            // The value centered on a box of the background, so lines under it do not cross it.
            private void DrawDimensionLabel(string value, SKPoint center, SKPaint text)
            {
                var metrics = text.FontMetrics;
                var width = text.MeasureText(value);
                var height = metrics.Descent - metrics.Ascent;
                var box = SKRect.Create(center.X - width / 2, center.Y - height / 2, width, height);
                using var back = Fill(DimensionLabelBack);
                canvas.DrawRect(box, back);
                canvas.DrawText(value, box.Left, box.Top - metrics.Ascent, text);
            }

            // Leaves the measured geometry a gap short and runs a little past the dimension line.
            private void DrawExtensionLine(SKPoint origin, SKPoint foot, SKPaint pen)
            {
                var offset = foot - origin;
                if (Unit(offset) is not { } direction)
                    return;
                var gap = System.Math.Min(DimensionGap, offset.Length);
                canvas.DrawLine(origin.X + direction.X * gap, origin.Y + direction.Y * gap,
                    foot.X + direction.X * DimensionOvershoot,
                    foot.Y + direction.Y * DimensionOvershoot, pen);
            }

            private void DrawArrowToward(SKPoint tip, SKPoint toward, SKPaint brush)
            {
                if (Unit(toward - tip) is { } direction)
                    DrawArrow(tip, direction, brush);
            }

            // A filled arrow with its tip at tip and its tail along direction.
            private void DrawArrow(SKPoint tip, SKPoint direction, SKPaint brush)
            {
                var back = new SKPoint(tip.X + direction.X * ArrowLength,
                    tip.Y + direction.Y * ArrowLength);
                var side = new SKPoint(-direction.Y * ArrowHalfWidth, direction.X * ArrowHalfWidth);
                using var path = new SKPath();
                path.MoveTo(tip);
                path.LineTo(back + side);
                path.LineTo(back - side);
                path.Close();
                canvas.DrawPath(path, brush);
            }

            /// <returns>The unit vector along <paramref name="v"/>; null under a pixel.</returns>
            private static SKPoint? Unit(SKPoint v)
            {
                var length = v.Length;
                return length < 1 ? null : new SKPoint(v.X / length, v.Y / length);
            }
        }
    }
}
