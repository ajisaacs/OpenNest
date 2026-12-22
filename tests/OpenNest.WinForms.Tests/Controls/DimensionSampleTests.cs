using System.Drawing;
using OpenNest.Controls;
using OpenNest.Desktop.Rendering;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// Tools &gt; Options' dimension text sample draws a plate dimension in the Dimension tool's
/// colour, and a larger text size draws a larger value.
/// </summary>
public class DimensionSampleTests
{
    private static int PlacedPixels(float points)
    {
        using var sample = new DimensionSample { TextPoints = points };
        using var bitmap = new Bitmap(sample.Width, sample.Height);
        sample.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
        var placed = PlateDimensionColors.Placed;
        var count = 0;
        for (var x = 0; x < bitmap.Width; x++)
        {
            for (var y = 0; y < bitmap.Height; y++)
            {
                var c = bitmap.GetPixel(x, y);
                if (System.Math.Abs(c.R - placed.R) + System.Math.Abs(c.G - placed.G)
                    + System.Math.Abs(c.B - placed.B) < 60)
                    count++;
            }
        }
        return count;
    }

    [Fact]
    public void DrawsTheDimension_AndALargerSizeDrawsALargerValue()
    {
        var small = PlacedPixels(8);
        var large = PlacedPixels(18);

        Assert.True(small > 100, $"the sample draws a blue dimension ({small} px)");
        Assert.True(large > small, $"18 pt draws more than 8 pt ({large} vs {small} px)");
    }

    [Fact]
    public void StartsAtTheDefaultSize()
    {
        using var sample = new DimensionSample();

        Assert.Equal((float)PlateDimensionText.DefaultPoints, sample.TextPoints);
    }
}
