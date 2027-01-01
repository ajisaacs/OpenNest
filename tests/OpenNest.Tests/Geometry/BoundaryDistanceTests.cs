using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Geometry;

public class BoundaryDistanceTests
{
    private static double Distance(List<Entity> outline, double x, double y, double dirX) =>
        SlideContactGeometry.Prepare(outline).DistanceToBoundary(new Vector(x, y), dirX, 0);

    [Fact]
    public void AHalfDisc_EndsAtItsArcAndItsFlatSide()
    {
        // The right half of a circle of radius 5; its left half is not there.
        foreach (var reversed in new[] { false, true })
        {
            var arc = reversed
                ? new Arc(0, 0, 5, Angle.HalfPI, 3 * Angle.HalfPI, true)
                : new Arc(0, 0, 5, 3 * Angle.HalfPI, Angle.HalfPI, false);
            var flat = new Line(arc.EndPoint(), arc.StartPoint());
            var outline = new List<Entity> { arc, flat };

            Assert.Equal(4, Distance(outline, 1, 0, 1), 9);
            Assert.Equal(1, Distance(outline, 1, 0, -1), 9);
            Assert.Equal(double.MaxValue, Distance(outline, -1, 0, -1));
        }
    }

    [Fact]
    public void ACircle_IsMetOnBothSides()
    {
        var outline = new List<Entity> { new Circle(0, 0, 5) };

        Assert.Equal(4, Distance(outline, 1, 0, 1), 9);
        Assert.Equal(6, Distance(outline, 1, 0, -1), 9);
    }

    [Fact]
    public void JustPastALongSide_ThereIsNoBoundary()
    {
        // The ray queries run a 120 long side on by 0.0012.
        var outline = PartGeometry.GetPartEntities(
            new Part(TestHelpers.MakeRectDrawing(2, 120)));

        Assert.Equal(1, Distance(outline, 1, 0.0001, 1), 9);
        Assert.Equal(double.MaxValue, Distance(outline, 1, -0.0001, 1));
        Assert.Equal(double.MaxValue, Distance(outline, 1, -0.0001, -1));
    }
}
