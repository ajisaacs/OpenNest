using OpenNest.Engine.Jobs.Placement;
using OpenNest.Engine.Tests.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests;

/// <summary>
/// Fill Area in the pocket an L-shaped part leaves: the area tools' box (<see cref="FreeAreaFinder"/>)
/// follows the L's outline, so the fill, which reads only the box, fills the pocket and stays
/// off the L. A box from the L's bounding box covered the L, and a plate without clamps
/// certifies nothing, so copies landed on it.
/// </summary>
public class FillAreaPocketTests
{
    public static IEnumerable<object[]> Strategies() =>
        PlateFillService.BuiltInStrategies.Select(strategy => new object[] { strategy });

    [Theory]
    [MemberData(nameof(Strategies))]
    public void FillsThePocketBesideAnLShapedPart(string strategy)
    {
        // The 6 x 4 L sits in the sheet's corner with a bar above it: its notch (x 0..3,
        // y 2..4) is a pocket of 2.5 x 1.5 once the spacing is kept from the L and the bar.
        var plate = new Plate(new Size(48, 96)) { PartSpacing = 0.5 };
        var l = new Part(new Drawing("L", TestDrawingFactory.LShape()), new Vector(0, 0));
        var bar = new Part(new Drawing("Bar", TestDrawingFactory.Rectangle(10, 1)), new Vector(0, 4.5));
        plate.Parts.Add(l);
        plate.Parts.Add(bar);
        var square = new Drawing("Square", TestDrawingFactory.Rectangle(1, 1));

        var area = new FreeAreaFinder(plate).LargestBox(new Vector(1, 3), sidewaysFirst: false);
        var parts = PlateFillService.FillItem(strategy, plate, new NestItem { Drawing = square }, area,
            null, CancellationToken.None);

        Assert.Equal(2, parts.Count);
        Assert.All(parts, part =>
        {
            var box = part.BoundingBox;
            Assert.True(box.Left >= -1e-6 && box.Right <= 2.5 + 1e-6, $"x {box.Left}..{box.Right}");
            Assert.True(box.Bottom >= 2.5 - 1e-6 && box.Top <= 4 + 1e-6, $"y {box.Bottom}..{box.Top}");
        });
    }
}
