using OpenNest.Geometry;
using OpenNest.TabbedCutouts;

namespace OpenNest.Tests.TabbedCutouts;

/// <summary>Where new tabs go, for holes inside a 10 x 10 part.</summary>
public class DefaultTabPlacementTests
{
    private const double W = TabbedCutout.DefaultTabWidth;

    private static TabbedCutoutLayout Hole(params Entity[] hole)
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 10), new Line(10, 10, 0, 10), new Line(0, 10, 0, 0),
        };
        entities.AddRange(hole);
        var layout = TabbedCutoutBuilder.Layout(entities,
            new TabbedCutout { EdgeIds = hole.Select(e => e.Id).ToList() });
        Assert.True(layout.IsValid, layout.Error);
        return layout;
    }

    private static Entity[] Polygon(params (double X, double Y)[] points) => points
        .Select((p, i) => (Entity)new Line(p.X, p.Y, points[(i + 1) % points.Length].X, points[(i + 1) % points.Length].Y))
        .ToArray();

    private static void AssertCenters(IReadOnlyList<double> expected, IReadOnlyList<double> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
            Assert.Equal(expected[i], actual[i], 6);
    }

    [Theory]
    [InlineData(2, new[] { 5.0, 13.0 })]
    [InlineData(3, new[] { 1.0, 6.5, 11.5 })]
    [InlineData(4, new[] { 3.5, 6.5, 11.5, 14.5 })]
    public void TallRectangle_MirrorsTabsOnItsLongSides(int count, double[] expected)
    {
        var layout = Hole(Polygon((4, 2), (6, 2), (6, 8), (4, 8)));

        AssertCenters(expected, layout.DefaultTabCenters(count, W));
    }

    [Fact]
    public void WideRectangle_TabsItsTopAndBottom()
    {
        var layout = Hole(Polygon((2, 4), (8, 4), (8, 6), (2, 6)));

        AssertCenters([3, 11], layout.DefaultTabCenters(2, W));
    }

    [Fact]
    public void ASideDrawnAsTwoLines_IsOneStraightSide()
    {
        var layout = Hole(Polygon((4, 2), (6, 2), (6, 5), (6, 8), (4, 8)));

        AssertCenters([5, 13], layout.DefaultTabCenters(2, W));
    }

    [Fact]
    public void RoundedSquare_KeepsTabsOffItsCorners()
    {
        // The contour starts on a corner radius, where evenly spaced tabs would sit.
        var layout = Hole(
            new Line(4, 3, 6, 3), new Arc(6, 4, 1, 1.5 * System.Math.PI, 0), new Line(7, 4, 7, 6),
            new Arc(6, 6, 1, 0, 0.5 * System.Math.PI), new Line(6, 7, 4, 7),
            new Arc(4, 6, 1, 0.5 * System.Math.PI, System.Math.PI), new Line(3, 6, 3, 4),
            new Arc(4, 4, 1, System.Math.PI, 1.5 * System.Math.PI));

        var points = layout.DefaultTabCenters(2, W).Select(layout.PointAt).OrderBy(p => p.X).ToList();

        Assert.Equal(3, points[0].X, 6);
        Assert.Equal(7, points[1].X, 6);
        Assert.All(points, p => Assert.Equal(5, p.Y, 6));
    }

    [Fact]
    public void LopsidedHole_PutsTheTabsInLineWithItsCenterOfArea()
    {
        var layout = Hole(Polygon((3, 2), (5, 2), (5, 6), (6, 6), (6, 8), (3, 8)));
        // Centroid of the 2 x 6 rectangle (area 12) and the 1 x 2 step (area 2) beside it.
        var centroid = new Vector((12 * 4 + 2 * 5.5) / 14, (12 * 5 + 2 * 7) / 14.0);

        var points = layout.DefaultTabCenters(2, W).Select(layout.PointAt).ToList();

        var a = points[0] - centroid;
        var b = points[1] - centroid;
        Assert.Equal(0, a.X * b.Y - a.Y * b.X, 3);
        Assert.True(a.X * b.X + a.Y * b.Y < 0, "the tabs must be on opposite sides");
    }

    [Fact]
    public void PlainSquare_KeepsItsEvenSpacing()
    {
        var layout = Hole(Polygon((3, 3), (7, 3), (7, 7), (3, 7)));

        AssertCenters([2, 10], layout.DefaultTabCenters(2, W));
        AssertCenters([2, 6, 10, 14], layout.DefaultTabCenters(4, W));
    }

    [Fact]
    public void Circle_HasNoStraightSide_AndKeepsItsEvenSpacing()
    {
        var layout = Hole(new Circle(5, 5, 1));

        AssertCenters(layout.EvenTabCenters(3), layout.DefaultTabCenters(3, W));
    }
}
