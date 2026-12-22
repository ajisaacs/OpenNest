using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.HyperthermPhoenix;

public class PhoenixRetractPlannerTests
{
    // A closed square cut that pierces and ends at its lower-left corner.
    private static PhoenixCutPath Square(double x, double y, double size, bool isCutOff = false)
    {
        var corner = new Vector(x, y);
        var path = new List<Vector>
        {
            corner,
            new(x + size, y),
            new(x + size, y + size),
            new(x, y + size),
            corner,
        };
        return new PhoenixCutPath(corner, corner, path, isCutOff);
    }

    private static PhoenixCutPath CutOff(double x) =>
        new(new Vector(x, 0), new Vector(x, 50),
            new List<Vector> { new(x, 0), new(x, 50) }, isCutOff: true, isOpen: true);

    [Fact]
    public void ClearRapid_AllowsRt()
    {
        var plan = PhoenixRetractPlanner.Plan(
            new[] { Square(0, 0, 2), Square(5, 0, 2), Square(10, 0, 2) });

        Assert.Equal(new[] { true, true, false }, plan);
    }

    [Fact]
    public void RapidCrossingAnEarlierCut_HasNoRt()
    {
        // The rapid from (0,5) to (10,5) passes through the first square (4..6, 4..6).
        var plan = PhoenixRetractPlanner.Plan(
            new[] { Square(4, 4, 2), Square(0, 5, 0.5), Square(10, 5, 0.5) });

        Assert.Equal(new[] { true, false, false }, plan);
    }

    [Fact]
    public void RapidCrossingOnlyTheCurrentCut_AllowsRt()
    {
        // The rapid leaves the square's corner and passes across the square itself.
        var hole = Square(0, 0, 4);
        var next = new PhoenixCutPath(new Vector(6, 6), new Vector(6, 6),
            new List<Vector> { new(6, 6), new(7, 6), new(7, 7) });

        var plan = PhoenixRetractPlanner.Plan(new[] { hole, next });

        Assert.Equal(new[] { true, false }, plan);
    }

    [Fact]
    public void RapidCrossingANotYetCutContour_AllowsRt()
    {
        var plan = PhoenixRetractPlanner.Plan(
            new[] { Square(0, 5, 0.5), Square(10, 5, 0.5), Square(4, 4, 2) });

        Assert.Equal(new[] { true, true, false }, plan);
    }

    [Fact]
    public void LastCut_HasNoRt()
    {
        Assert.Equal(new[] { false }, PhoenixRetractPlanner.Plan(new[] { Square(0, 0, 1) }));
        Assert.Empty(PhoenixRetractPlanner.Plan(new PhoenixCutPath[0]));
    }

    [Fact]
    public void CutOff_HasNoRt()
    {
        var plan = PhoenixRetractPlanner.Plan(
            new[] { CutOff(20), Square(30, 0, 1), Square(35, 0, 1) });

        Assert.False(plan[0]);
        Assert.True(plan[1]);
    }

    [Fact]
    public void CutBeforeACutOff_HasNoRt()
    {
        var plan = PhoenixRetractPlanner.Plan(
            new[] { Square(0, 0, 1), Square(5, 0, 1), CutOff(20) });

        Assert.Equal(new[] { true, false, false }, plan);
    }

    [Fact]
    public void ClosedPathWithoutClosingPoint_StillBlocksACrossingRapid()
    {
        // The left side x = 4 exists only as the implied closing segment.
        var open = new PhoenixCutPath(new Vector(4, 4), new Vector(4, 6),
            new List<Vector> { new(4, 4), new(6, 4), new(6, 6), new(4, 6) });

        var plan = PhoenixRetractPlanner.Plan(
            new[] { open, Square(0, 5, 0.5), Square(5, 5, 0.5) });

        Assert.False(plan[1]);
    }
}
