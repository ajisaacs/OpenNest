using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// A pierce zone measures a pierce only against the boundaries that can lie inside it, so a part
/// with thousands of holes does not measure every pierce against every hole (which ran past the
/// lead check's native query limit and refused every plan of a perforated part).
/// </summary>
public class PierceZoneDistanceTests
{
    private const int Holes = 40;
    private const double Pitch = 1.0;
    private const double HoleRadius = 0.25;

    private static LeadMaterialSnapshot Perforated()
    {
        var program = LeadPathValidationTests.Rectangle(0, 0, Holes * Pitch + 1, Holes * Pitch + 1);
        for (var row = 0; row < Holes; row++)
            for (var column = 0; column < Holes; column++)
            {
                var center = new Vector(1 + column * Pitch, 1 + row * Pitch);
                program.MoveTo(center.X + HoleRadius, center.Y);
                program.ArcTo(center.X + HoleRadius, center.Y, center.X, center.Y, RotationType.CCW);
            }
        var material = LeadMaterialSnapshot.Capture(program, Vector.Zero);
        Assert.True(material.IsComplete);
        return material;
    }

    [Theory]
    [InlineData(20.0, 20.27, 0.03)] // 0.02 from a hole: inside the zone
    [InlineData(20.0, 20.5, 0.03)] // between holes: clear of the zone
    [InlineData(0.01, 10.5, 0.03)] // beside the perimeter
    [InlineData(20.0, 20.27, 0.5)]
    [InlineData(-3.0, -3.0, 0.03)] // off the part
    public void TheBoundedDistanceGivesTheFullScansZoneAnswer(double x, double y, double radius)
    {
        var material = Perforated();
        var point = new Vector(x, y);
        var fullBudget = 1000000;
        var full = LeadPathValidator.MaterialDistance(point, material, ref fullBudget, default);
        var boundedBudget = 1000000;
        var bounded = LeadPathValidator.MaterialDistance(point, material, radius, ref boundedBudget, default);

        Assert.Equal(LeadPathValidator.IsInsideZone(full, radius), LeadPathValidator.IsInsideZone(bounded, radius));
        if (full < radius)
            Assert.Equal(full, bounded);
        else
            Assert.True(bounded >= radius);
        Assert.True(1000000 - boundedBudget < 50,
            $"The bounded scan measured {1000000 - boundedBudget} of {1000000 - fullBudget} boundaries.");
    }
}
