using OpenNest.Bending;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Symmetry;

namespace OpenNest.Tests.Symmetry;

public class SymmetryFinderTests
{
    private const double Tolerance = 0.005;

    [Fact]
    public void Rectangle_HasTwoLinesThroughItsCenter()
    {
        var found = Find(Polygon((0, 0), (10, 0), (10, 6), (0, 6)));

        AssertAngles(found, 0, 90);
        Assert.All(found.Lines, line => AssertPasses(line, new Vector(5, 3)));
        Assert.Equal("2 lines of symmetry", found.Summary);
        // The line runs past the part at both ends.
        Assert.True(found.Lines[0].Line.Length > 10);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(100)]
    public void RegularShape_HasALineForEverySide(int sides)
    {
        var corners = Enumerable.Range(0, sides)
            .Select(i => new Vector(20, 0).Rotate(i * Angle.TwoPI / sides + 0.3))
            .Select(corner => (corner.X + 50, corner.Y - 7))
            .ToArray();

        // 100 flat sides are a circle to the machine, so teeth are cut into that one.
        var part = sides < 100 ? Polygon(corners) : Teeth(sides);

        Assert.Equal(sides, Find(part).Lines.Count);
        Assert.False(Find(part).IsRound);
    }

    [Fact]
    public void OneLine_IsFoundAtAnyAngle()
    {
        foreach (var degrees in new[] { 0.0, 17, 45, 90, 133, 179.9 })
        {
            var part = Kite();
            part.ForEach(entity => entity.Rotate(Angle.ToRadians(degrees), new Vector(3, 4)));

            AssertAngles(Find(part), degrees);
        }
    }

    [Fact]
    public void Parallelogram_LooksEvenButHasNone()
    {
        var found = Find(Polygon((0, 0), (10, 0), (13, 6), (3, 6)));

        Assert.Empty(found.Lines);
        Assert.Equal("No line of symmetry", found.Summary);
    }

    [Theory]
    [InlineData(0.002, 1)]
    [InlineData(0.02, 0)]
    public void HoleOffTheLine_CountsOnlyPastTheTolerance(double off, int lines)
    {
        var part = Polygon((0, 0), (10, 0), (10, 6), (0, 6));
        part.Add(new Circle(2, 3 + off, 0.5));

        Assert.Equal(lines, Find(part).Lines.Count);
    }

    [Fact]
    public void SplitAndRepeatedEdges_ChangeNothing()
    {
        var part = Polygon((0, 0), (4, 0), (10, 0), (10, 6), (0, 6));
        part.Add(new Line(10, 6, 10, 0));
        AssertAngles(Find(part), 0, 90);

        // Drawn again only in part, and a hair off.
        part.Add(new Line(0.001, 1, 0.001, 3));
        part.Add(new Circle(5, 3, 1));
        part.Add(new Circle(5.001, 3, 1));
        AssertAngles(Find(part), 0, 90);
    }

    [Fact]
    public void ArcsBothWaysAround_MirrorEachOther()
    {
        var part = new List<Entity>
        {
            new Line(0, 0, 10, 0),
            new Arc(10, 2, 2, -Angle.HalfPI, Angle.HalfPI),
            new Line(10, 4, 0, 4),
            new Arc(0, 2, 2, -Angle.HalfPI, Angle.HalfPI, true),
        };

        AssertAngles(Find(part), 0, 90);
    }

    [Fact]
    public void RoundPart_IsRound_UntilAHoleIsOffCenter()
    {
        var washer = new List<Entity> { new Circle(5, 5, 4), new Circle(5, 5, 1) };
        Assert.True(Find(washer).IsRound);
        Assert.Equal(2, Find(washer).Lines.Count);

        washer.Add(new Circle(7, 7, 0.5));
        Assert.False(Find(washer).IsRound);
        AssertAngles(Find(washer), 45);
    }

    [Fact]
    public void EtchMarks_DoNotCount()
    {
        var part = Polygon((0, 0), (10, 0), (10, 6), (0, 6));
        part.Add(new Line(1, 1, 2, 1) { Layer = new Layer("ETCH") });

        AssertAngles(Find(part), 0, 90);
    }

