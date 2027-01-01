using System.Collections.Generic;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Tests.TabbedCutouts;

/// <summary>
/// <see cref="NestingMaterial.WithoutOvercuts"/>: a contour that runs on past its start, with or
/// without a cut back, is cut back to it, and nothing else is touched.
/// </summary>
public class OvercutTrimTests
{
    private static Line L(double x1, double y1, double x2, double y2) =>
        new(new Vector(x1, y1), new Vector(x2, y2)) { Layer = SpecialLayers.Cut };

    private static Arc A(double radius, double from, double to, bool reversed = false) =>
        new(new Vector(5, 5), radius, from, to, reversed) { Layer = SpecialLayers.Cut };

    private static void AssertClosedLoop(List<Entity> entities, int count)
    {
        Assert.Equal(count, entities.Count);
        Assert.All(entities, entity => Assert.Same(SpecialLayers.Cut, entity.Layer));
        Assert.True(SlideContactGeometry.Prepare(entities).IsResolved);
    }

    // A 4 x 3 rectangle entered at (2, 3) and cut clockwise, ending at the given X.
    private static List<Entity> Rectangle(double endX) => new()
    {
        L(2, 3, 4, 3), L(4, 3, 4, 0), L(4, 0, 0, 0), L(0, 0, 0, 3), L(0, 3, endX, 3),
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LineRunningOnIsCutBackToTheStart(bool comesBack)
    {
        var entities = Rectangle(2.03);
        if (comesBack)
            entities.Add(L(2.03, 3, 2, 3));

        var trimmed = entities.WithoutOvercuts();

        AssertClosedLoop(trimmed, 5);
        var last = Assert.IsType<Line>(trimmed[4]);
        Assert.Equal(0, last.StartPoint.X, 9);
        Assert.Equal(2, last.EndPoint.X, 9);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ArcRunningOnIsCutBackToTheStart(bool clockwise, bool comesBack)
    {
        var sign = clockwise ? -1 : 1;
        var entities = new List<Entity>
        {
            A(0.125, 0, System.Math.PI, clockwise),
            A(0.125, System.Math.PI, sign * 0.24, clockwise),
        };
        if (comesBack)
            entities.Add(A(0.125, sign * 0.24, 0, !clockwise));

        var trimmed = entities.WithoutOvercuts();

        AssertClosedLoop(trimmed, 2);
        Assert.Equal(System.Math.PI, ((Arc)trimmed[1]).SweepAngle(), 6);
    }

    [Fact]
    public void EveryContourIsTrimmed()
    {
        var entities = Rectangle(2.03);
        entities.Add(A(0.125, 0, System.Math.PI));
        entities.Add(A(0.125, System.Math.PI, 0.24));
        entities.AddRange(Rectangle(2.03));

        AssertClosedLoop(entities.WithoutOvercuts(), 12);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(1.97)]
    public void ClosedOrShortContoursAreLeftAlone(double endX)
    {
        var entities = Rectangle(endX);
        var before = entities.ToArray();

        Assert.Same(entities, entities.WithoutOvercuts());
        Assert.Equal(before, entities);
    }

    [Fact]
    public void CutsThatOnlyMeetAreLeftAlone()
    {
        // A chevron, a U whose legs lie on no common line, and two arcs of one S.
        var entities = new List<Entity>
        {
            L(0, 0, 2, 1), L(2, 1, 0, 0.5),
            L(10, 0, 10, 2), L(10, 2, 11, 2), L(11, 2, 11, 0),
            A(1, 0, 1), new Arc(new Vector(20, 20), 1, 0, 1, true) { Layer = SpecialLayers.Cut },
        };
        var before = entities.ToArray();

        entities.WithoutOvercuts();

        Assert.Equal(before, entities);
    }
}
