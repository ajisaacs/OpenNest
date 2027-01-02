using System.Drawing;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Geometry;

public class GeometryOptimizerTests
{
    private static readonly Layer Cut = new("0") { IsVisible = true };

    private static readonly Color Green = Color.FromArgb(0, 255, 0);
    private static readonly Color Blue = Color.FromArgb(0, 0, 255);

    private static Line Line(double x1, double x2, Color color) =>
        new(x1, 0, x2, 0) { Layer = Cut, Color = color };

    private static Arc ArcDeg(double start, double end, Color color) =>
        new(0, 0, 1, Angle.ToRadians(start), Angle.ToRadians(end)) { Layer = Cut, Color = color };

    private static Circle Circle(Color color) => new(0, 0, 1) { Layer = Cut, Color = color };

    [Fact]
    public void Lines_OfDifferentColors_DoNotMerge()
    {
        var lines = new List<Line> { Line(0, 1, Color.White), Line(1, 2, Green) };

        GeometryOptimizer.Optimize(lines);

        Assert.Equal(2, lines.Count);
        Assert.Equal(Color.White.ToArgb(), lines[0].Color.ToArgb());
        Assert.Equal(Green.ToArgb(), lines[1].Color.ToArgb());
    }

    [Fact]
    public void Lines_OfOneColor_Merge_EvenWhenOneIsAKnownColor()
    {
        // Color.White == Color.FromArgb(255, 255, 255) is false; their ARGB values match.
        var lines = new List<Line> { Line(0, 1, Color.White), Line(1, 2, Color.FromArgb(255, 255, 255)) };

        GeometryOptimizer.Optimize(lines);

        var line = Assert.Single(lines);
        Assert.Equal(2, line.Length, 6);
    }

    // The first line is in line with those on either side of it, which are not in line with each
    // other, so which ones it joins depends on which it meets first.
    [Fact]
    public void Lines_JoinInTheOrderTheyAreDrawn_EveryTime()
    {
        const double aside = Tolerance.Epsilon * 0.8;
        static Line Upright(double x) => new(x, 0, x, 1) { Layer = Cut, Color = Green };

        for (var run = 0; run < 20; run++)
        {
            List<Line> lines =
            [
                Upright(0),
                .. Enumerable.Range(1, 200).Select(x => Upright(x)),
                Upright(aside),
                .. Enumerable.Range(0, 3000).Select(_ => Upright(-aside)),
            ];

            GeometryOptimizer.Optimize(lines);

            Assert.Equal(aside, lines[0].EndPoint.X);
        }
    }

    // Both outer lines are in line with the middle one, but not with each other.
    [Fact]
    public void ALineInLineWithTwoOthers_JoinsOnlyTheFirst()
    {
        const double aside = Tolerance.Epsilon * 0.8;
        List<Line> lines =
            [new(0, 0, 0, 1), new(2 * aside, 0, 2 * aside, 1), new(aside, 1, aside, 2)];

        GeometryOptimizer.Optimize(lines);

        Assert.Equal([2, 1], lines.Select(line => line.Length), (a, b) => a.IsEqualTo(b));
    }

    // Each way around, so that the one further on is found on either side of the first.
    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, -1)]
    [InlineData(1000, 1)]
    [InlineData(1000, -1)]
    public void LinesAndArcs_JustWithinTheToleranceOfEachOther_Join(double at, int side)
    {
        var aside = at + side * Tolerance.Epsilon * 0.99;
        List<Line> upright =
            [new(at, 0, at, 1), new(at + 5, 0, at + 5, 1), new(aside, 1, aside, 2)];
        List<Line> level = [new(0, at, 1, at), new(0, at + 5, 1, at + 5), new(1, aside, 2, aside)];
        List<Arc> arcs = [new(at, 0, 1, 0, 1), new(at + 5, 0, 1, 0, 1), new(aside, 0, 1, 1, 2)];

        GeometryOptimizer.Optimize(upright);
        GeometryOptimizer.Optimize(level);
        GeometryOptimizer.Optimize(arcs);

        Assert.Equal([2, 1], upright.Select(line => line.Length), (a, b) => a.IsEqualTo(b));
        Assert.Equal([2, 1], level.Select(line => line.Length), (a, b) => a.IsEqualTo(b));
        Assert.Equal([2, 1], arcs.Select(arc => arc.SweepAngle()), (a, b) => a.IsEqualTo(b));
    }

    [Fact]
    public void Arcs_OfDifferentColors_DoNotJoin()
    {
        var arcs = new List<Arc> { ArcDeg(0, 90, Green), ArcDeg(90, 180, Blue) };

        GeometryOptimizer.Optimize(arcs);

        Assert.Equal(2, arcs.Count);
        Assert.Equal(Green.ToArgb(), arcs[0].Color.ToArgb());
        Assert.Equal(Blue.ToArgb(), arcs[1].Color.ToArgb());
    }

    [Fact]
    public void Arcs_OfOneColor_Join()
    {
        var arcs = new List<Arc> { ArcDeg(0, 90, Green), ArcDeg(90, 180, Green) };

        GeometryOptimizer.Optimize(arcs);

        var arc = Assert.Single(arcs);
        Assert.Equal(System.Math.PI, arc.SweepAngle(), 6);
    }

    [Fact]
    public void Circles_OfDifferentColors_AreBothKept()
    {
        var circles = new List<Circle> { Circle(Green), Circle(Blue) };

        GeometryOptimizer.Deduplicate(circles);

        Assert.Equal(2, circles.Count);
    }

    [Fact]
    public void Circles_OfOneColor_AreDeduplicated()
    {
        var circles = new List<Circle> { Circle(Green), Circle(Color.FromArgb(0, 255, 0)) };

        GeometryOptimizer.Deduplicate(circles);

        Assert.Single(circles);
    }

    [Fact]
    public void FullCircleArc_IsRemovedOnlyByACircleOfItsColor()
    {
        var circles = new List<Circle> { Circle(Green) };
        var blue = new Arc(0, 0, 1, 0, Angle.TwoPI) { Layer = Cut, Color = Blue };
        var green = new Arc(0, 0, 1, 0, Angle.TwoPI) { Layer = Cut, Color = Green };
        var arcs = new List<Arc> { blue, green };

        GeometryOptimizer.Deduplicate(circles, arcs);

        Assert.Same(blue, Assert.Single(arcs));
    }

    [Fact]
    public void JoinFullCircles_LeavesArcsOfDifferentColors()
    {
        var entities = new List<Entity> { ArcDeg(0, 180, Green), ArcDeg(180, 0, Blue) };

        GeometryOptimizer.JoinFullCircles(entities);

        Assert.Equal(2, entities.Count);
        Assert.All(entities, e => Assert.IsType<Arc>(e));
    }
}
