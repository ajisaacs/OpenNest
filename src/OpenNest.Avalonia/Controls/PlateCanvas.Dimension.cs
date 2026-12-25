using System.Collections.Generic;
using System.Linq;
using Avalonia.Input;
using OpenNest.Desktop.Interaction;
using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using SkiaSharp;

namespace OpenNest.Avalonia.Controls
{
    /// <summary>
    /// Tools &gt; Dimension: the shared <see cref="DimensionTool"/> measuring the plate's lines,
    /// circles and arcs, drawn as the CAD Converter draws dimensions. Placed dimensions are
    /// blue; the selected or hovered one, the one following the pointer and the picked or
    /// hovered geometry are orange.
    /// </summary>
    public sealed partial class PlateCanvas
    {
        private const int CurveSegments = 64;

        private static readonly Cursor MoveCursor = new(StandardCursorType.SizeAll);

        /// <summary>
        /// Tools &gt; Dimension: starts the tool. It never edits the plate, so locked edits do
        /// not stop it.
        /// </summary>
        public void StartDimension()
        {
            if (plate != null)
                tools.SetTool(new DimensionTool(this) { MeasureLabel = MeasureDimensionLabel });
        }

        /// <summary>
        /// Ctrl+Z inside Tools &gt; Dimension: removes the last placed dimension.
        /// </summary>
        /// <returns>
        /// Whether one was removed; when not, Ctrl+Z undoes the nest's last step.
        /// </returns>
        public bool TryUndoToolStep() => tools.Current is DimensionTool tool && tool.TryUndoStep();

        /// <summary>
        /// Delete inside Tools &gt; Dimension removes the selected dimension, never parts.
        /// </summary>
        private void DeleteInTool()
        {
            if (tools.Current is DimensionTool tool)
                tool.DeleteSelected();
            else
                Edits.Delete();
        }

        // The pointer shows when it is on a placed dimension that can be dragged.
        private void UpdateDimensionCursor()
        {
            var moves = tools.Current is DimensionTool tool
                && (tool.IsDragging || tool.HoverPlaced != null);
            if (moves)
                Cursor = MoveCursor;
            else if (ReferenceEquals(Cursor, MoveCursor))
                Cursor = null;
        }

        private static SKPaint DimensionText(SKColor color) => new()
        {
            Color = color,
            IsAntialias = true,
            TextSize = PlateDimensionText.Pixels(PlateDimensionText.Points),
        };

        private static (double Width, double Height) DimensionLabelSize(SKPaint text, string value)
        {
            var metrics = text.FontMetrics;
            return (text.MeasureText(value), metrics.Descent - metrics.Ascent);
        }

        private static (double Width, double Height) MeasureDimensionLabel(string value)
        {
            using var text = DimensionText(SKColors.Black);
            return DimensionLabelSize(text, value);
        }

        // Copied out of the tool, since the scene is read on the render thread.
        private static void BuildDimensionOverlays(Scene scene, DimensionTool tool)
        {
            scene.Dimensions = tool.Placed
                .Select((layout, i) => (layout, tool.IsHighlighted(i))).ToList();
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
            public IReadOnlyList<(DimensionLayout Layout, bool Highlighted)> Dimensions = [];
            public DimensionLayout DimensionPreview;
            public readonly List<IReadOnlyList<Vector>> DimensionHighlights = new();
            public Vector? DimensionSnap;
        }

        /// <summary>The CAD Converter's dimension look, in screen pixels.</summary>
        private sealed partial class PlatePainter
        {
            private const float ArrowLength = 9;
            private const float ArrowHalfWidth = 3;
            private const float CenterMark = 4;
            private const float SnapMark = 4;
            private static readonly SKColor PlacedDimension = ToSk(PlateDimensionColors.Placed);
            private static readonly SKColor PreviewDimension = ToSk(PlateDimensionColors.Preview);
            // A white box outlined in the dimension's color keeps the value readable on the
            // light sheet as on the gray background.
            private static readonly SKColor DimensionLabelBack =
                ToSk(PlateDimensionColors.LabelBack);

            private static SKColor ToSk(System.Drawing.Color color) =>
                new(color.R, color.G, color.B, color.A);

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
                foreach (var (layout, highlighted) in scene.Dimensions)
                    DrawDimension(layout, highlighted ? PreviewDimension : PlacedDimension);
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
                using var text = DimensionText(color);
                if (layout.IsRadial)
                    DrawRadialDimension(layout, pen, brush, text);
                else
                    DrawAlignedDimension(layout, pen, brush, text);
            }

            // Extension lines from the measured points, the dimension line with an arrow at each
            // end (outside, pointing in, when the value is outside) and the value along the line,
            // turned so it never reads upside down (a vertical value reads bottom to top, as in WinForms).
            private void DrawAlignedDimension(DimensionLayout layout, SKPaint pen, SKPaint brush,
                SKPaint text)
            {
                var from = Screen(layout.LineStart);
                var to = Screen(layout.LineEnd);
                if (Unit(to - from) == null)
                    return;
                var (width, _) = DimensionLabelSize(text, layout.DisplayText);
                var drawing = DimensionGeometry.Linear(layout, point => ToScreen(Screen(point)),
                    width);
                DrawExtensionLine(Screen(layout.ExtensionStart), from, pen);
                DrawExtensionLine(Screen(layout.ExtensionEnd), to, pen);
                canvas.DrawLine(ToSk(drawing.LineFrom), ToSk(drawing.LineTo), pen);
                DrawArrow(from, ToSk(drawing.StartArrowTail), brush);
                DrawArrow(to, ToSk(drawing.EndArrowTail), brush);

                var degrees = DimensionGeometry.LabelDegrees(layout.Kind, ToScreen(from),
                    ToScreen(to));
                var center = ToSk(drawing.LabelCenter);
                canvas.Save();
                canvas.Translate(center.X, center.Y);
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
                var (width, height) = DimensionLabelSize(text, layout.DisplayText);
                var reach = (float)DimensionGeometry.RadialLabelReach(width, height,
                    System.Math.Atan2(outward.Y, outward.X));
                DrawDimensionLabel(layout.DisplayText,
                    new SKPoint(label.X + outward.X * reach, label.Y + outward.Y * reach), text);
            }

            // The value centered on a white box outlined in its color, so lines under it do not
            // cross it.
            private void DrawDimensionLabel(string value, SKPoint center, SKPaint text)
            {
                var metrics = text.FontMetrics;
                var width = text.MeasureText(value);
                var height = metrics.Descent - metrics.Ascent;
                var box = SKRect.Create(center.X - width / 2, center.Y - height / 2, width, height);
                using var back = Fill(DimensionLabelBack);
                canvas.DrawRect(box, back);
                using var outline = Stroke(text.Color);
                canvas.DrawRect(box, outline);
                canvas.DrawText(value, box.Left, box.Top - metrics.Ascent, text);
            }

            // Leaves the measured geometry a gap short and runs a little past the dimension line;
            // none when the dimension line lies within the gap of the measured point.
            private void DrawExtensionLine(SKPoint origin, SKPoint foot, SKPaint pen)
            {
                var line = DimensionGeometry.AlignedExtensionLine(ToScreen(origin), ToScreen(foot));
                if (line is { } drawn)
                {
                    canvas.DrawLine((float)drawn.From.X, (float)drawn.From.Y, (float)drawn.To.X,
                        (float)drawn.To.Y, pen);
                }
            }

            private static ScreenPoint ToScreen(SKPoint point) => new(point.X, point.Y);

            private static SKPoint ToSk(ScreenPoint point) => new((float)point.X, (float)point.Y);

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
