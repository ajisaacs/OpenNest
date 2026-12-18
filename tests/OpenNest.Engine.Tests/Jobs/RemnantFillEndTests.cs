using System.Threading;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement.Fillers;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>
/// A remnant fill ranks its layout untrimmed, so a 2.03 x 1 bar fills a 13 (X) by 19 (Y) sheet
/// best lying flat, 15 to a column, with an upright column in the room left. Trimmed to 63 for a
/// Vertical Remnant that left four full columns and a fifth of three flat bars, reaching
/// x = 11.40, where standing those three upright in a column reaches 10.37 and fewer flat columns
/// beside upright ones less still.
/// The fill repacks the end of a trimmed remnant fill when that spans less along the remnant
/// axis; Horizontal Remnant does the same along Y.
/// </summary>
public class RemnantFillEndTests
{
    private const double BarLength = 2.03;

    private static Plate Sheet(double lengthX, double widthY) =>
        new(new Size(widthY, lengthX))
        {
            EdgeSpacing = new Spacing(0.25, 0.25),
            PartSpacing = 0.25,
        };

    private static Drawing Bar() => new("bar", TestDrawingFactory.Rectangle(BarLength, 1));

    private static List<Part> Nest(Plate plate, PlateFillPolicy policy, Drawing drawing, int quantity)
    {
        var items = new List<NestItem> { new() { Drawing = drawing, Quantity = quantity } };
        var parts = new PlateFiller(plate, policy).Nest(items, null, CancellationToken.None);

        Assert.Equal(quantity, parts.Count);
        var requirements = new Dictionary<Drawing, (string Name, int Quantity)>(ReferenceEqualityComparer.Instance)
        {
            [drawing] = (drawing.Name, quantity),
        };
        Assert.Empty(NestLayoutCheck.Validate(new List<(Plate, List<Part>)> { (plate, parts) }, requirements));
        return parts;
    }

    [Fact]
    public void VerticalRemnantDoesNotEndOnAPartialColumnOfFlatBars()
    {
        var parts = Nest(Sheet(13, 19), PlateFillPolicy.VerticalRemnant, Bar(), 63);

        var right = parts.Max(part => part.BoundingBox.Right);
        Assert.True(right < 10.38, $"the bars reach x = {right:F2}");
    }

    [Fact]
    public void HorizontalRemnantDoesNotEndOnAPartialRowOfUprightBars()
    {
        var parts = Nest(Sheet(19, 13), PlateFillPolicy.HorizontalRemnant, Bar(), 63);

        var top = parts.Max(part => part.BoundingBox.Top);
        Assert.True(top < 10.38, $"the bars reach y = {top:F2}");
    }

    [Fact]
    public void VerticalRemnantKeepsWholeColumns()
    {
        // Four full columns of 15 flat bars: nothing repacked spans less.
        var parts = Nest(Sheet(13, 19), PlateFillPolicy.VerticalRemnant, Bar(), 60);

        Assert.Equal(0.25 + 4 * BarLength + 3 * 0.25, parts.Max(part => part.BoundingBox.Right), 4);
        Assert.All(parts, part => Assert.True(part.BoundingBox.Length.IsEqualTo(BarLength)));
    }

    [Fact]
    public void HorizontalRemnantKeepsWholeRows()
    {
        var parts = Nest(Sheet(19, 13), PlateFillPolicy.HorizontalRemnant, Bar(), 60);

        Assert.Equal(0.25 + 4 * BarLength + 3 * 0.25, parts.Max(part => part.BoundingBox.Top), 4);
        Assert.All(parts, part => Assert.True(part.BoundingBox.Width.IsEqualTo(BarLength)));
    }
}
