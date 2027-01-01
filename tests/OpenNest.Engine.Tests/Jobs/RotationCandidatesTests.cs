using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

public class RotationCandidatesTests
{
    [Fact]
    public void RectangleOnlyNeedsRightAngles()
    {
        Assert.Equal(RotationPolicy.Automatic.EnumerateAngles(),
            RotationCandidates.ForShape(RotationPolicy.Automatic, Rectangle()));
    }

    [Fact]
    public void RotatedRectangleAddsExistingCalipersAnglesWithoutMutatingShape()
    {
        var shape = Rectangle();
        shape.Rotate(0.3);
        var before = shape.ToPolygonWithTolerance(0.1).Vertices.ToArray();
        var angles = RotationCandidates.ForShape(RotationPolicy.Automatic, shape);
        Assert.Equal(8, angles.Count);
        var expected = -shape.ToPolygonWithTolerance(0.1).FindBestRotation().Angle;
        for (var turn = 0; turn < 4; turn++)
        {
            var normalized = (expected + turn * System.Math.PI / 2 + 2 * System.Math.PI)
                % (2 * System.Math.PI);
            Assert.Equal(normalized, angles[4 + turn], 10);
        }
        Assert.All(angles, angle => Assert.True(RotationPolicy.Automatic.Allows(angle)));
        Assert.Equal(before, shape.ToPolygonWithTolerance(0.1).Vertices);
        Assert.Equal(angles, RotationCandidates.ForShape(RotationPolicy.Automatic, shape));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void LimitPreservesRightAnglesFirst(int limit)
    {
        var shape = Rectangle();
        shape.Rotate(0.3);
        var all = RotationCandidates.ForShape(RotationPolicy.Automatic, shape);
        Assert.Equal(all.Take(limit), RotationCandidates.ForShape(RotationPolicy.Automatic, shape, limit));
        Assert.Equal(RotationPolicy.Automatic.EnumerateAngles().Take(System.Math.Min(limit, 4)),
            all.Take(System.Math.Min(limit, 4)));
    }

    [Fact]
    public void RestrictedPoliciesDoNotAddShapeAngles()
    {
        var shape = Rectangle();
        shape.Rotate(0.3);
        foreach (var policy in new[] { RotationPolicy.Fixed(0.1, true),
            RotationPolicy.BoundedSweep(5, 7, 0.1, true) })
        {
            var angles = RotationCandidates.ForShape(policy, shape);
            Assert.Equal(policy.EnumerateAngles(), angles);
            Assert.All(angles, angle => Assert.True(policy.Allows(angle)));
        }
    }

    [Theory]
    [InlineData("empty")]
    [InlineData("open")]
    [InlineData("zero-area")]
    [InlineData("nan")]
    [InlineData("infinity")]
    [InlineData("invalid-circle")]
    public void InvalidPerimeterFallsBackToPolicyAngles(string kind)
    {
        var shape = new Shape();
        if (kind == "open")
            shape.Entities.Add(new Line(new Vector(0, 0), new Vector(1, 1)));
        if (kind == "zero-area")
        {
            shape.Entities.Add(new Line(new Vector(0, 0), new Vector(1, 1)));
            shape.Entities.Add(new Line(new Vector(1, 1), new Vector(0, 0)));
        }
        if (kind is "nan" or "infinity")
        {
            shape = Rectangle();
            ((Line)shape.Entities[0]).StartPoint = new Vector(
                kind == "nan" ? double.NaN : double.PositiveInfinity, 0);
        }
        if (kind == "invalid-circle")
            shape.Entities.Add(new Circle(0, 0, -1));
        Assert.Equal(RotationPolicy.Automatic.EnumerateAngles(),
            RotationCandidates.ForShape(RotationPolicy.Automatic, shape));
    }

    [Fact]
    public void DiscCollapsesToFirstOrientationIncludingArbitraryAngles()
    {
        var shape = new Shape();
        shape.Entities.Add(new Circle(3, 7, 2));
        Assert.Equal(new[] { 0.3 }, RotationCandidates.DistinctOutlines(shape,
            new[] { 0.3, 0, 0.7, System.Math.PI / 2, System.Math.PI }));
    }

    [Fact]
    public void RectangleHasTwoOutlinesAndPreservesFirstOccurrence()
    {
        var shape = Rectangle();
        shape.Offset(12, -7);
        var before = shape.ToPolygon().Vertices.ToArray();
        Assert.Equal(new[] { 0.0, System.Math.PI / 2 }, RotationCandidates.DistinctOutlines(
            shape, RotationPolicy.Automatic.EnumerateAngles()));
        Assert.Equal(new[] { System.Math.PI, 3 * System.Math.PI / 2 },
            RotationCandidates.DistinctOutlines(shape,
                new[] { System.Math.PI, -System.Math.PI / 2, 0, System.Math.PI / 2 }));
        Assert.Equal(before, shape.ToPolygon().Vertices);
    }

    [Fact]
    public void AsymmetricOutlineDoesNotCollapseEvenWithSquareBounds()
    {
        var shape = Polygon(new Vector(0, 0), new Vector(4, 0), new Vector(1, 4));
        Assert.Equal(4, RotationCandidates.DistinctOutlines(shape,
            RotationPolicy.Automatic.EnumerateAngles()).Count);
    }

    /// <summary>A half turn lays every corner of the channel on one of its own edges.</summary>
    [Fact]
    public void ChannelDoesNotRepeatAfterAHalfTurn()
    {
        var channel = Polygon(new Vector(0, 0), new Vector(10, 0), new Vector(10, 3),
            new Vector(8.7, 3), new Vector(8.7, 1), new Vector(1.3, 1), new Vector(1.3, 3),
            new Vector(0, 3));

        Assert.Equal(4, RotationCandidates.DistinctOutlines(channel,
            RotationPolicy.Automatic.EnumerateAngles()).Count);
    }

    /// <summary>Random outlines repeated around a center, each edge split where it likes: the
    /// repeat is found, and is gone once one corner moves.</summary>
    [Fact]
    public void RandomOutlinesRepeatOnlyAtTheirOwnTurn()
    {
        var random = new Random(41);
        for (var run = 0; run < 200; run++)
        {
            var repeats = random.Next(2, 9);
            var sector = Enumerable.Range(0, random.Next(2, 6))
                .Select(_ => 2 + 6 * random.NextDouble()).ToArray();
            var corners = Enumerable.Range(0, repeats * sector.Length)
                .Select(index => new Vector(sector[index % sector.Length], 0)
                    .Rotate(index * 2 * System.Math.PI / (repeats * sector.Length)))
                .ToList();
            var turn = 2 * System.Math.PI / repeats;
            var split = random.Next(1, corners.Count);
            corners.Insert(split, (corners[split - 1] + corners[split]) * 0.5);

            Assert.Single(DistinctOf(corners, turn));

            corners[0] *= 1.001;
            Assert.Equal(2, DistinctOf(corners, turn).Count);
        }
    }

    /// <summary>The nick is the only corner the square lacks, so only walking the nicked outline
    /// finds it.</summary>
    [Fact]
    public void NickInOneOutlineIsSeenFromEitherSide()
    {
        var square = new List<Vector> { new(0, 0), new(4, 0), new(4, 4), new(0, 4) };
        var nicked = new List<Vector> { new(0, 0), new(2, 0.01), new(4, 0), new(4, 4), new(0, 4) };

        Assert.False(RotationCandidates.Matches(square, nicked, 1e-3));
        Assert.False(RotationCandidates.Matches(nicked, square, 1e-3));
    }

    /// <summary>A rounding error at the end of a long bar moves its centroid much further than
    /// it moves its outline.</summary>
    [Fact]
    public void RoundedLongBarStillRepeatsAfterAHalfTurn()
    {
        var bar = new List<Vector> { new(0, 0), new(60, 0), new(60, 1.000004), new(0, 1) };

        Assert.Single(RotationCandidates.DistinctOutlines(
            Polygon(bar.ToArray()), new[] { 0, System.Math.PI }));
    }

    [Fact]
    public void OutlineToleranceControlsNearSymmetry()
    {
        var shape = Polygon(new Vector(0, 0), new Vector(4, 0),
            new Vector(4, 4.000001), new Vector(0, 4.000001));
        Assert.Single(RotationCandidates.DistinctOutlines(shape,
            RotationPolicy.Automatic.EnumerateAngles(), 1e-5));
        Assert.Equal(2, RotationCandidates.DistinctOutlines(shape,
            RotationPolicy.Automatic.EnumerateAngles(), 1e-8).Count);
    }

    [Fact]
    public void NonFiniteAndDuplicateAnglesAreOmitted()
    {
        Assert.Equal(new[] { 0.0 }, RotationCandidates.DistinctOutlines(Rectangle(),
            new[] { double.NaN, 0, 1e-8, 2 * System.Math.PI, double.PositiveInfinity }));
    }

    [Fact]
    public void InvalidArgumentsThrow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            RotationCandidates.ForShape(RotationPolicy.Automatic, Rectangle(), -1));
        foreach (var tolerance in new[] { 0, -1, double.NaN, double.PositiveInfinity })
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                RotationCandidates.DistinctOutlines(Rectangle(), new[] { 0.0 }, tolerance));
        Assert.Throws<ArgumentNullException>(() => RotationCandidates.ForShape(null!, Rectangle()));
        Assert.Throws<ArgumentNullException>(() => RotationCandidates.ForShape(RotationPolicy.Automatic, null!));
        Assert.Throws<ArgumentException>(() => RotationCandidates.DistinctOutlines(new Shape(), new[] { 0.0 }));
    }

    private static IReadOnlyList<double> DistinctOf(List<Vector> corners, double turn) =>
        RotationCandidates.DistinctOutlines(Polygon(corners.ToArray()), new[] { 0, turn });

    private static Shape Rectangle() => Polygon(new Vector(0, 0), new Vector(4, 0),
        new Vector(4, 2), new Vector(0, 2));

    private static Shape Polygon(params Vector[] points)
    {
        var shape = new Shape();
        for (var index = 0; index < points.Length; index++)
            shape.Entities.Add(new Line(points[index], points[(index + 1) % points.Length]));
        return shape;
    }
}
