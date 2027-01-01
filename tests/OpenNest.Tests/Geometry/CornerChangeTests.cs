using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// A 10 x 6 plate whose corner at (10, 6) an arc of radius 1 rounds from (10, 5) to (9, 6).
/// </summary>
public class CornerChangeTests
{
    private static readonly Arc Corner = new(new Vector(9, 5), 1, 0, System.Math.PI / 2);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ToRounded_EndsTheEdgesAtTheArc(bool isTurned)
    {
        var side = isTurned ? new Line(10, 6, 10, 0) : new Line(10, 0, 10, 6);
        var top = isTurned ? new Line(0, 6, 10, 6) : new Line(10, 6, 0, 6);

        var change = CornerChange.ToRounded(Corner, [side, top, new Line(0, 6, 0, 0)])!;

        Assert.Equal(2, change.Moved.Count);
        Assert.Empty(change.Needless);
        AssertRuns(change.Moved[side], (10, 0), (10, 5));
        AssertRuns(change.Moved[top], (0, 6), (9, 6));
        Assert.Equal(side.Id, change.Moved[side].Id);
        Assert.Equal(6, side.Length, 9);
    }

    [Fact]
    public void ToRounded_LeavesOutWhatOnlyReachesTheCorner()
    {
        var (up, top) = (new Line(10, 5, 10, 6), new Line(10, 6, 0, 6));

        var change = CornerChange.ToRounded(Corner, [new Line(10, 0, 10, 5), up, top])!;

        Assert.Same(up, Assert.Single(change.Needless));
        AssertRuns(Assert.Single(change.Moved).Value, (0, 6), (9, 6));
    }

    [Fact]
    public void ToSharp_CarriesTheEdgesToTheCorner()
    {
        var (side, top) = (new Line(10, 0, 10, 5), new Line(9, 6, 0, 6));

        var change = CornerChange.ToSharp(Corner, [side, top, new Line(0, 6, 0, 0)])!;

        AssertRuns(change.Moved[side], (10, 0), (10, 6));
        AssertRuns(change.Moved[top], (0, 6), (10, 6));
        Assert.Empty(change.Needless);
    }

    [Fact]
    public void ToSharp_UndoesToRounded()
    {
        var (side, top) = (new Line(10, 0, 10, 6), new Line(10, 6, 0, 6));
        var rounded = CornerChange.ToRounded(Corner, [side, top])!;
        Line[] edges = [rounded.Moved[side], rounded.Moved[top]];

        Assert.Null(CornerChange.ToRounded(Corner, edges));
        var sharp = CornerChange.ToSharp(Corner, edges)!;

        AssertRuns(sharp.Moved[edges[0]], (10, 0), (10, 6));
        AssertRuns(sharp.Moved[edges[1]], (0, 6), (10, 6));
    }

    public static TheoryData<string, Line[]> NoCorner => new()
    {
        { "an edge runs on past it", [new(10, 0, 10, 8), new(10, 6, 0, 6)] },
        { "a smaller arc rounds it", [new(10, 0, 10, 5.5), new(9.5, 6, 0, 6)] },
        { "only one edge", [new(10, 0, 10, 6)] },
        { "an edge beside the arc", [new(10.01, 0, 10.01, 6), new(10, 6, 0, 6)] },
        { "edges that start at the corner", [new(10, 5, 10, 6), new(9, 6, 10, 6)] },
        { "an edge that stops short of the arc", [new(10, 0, 10, 4), new(9, 6, 0, 6)] },
    };

    [Theory]
    [MemberData(nameof(NoCorner))]
    public void WithoutTwoEdgesToTheArc_NothingIsOffered(string what, Line[] lines)
    {
        Assert.True(CornerChange.ToRounded(Corner, lines) == null, what);
        Assert.True(CornerChange.ToSharp(Corner, lines) == null, what);
    }

    [Fact]
    public void ToSharp_RefusesASideWithASecondLineAlongIt() =>
        Assert.Null(CornerChange.ToSharp(
            Corner, [new Line(10, 0, 10, 5), new Line(10, 5, 10, 6), new Line(9, 6, 0, 6)]));

    // Its edges are parallel, as a slot's are.
    [Fact]
    public void AHalfCircle_RoundsNoCorner()
    {
        var end = new Arc(new Vector(0, 0), 1, System.Math.PI / 2, System.Math.PI * 3 / 2);

        Assert.Null(CornerChange.ToSharp(end, [new Line(0, 1, 5, 1), new Line(0, -1, 5, -1)]));
    }

    private static void AssertRuns(Line line, (double X, double Y) a, (double X, double Y) b)
    {
        var (from, to) = (new Vector(a.X, a.Y), new Vector(b.X, b.Y));
        var (start, end) = (line.StartPoint, line.EndPoint);
        var off = System.Math.Min(
            start.DistanceTo(from) + end.DistanceTo(to),
            start.DistanceTo(to) + end.DistanceTo(from));
        Assert.Equal(0, off, 9);
    }
}
