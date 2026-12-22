using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Avalonia.Controls
{
    /// <summary>
    /// Tools &gt; Options' dimension text sample: a part edge on the sheet colour with a placed
    /// plate dimension above it, at <see cref="TextPoints"/>, in the plate Dimension tool's
    /// colours (extension lines, arrows, the value on a white box outlined in blue).
    /// </summary>
    internal sealed class DimensionSample : Control
    {
        public static readonly StyledProperty<double> TextPointsProperty =
            AvaloniaProperty.Register<DimensionSample, double>(nameof(TextPoints),
                PlateDimensionText.DefaultPoints);

        private const string Value = "12.375";
        private const double SideMargin = 24;
        private const double BottomMargin = 12;
        private const double EdgeDepth = 16;
        private const double ArrowLength = 9;
        private const double ArrowHalfWidth = 3;
        private const double Gap = 6;
        private const double Overshoot = 5;

        static DimensionSample() => AffectsRender<DimensionSample>(TextPointsProperty);

        public DimensionSample()
        {
            Width = 280;
            Height = 84;
        }

        /// <summary>The value's size in points.</summary>
        public double TextPoints
        {
            get => GetValue(TextPointsProperty);
            set => SetValue(TextPointsProperty, value);
        }

        public override void Render(DrawingContext context)
        {
            var bounds = new Rect(Bounds.Size);
            context.FillRectangle(new SolidColorBrush(Color.FromRgb(245, 245, 245)), bounds);

            var left = SideMargin;
            var right = bounds.Width - SideMargin;
            var edgeY = bounds.Height - BottomMargin - EdgeDepth;
            var part = new Rect(left, edgeY, right - left, EdgeDepth);
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(214, 219, 226)),
                new Pen(new SolidColorBrush(Color.FromRgb(64, 70, 80))), part);

            var color = ToColor(PlateDimensionColors.Placed);
            var brush = new SolidColorBrush(color);
            var pen = new Pen(brush);
            var lineY = edgeY * 0.55;
            context.DrawLine(pen, new Point(left, edgeY - Gap),
                new Point(left, lineY - Overshoot));
            context.DrawLine(pen, new Point(right, edgeY - Gap),
                new Point(right, lineY - Overshoot));
            context.DrawLine(pen, new Point(left, lineY), new Point(right, lineY));
            DrawArrow(context, brush, new Point(left, lineY), 1);
            DrawArrow(context, brush, new Point(right, lineY), -1);

            var text = new FormattedText(Value, CultureInfo.InvariantCulture,
                FlowDirection.LeftToRight, Typeface.Default,
                PlateDimensionText.Pixels(PlateDimensionText.Clamp(TextPoints)), brush);
            var box = new Rect((left + right - text.Width) / 2, lineY - text.Height / 2,
                text.Width, text.Height);
            context.DrawRectangle(new SolidColorBrush(ToColor(PlateDimensionColors.LabelBack)),
                pen, box);
            context.DrawText(text, box.TopLeft);

            context.DrawRectangle(null, new Pen(new SolidColorBrush(Color.FromRgb(200, 200, 200))),
                bounds.Deflate(0.5));
        }

        // An arrow with its tip at the extension line, pointing outward.
        private static void DrawArrow(DrawingContext context, IBrush brush, Point tip, int inward)
        {
            var geometry = new StreamGeometry();
            using (var g = geometry.Open())
            {
                g.BeginFigure(tip, true);
                g.LineTo(new Point(tip.X + inward * ArrowLength, tip.Y - ArrowHalfWidth));
                g.LineTo(new Point(tip.X + inward * ArrowLength, tip.Y + ArrowHalfWidth));
                g.EndFigure(true);
            }
            context.DrawGeometry(brush, null, geometry);
        }

        private static Color ToColor(System.Drawing.Color color) =>
            Color.FromArgb(color.A, color.R, color.G, color.B);
    }
}