    [Fact]
    public void Bends_AreComparedWithEachLine()
    {
        var part = Polygon((0, 0), (10, 0), (10, 6), (0, 6));
        var left = Bend(2, BendDirection.Up);

        Assert.Equal([true, false], MatchesBends(part, left));
        Assert.Equal([true, true], MatchesBends(part, left, Bend(8, BendDirection.Up)));
        Assert.Equal([true, false], MatchesBends(part, left, Bend(8, BendDirection.Down)));
        Assert.Equal("2 lines of symmetry, but the bends match only 1",
            SymmetryFinder.Find(part, [left], Tolerance).Summary);
    }

    [Fact]
    public void RoundPart_ShowsLinesAlongAndAcrossItsBend()
    {
        var bend = Bend(5, BendDirection.Up);
        var slanted = bend.Map(point => point.Rotate(0.4, new Vector(5, 3)));

        var found = SymmetryFinder.Find([new Circle(5, 3, 6)], [slanted], Tolerance);

        Assert.True(found.IsRound);
        Assert.All(found.Lines, line => Assert.True(line.MatchesBends));
    }

    [Fact]
    public void NothingCut_HasNoLine() => Assert.Empty(Find([]).Lines);

    // Shapes made even on purpose, and the same shapes with one hole moved.
    [Fact]
    public void RandomMirroredParts_AreFound_AndLoseTheLineWhenAHoleMoves()
    {
        var random = new Random(7);
        for (var run = 0; run < 300; run++)
        {
            var part = MirroredPart(random);
            var angle = random.NextDouble() * System.Math.PI;
            part.ForEach(entity => entity.Rotate(angle, new Vector(-3, 8)));
            Assert.True(Find(part).Lines.Count >= 1, $"run {run}");

            part.OfType<Circle>().First().Offset(new Vector(0.05, 0).Rotate(angle + 1));
            Assert.True(Find(part).Lines.Count == 0, $"run {run}, moved");
        }
    }

    // Even across the X axis: an uneven outline above it, and holes, each with its image below.
    private static List<Entity> MirroredPart(Random random)
    {
        var x = 0.0;
        var above = new List<(double X, double Y)>();
        for (var i = 0; i < 5; i++)
            above.Add((x += 1 + random.NextDouble() * 5, 3 + random.NextDouble() * 6));
        var below = above.Select(point => (point.X, -point.Y)).Reverse();
        var part = Polygon([.. above, .. below]);
        for (var i = 0; i < 3; i++)
        {
            var x0 = above[0].X + 1;
            var center = new Vector(x0 + random.NextDouble() * 4, 1 + random.NextDouble());
            var radius = 0.1 + random.NextDouble() * 0.4;
            part.Add(new Circle(center, radius));
            part.Add(new Circle(new Vector(center.X, -center.Y), radius));
        }
        return part;
    }

    private static List<Entity> Kite() => Polygon((0, 0), (3, 2), (10, 0), (3, -2));

    private static List<Entity> Teeth(int count) =>
        Polygon(Enumerable.Range(0, count * 2)
            .Select(i => new Vector(i % 2 == 0 ? 20 : 19, 0).Rotate(i * System.Math.PI / count))
            .Select(corner => (corner.X, corner.Y))
            .ToArray());

    private static List<Entity> Polygon(params (double X, double Y)[] corners) =>
        corners
            .Select((corner, i) =>
            {
                var next = corners[(i + 1) % corners.Length];
                return (Entity)new Line(corner.X, corner.Y, next.X, next.Y);
            })
            .ToList();

    private static Bend Bend(double x, BendDirection direction) => new()
    {
        StartPoint = new Vector(x, 0),
        EndPoint = new Vector(x, 6),
        Direction = direction,
        Angle = 90,
    };

    private static PartSymmetry Find(List<Entity> part) => SymmetryFinder.Find(part, [], Tolerance);

    private static bool[] MatchesBends(List<Entity> part, params Bend[] bends) =>
        SymmetryFinder.Find(part, bends, Tolerance)
            .Lines.Select(line => line.MatchesBends).ToArray();

    private static void AssertPasses(SymmetryLine line, Vector point) =>
        Assert.True(line.Line.ClosestPointTo(point).DistanceTo(point) < 1e-6);

    private static void AssertAngles(PartSymmetry found, params double[] degrees)
    {
        Assert.Equal(degrees.Length, found.Lines.Count);
        foreach (var expected in degrees)
            Assert.Contains(found.Lines, line => IsAt(line, expected));
    }

    private static bool IsAt(SymmetryLine line, double degrees)
    {
        var apart = System.Math.Abs(Angle.ToDegrees(line.Line.Angle()) - degrees) % 180;
        return System.Math.Min(apart, 180 - apart) < 0.01;
    }
}
