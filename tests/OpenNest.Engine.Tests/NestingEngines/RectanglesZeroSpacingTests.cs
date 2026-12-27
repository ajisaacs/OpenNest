using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.NestingEngines.Rectangles;
using OpenNest.Geometry;
using Xunit;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Without part spacing, boxes touch: tags share exact edges, on the 1e-4 grid the layout check's
/// outlines are rounded to or off it, and parts at odd angles touch without failing the check.
/// </summary>
public class RectanglesZeroSpacingTests
{
    private const double QuarterTurn = System.Math.PI / 2;

    [Fact]
    public void TwoTiltedSquaresMayTouch()
    {
        var square = Shapes.Polyline((0, 0), (1, 2), (-1, 3), (-2, 1));
        var job = Job([Part("square", square, 2, RotationPolicy.Automatic)], [Stock("s", 24, 24)]);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(2, Assert.Single(result.Plates).Placements.Count);
    }

    [Theory]
    [InlineData(900, 1.0, 2194, 2550)]
    [InlineData(40, 0.0625, 12, 24)]
    public void TiltedPartsOfSeveralSizesAreValid(int size, double scale, double width,
        double length)
    {
        for (var seed = 0; seed < 12; seed++)
        {
            var random = new Random(seed);
            var parts = Enumerable.Range(1, 4)
                .Select(i => Part($"{i}", TiltedRectangle(random, size, scale), 5,
                    RotationPolicy.Automatic))
                .ToArray();
            var job = Job(parts, [Stock("s", width, length)]);

            var result = new RectanglesNestingEngine().Solve(job);

            LayoutAssert.Valid(job, result);
            Assert.Equal(NestJobStatus.Complete, result.Status);
        }
    }

    [Theory]
    [InlineData(2.5, 1, 0.125, 0.25, 99)]
    [InlineData(2.5, 1, 0, 0.25, 99)]
    [InlineData(1.5, 0.875, 0.0625, 0, 216)]
    [InlineData(1.09375, 0.53125, 0.0625, 0, 462)] // Off the grid from here on.
    [InlineData(1.23456, 0.98765, 0.05, 0, 228)]
    [InlineData(1.23456, 0.98765, 0, 0, 228)]
    [InlineData(2.03125, 1.03125, 0, 0, 121)]
    public void TagsShareExactEdgesAndFillTheSheet(double width, double height, double radius,
        double edge, int count)
    {
        var job = TagJob(width, height, radius, count, edge);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        var plate = Assert.Single(result.Plates);
        Assert.Equal(count, plate.Placements.Count);
        AssertSeamsCoincide(plate.Placements.Select(pose => PlacedBox(job, pose)).ToArray());
    }

    [Fact]
    public void TagsKeepExactEdgesBesideTiltedParts()
    {
        var square = Shapes.Polyline((0, 0), (1, 2), (-1, 3), (-2, 1));
        var job = Job(
            [Part("tag", Tag(2.5, 1, 0.125), 60, RotationPolicy.Automatic),
                Part("square", square, 6, RotationPolicy.Automatic)],
            [Stock("s", 12, 24)]);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        var tags = result.Plates[0].Placements.Where(pose => pose.PartId == "tag");
        var exact = CountExactSeams(tags.Select(pose => PlacedBox(job, pose)).ToArray());
        Assert.True(exact > 40, $"Only {exact} exact seams");
    }

    [Fact]
    public void OffGridPartsAsLongAsTheSheetFit()
    {
        var job = Job([Part("bar", Tag(12.34566, 1.23456, 0), 9, RotationPolicy.Automatic)],
            [Stock("s", 12, 12.34566)]);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(9, Assert.Single(result.Plates).Placements.Count);
    }

    private static NestJob TagJob(double width, double height, double radius, int count,
        double edge) =>
        Job([Part("tag", Tag(width, height, radius), count, RotationPolicy.Automatic)],
            [Stock("s", 12, 24, edge: new Spacing(edge, edge), quantity: 1)]);

    private static Program TiltedRectangle(Random random, int size, double scale)
    {
        var (x, y) = (random.Next(size / 8, size), random.Next(1, size / 3));
        var ratio = 0.2 + 0.7 * random.NextDouble();
        var (u, v) = (-System.Math.Round(y * ratio), System.Math.Round(x * ratio));
        return Shapes.Polyline((0, 0), (x * scale, y * scale),
            ((x + u) * scale, (y + v) * scale), (u * scale, v * scale));
    }

    private static Program Tag(double width, double height, double radius)
    {
        if (radius == 0)
            return Shapes.Rectangle(width, height);
        var (right, top) = (width - radius, height - radius);
        return ConvertGeometry.ToProgram(new List<Entity>
        {
            new Line(new Vector(radius, 0), new Vector(right, 0)),
            new Arc(new Vector(right, radius), radius, 3 * QuarterTurn, 4 * QuarterTurn),
            new Line(new Vector(width, radius), new Vector(width, top)),
            new Arc(new Vector(right, top), radius, 0, QuarterTurn),
            new Line(new Vector(right, height), new Vector(radius, height)),
            new Arc(new Vector(radius, top), radius, QuarterTurn, 2 * QuarterTurn),
            new Line(new Vector(0, top), new Vector(0, radius)),
            new Arc(new Vector(radius, radius), radius, 2 * QuarterTurn, 3 * QuarterTurn),
        });
    }

    private static Box PlacedBox(NestJob job, NestJobPlacement pose)
    {
        var part = job.Parts.Single(p => p.Id == pose.PartId);
        var entities = ConvertProgram.ToGeometry(DrawingJobMapper.ToProgram(part.Geometry))
            .Where(entity => SpecialLayers.IsMaterial(entity.Layer)).ToList();
        foreach (var entity in entities)
            entity.Rotate(pose.Rotation);
        return entities.GetBoundingBox().Translate(new Vector(pose.X, pose.Y));
    }

    private static void AssertSeamsCoincide(Box[] boxes)
    {
        var seams = Seams(boxes).ToArray();
        Assert.NotEmpty(seams);
        Assert.All(seams, gap => Assert.InRange(gap, -1e-9, 1e-9));
    }

    private static int CountExactSeams(Box[] boxes) =>
        Seams(boxes).Count(gap => System.Math.Abs(gap) <= 1e-9);

    /// <summary>Gaps between facing sides near enough that they are meant to touch.</summary>
    private static IEnumerable<double> Seams(Box[] boxes)
    {
        const double near = 0.01;
        foreach (var a in boxes)
        {
            foreach (var b in boxes)
            {
                var acrossX = System.Math.Min(a.Top, b.Top) - System.Math.Max(a.Bottom, b.Bottom);
                var acrossY = System.Math.Min(a.Right, b.Right) - System.Math.Max(a.Left, b.Left);
                if (acrossX > near && System.Math.Abs(b.Left - a.Right) < near)
                    yield return b.Left - a.Right;
                if (acrossY > near && System.Math.Abs(b.Bottom - a.Top) < near)
                    yield return b.Bottom - a.Top;
            }
        }
    }
}
