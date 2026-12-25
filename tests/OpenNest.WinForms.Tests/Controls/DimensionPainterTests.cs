using System.Drawing;
using OpenNest.Controls;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// The shared dimension painter draws an aligned dimension with its value turned to the
/// dimension line and never upside down.
/// </summary>
public class DimensionPainterTests
{
    // The plate view's mapping at a scale of 10: screen Y runs down.
    private static DimensionPainter Painter() =>
        new(v => new PointF((float)v.X * 10, (float)-v.Y * 10), pixels => pixels / 10.0);

    private static DimensionLayout AlignedAlong(Vector start, Vector end) =>
        DimensionBuilder.Aligned(LinearMeasure.Length(new Line(start, end)), (start + end) / 2);

    [Theory]
    [InlineData(0, 0, 10, 0, 0)]
    [InlineData(10, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 10, -90)]
    [InlineData(0, 10, 0, 0, -90)]
    [InlineData(0, 0, 10, 10, -45)]
    [InlineData(10, 10, 0, 0, -45)]
    [InlineData(0, 10, 10, 0, 45)]
    public void AlignedValueFollowsTheLineAndReadsUpright(
        double x1, double y1, double x2, double y2, double expected)
    {
        using var painter = Painter();
        var layout = AlignedAlong(new Vector(x1, y1), new Vector(x2, y2));

        Assert.True(layout.IsValid);
        Assert.Equal(expected, painter.LabelAngle(layout), 3);
    }

    [Fact]
    public void OverallVerticalStaysAQuarterTurn()
    {
        using var painter = Painter();
        var vertical = new DimensionLayout { Kind = DimensionKind.OverallVertical };
        var horizontal = new DimensionLayout { Kind = DimensionKind.OverallHorizontal };

        Assert.Equal(-90f, painter.LabelAngle(vertical));
        Assert.Equal(0f, painter.LabelAngle(horizontal));
    }

    // A 20-pixel gap is too narrow for its value: placed above, the value leaves the gap and
    // both arrows are drawn outside it.
    [Fact]
    public void AValueOutsideANarrowGapIsDrawnPastItWithTheArrowsOutside()
    {
        using var painter = Painter();
        var gap = LinearMeasure.Length(new Line(new Vector(10, 10), new Vector(10, 12)));
        var layout = DimensionBuilder.Aligned(gap, new Vector(10, 22));
        using var bitmap = new Bitmap(300, 300);
        using var g = Graphics.FromImage(bitmap);
        g.Clear(Color.Black);
        g.TranslateTransform(0, 300);
        using var pen = new Pen(Color.Lime);
        using var brush = new SolidBrush(Color.Lime);

        painter.Draw(g, layout, pen, brush, Brushes.Black);

        var box = painter.LabelBounds(g, layout);
        Assert.Equal(-220, box.Y + box.Height / 2, 2);
        // The gap spans y 180 to 200 in the bitmap: arrow bodies lie beyond both ends only.
        var lime = Color.Lime.ToArgb();
        Assert.Equal(lime, bitmap.GetPixel(102, 207).ToArgb());
        Assert.Equal(lime, bitmap.GetPixel(102, 172).ToArgb());
        Assert.NotEqual(lime, bitmap.GetPixel(102, 187).ToArgb());
        Assert.NotEqual(lime, bitmap.GetPixel(102, 193).ToArgb());
    }

    [Fact]
    public void DrawsAnAlignedDimensionAndBoundsItsTurnedValue()
    {
        using var painter = Painter();
        var layout = AlignedAlong(new Vector(0, 0), new Vector(30, 30));
        using var bitmap = new Bitmap(600, 600);
        using var g = Graphics.FromImage(bitmap);
        g.TranslateTransform(50, 550);
        using var pen = new Pen(Color.Lime);
        using var brush = new SolidBrush(Color.Lime);

        painter.Draw(g, layout, pen, brush, Brushes.Black);

        var flat = g.MeasureString(layout.DisplayText, painter.Font);
        var box = painter.LabelBounds(g, layout);
        Assert.True(box.Width > flat.Width && box.Height > flat.Height);
        var mid = new PointF(150, -150);
        Assert.Equal(mid.X, box.X + box.Width / 2, 2);
        Assert.Equal(mid.Y, box.Y + box.Height / 2, 2);
    }
}
