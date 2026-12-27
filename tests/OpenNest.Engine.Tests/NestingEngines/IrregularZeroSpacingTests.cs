using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.NestingEngines;
using OpenNest.Engine.NestingEngines.Default;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Tags nested line on line: without part spacing the straight sides of neighbors must coincide,
/// so a program that merges overlapping edges finds one line and not two a few thousandths apart.
/// </summary>
public class IrregularZeroSpacingTests
{
    private const double Coincident = 1e-9;

    /// <summary>Sides closer than this were meant to touch.</summary>
    private const double Meant = 0.0195;

    [Theory]
    [InlineData(2.5, 1, 0.125, 0.25, 99)]
    [InlineData(1.5, 0.875, 0.0625, 0, 216)]
    [InlineData(1.09375, 0.53125, 0.0625, 0, 462)] // Sides off Clipper's grid from here on.
    [InlineData(1.23456, 0.98765, 0.05, 0, 228)]
    [InlineData(7.0 / 3, 10.0 / 9, 0.1, 0, 105)]
    [InlineData(1.09375, 0.53125, 0, 0, 462)]
    [InlineData(0.71875, 0.46875, 0, 0.25, 800)] // 16 rows fill the sheet exactly.
    public void TagsShareTheirSidesAndFillThePlainGrid(double w, double h, double r,
        double edge, int grid)
    {
        var job = Job([Part("tag", Tag(w, h, r), grid)], [Sheet(edge)],
            new NestJobOptions(maxPlates: 1));

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(grid, result.Plates.Sum(p => p.Placements.Count));
        AssertSidesCoincide(job, result);
    }

    [Theory]
    [InlineData(0.125, 0.0625)]
    [InlineData(0, 0)]
    public void TwoTagSizesOnOneSheetShareTheirSides(double largeRadius, double smallRadius)
    {
        var job = TwoSizes(largeRadius, smallRadius);

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(28, result.Plates.Single().Placements.Count);
        AssertSidesCoincide(job, result);
    }

    [Fact]
    public void DefaultSharesTheSidesOfTwoTagSizes()
    {
        var job = TwoSizes(0.125, 0.0625);

        var result = new DefaultNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        AssertSidesCoincide(job, result);
    }

    /// <summary>Columns of off-grid parts that fill the sheet to a ten-thousandth: rounding a
    /// position the wrong way leaves no room to close the seams.</summary>
    [Fact]
    public void ATightSheetOfOffGridPartsIsValid()
    {
        var job = Job([Part("a", Triangle(2.6744836, 1.6180995), 12, RotationPolicy.Automatic),
            Part("b", Tag(3.7180812, 2.3265336, 0), 2, RotationPolicy.Automatic),
            Part("c", Triangle(2.4019441, 2.8979772), 11, RotationPolicy.Automatic)],
            [Stock("sheet", 13, 18, quadrant: 4)]);

        LayoutAssert.Valid(job, new IrregularNestingEngine().Solve(job));
    }

    /// <summary>Closing the seams here makes two of the parts overlap, so the sheet is
    /// kept as it was packed.</summary>
    [Fact]
    public void ASheetWhoseSeamsCannotCloseIsKeptAsPacked()
    {
        var angle = Shapes.Polyline((0, 0), (3.275812, 0), (3.275812, 0.46349),
            (0.9827436, 0.46349), (0.9827436, 1.5449666), (0, 1.5449666));
        var job = Job([Part("angle", angle, 9, RotationPolicy.Automatic),
            Part("tag", Tag(1.4837418, 3.9813162, 0), 10, RotationPolicy.Automatic)],
            [Stock("sheet", 12, 18, edge: new Spacing(0.25, 0.25))]);

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(19, Assert.Single(result.Plates).Placements.Count);
    }

    [Fact]
    public void ATimeLimitStillReturnsAValidPlan()
    {
        var job = Job([Part("a", Triangle(3.07781, 3.16273), 4, RotationPolicy.Automatic),
            Part("b", Tag(2.37713, 1.64421, 0.21), 12, RotationPolicy.Automatic),
            Part("c", Tag(2.52151, 3.01623, 0), 4, RotationPolicy.Automatic)],
            [Stock("sheet", 8, 13, edge: new Spacing(0.25, 0.25))]);
        var engine = new DeadlineNestingEngine(new IrregularNestingEngine(),
            System.TimeSpan.FromSeconds(3));

        var result = engine.Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(20, result.Plates.Sum(p => p.Placements.Count));
    }

    [Fact]
    public void RoundEndsStillClearEachOther()
    {
        var job = Job([Part("slug", Shapes.Obround(3, 1), 40),
            Part("disc", Shapes.Disc(0.5), 40)], [Sheet(0)], new NestJobOptions(maxPlates: 1));

        LayoutAssert.Valid(job, new IrregularNestingEngine().Solve(job));
    }

    private static NestPlateStock Sheet(double edge) =>
        Stock("sheet", 12, 24, edge: new Spacing(edge, edge));

    private static NestJob TwoSizes(double largeRadius, double smallRadius) =>
        Job([Part("large", Tag(2.5, 1, largeRadius), 14),
            Part("small", Tag(1.5, 0.875, smallRadius), 14)],
            [Stock("sheet", 6, 12)], new NestJobOptions(maxPlates: 1));

    private static Program Triangle(double w, double h) =>
        Shapes.Polyline((0, 0), (w, 0), (0, h));

    private static Program Tag(double w, double h, double r) =>
        r > 0 ? Shapes.RoundedRectangle(w, h, r) : Shapes.Rectangle(w, h);

    private static void AssertSidesCoincide(NestJob job, NestJobResult result)
    {
        var plate = NestResultMaterializer.Materialize(job, result).Nest.Plates.Single();
        var boxes = plate.Parts.Select(NestLayoutCheck.MaterialBounds).ToList();
        var gaps = boxes.SelectMany(a => boxes.SelectMany(b => Gaps(a, b)))
            .Select(System.Math.Abs).Where(gap => gap < Meant).ToList();

        Assert.NotEmpty(gaps);
        var off = gaps.Where(gap => gap > Coincident).ToList();
        Assert.True(off.Count == 0,
            $"{off.Count} of {gaps.Count} sides off, by up to {off.DefaultIfEmpty().Max()}");
    }

    /// <summary>From a's right side to b's left and from a's top to b's bottom, where they face
    /// each other.</summary>
    private static IEnumerable<double> Gaps(Box a, Box b)
    {
        if (System.Math.Min(a.Top, b.Top) - System.Math.Max(a.Bottom, b.Bottom) > 0.01)
            yield return b.Left - a.Right;
        if (System.Math.Min(a.Right, b.Right) - System.Math.Max(a.Left, b.Left) > 0.01)
            yield return b.Bottom - a.Top;
    }
}
