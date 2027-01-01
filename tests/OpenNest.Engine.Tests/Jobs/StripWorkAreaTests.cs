using System.Threading;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Engine.Jobs.Placement.Fillers;
using OpenNest.Engine.Tests.NestingEngines;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>
/// The Strip engine must only propose placements inside the work area. Two things used to carry a
/// part past it, and the runner's candidate validation then threw the whole plate away: the
/// staircase sort restacked interlocked rows a full spacing apart, lengthening a fill that already
/// reached the sheet edge, and the fillers keep a pair that fits its area only to within the
/// geometry tolerance, which could be more than the validation allows.
/// </summary>
public class StripWorkAreaTests
{
    /// <summary>
    /// A link tapering from a straight end <paramref name="baseLength"/> long to a round tip:
    /// rows of these nest tip to tail, so their boxes lie nearer than the part spacing.
    /// </summary>
    private static Program Link(double baseLength, double reach, double rise, double tipRadius)
    {
        var program = new Program();
        program.MoveTo(0, -baseLength);
        program.LineTo(0, 0);
        program.LineTo(-reach, rise + tipRadius);
        program.ArcTo(-reach, rise - tipRadius, -reach, rise, RotationType.CCW);
        program.LineTo(0, -baseLength);
        return program;
    }

    /// <summary>A 3 x 2 block with an arm rising off its left side to a round end.</summary>
    private static Program Bracket()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(3, 0);
        program.LineTo(3, 2);
        program.LineTo(0, 2);
        program.LineTo(-2.2, 3.1);
        program.ArcTo(-2.2, 2.1, -2.2, 2.6, RotationType.CCW);
        program.LineTo(0, 0);
        return program;
    }

    /// <summary>48 x 96 with a front clamp rail: four clamps, 1.5 wide and 0.625 deep.</summary>
    private static NestPlateStock ClampRailSheet()
    {
        var clamps = new[] { 20.0, 40, 60, 80 }
            .Select((center, index) =>
                new ClampZone($"clamp-{index + 1}", new Box(center - 0.75, 0, 1.5, 0.625)))
            .ToList();
        return new NestPlateStock("sheet", new Size(48, 96), 1, 0.25,
            new Spacing(0.25, 0.25, 0.25, 0.25), 1, null, clamps);
    }

    // The first job fails on the staircase sort alone; the second also has a pair that the
    // fillers' tolerance let end a few millionths past the work area.
    [Theory]
    [InlineData(2, 2.4, 0.9, 0.5, 175, 80)]
    [InlineData(2, 3.2, 0.5, 0.4, 150, 80)]
    public void InterlockingPartsOnAClampRailSheet_StayInsideTheWorkArea(
        double baseLength, double reach, double rise, double tipRadius, int brackets, int links)
    {
        var parts = new[]
        {
            new NestJobPart("bracket", PartGeometrySnapshot.FromProgram(Bracket()), brackets),
            new NestJobPart("link",
                PartGeometrySnapshot.FromProgram(Link(baseLength, reach, rise, tipRadius)), links),
        };
        var job = new NestJob(parts, new[] { ClampRailSheet() }, new NestJobOptions("Strip"));

        var result = new FixedStrategyNestingEngine("Strip").Solve(job);

        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal(brackets + links, result.Plates.Sum(plate => plate.Placements.Count));
    }

    // Work area x 1..19, y 1..9.
    private static NestPlateStock SmallSheet() =>
        new("sheet", new Size(10, 20), 1, 0.25, new Spacing(1, 1, 1, 1), 1);

    private static NestJobPart Plate4x3() =>
        new("plate", PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)), 1);

    /// <summary>A filler that answers with its first item's part at a fixed place.</summary>
    private sealed class FixedPlaceFiller(Plate plate, Vector location) : PlateFiller(plate)
    {
        public override List<Part> Nest(
            List<NestItem> items, IProgress<NestProgress> progress, CancellationToken token) =>
            [new Part(items[0].Drawing, location)];
    }

    private static PlateCandidate PlaceAt(NestPlateStock stock, NestJobPart part, Vector location) =>
        new PlateNester(plate => new FixedPlaceFiller(plate, location))
            .Place(new PlatePlacementRequest(stock, [part]));

    private static void Validate(PlateCandidate candidate, NestPlateStock stock, NestJobPart part) =>
        NestJobValidator.ValidateCandidate(
            candidate,
            stock,
            new Dictionary<string, int> { [part.Id] = part.Quantity },
            new Dictionary<string, NestJobPart> { [part.Id] = part }
        );

    [Theory]
    [InlineData(5, 6.000005, 5, 6)] // past the top
    [InlineData(15.000004, 3, 15, 3)] // past the right
    [InlineData(0.999996, 0.999995, 1, 1)] // past the left and the bottom
    public void PartWithinTheFillersToleranceOfTheWorkArea_IsMovedBackToItsEdge(
        double x, double y, double expectedX, double expectedY)
    {
        var stock = SmallSheet();
        var part = Plate4x3();

        var candidate = PlaceAt(stock, part, new Vector(x, y));

        var placement = Assert.Single(candidate.Placements);
        Assert.Equal(expectedX, placement.X, 9);
        Assert.Equal(expectedY, placement.Y, 9);
        Validate(candidate, stock, part);
    }

    /// <summary>
    /// A part whose lowest point is where an arc starts, 0.000005 nearer the arc's center than
    /// the arc ends, as coordinates rounded for a file leave it. The program's box takes the
    /// point as written, the outline the arc's own radius, which reaches a little lower.
    /// </summary>
    private static Program ArcWithUnevenRadii(out double lowest)
    {
        var center = new Vector(1, 2);
        var start = center + new Vector(0.999995, 0).Rotate(-System.Math.PI / 3);
        lowest = start.Y;
        var program = new Program();
        program.MoveTo(1, 3);
        program.LineTo(0, 3);
        program.LineTo(0, 2);
        program.LineTo(start);
        program.ArcTo(new Vector(1, 3), center, RotationType.CCW);
        return program;
    }

    [Fact]
    public void PartWhoseOutlineReachesPastItsProgramsBox_IsMovedBackToTheEdge()
    {
        var stock = SmallSheet();
        var program = ArcWithUnevenRadii(out var lowest);
        var part = new NestJobPart("arc", PartGeometrySnapshot.FromProgram(program), 1);

        // The program's box stands exactly on the work area's bottom edge.
        var location = new Vector(5, 1 - lowest);
        var candidate = PlaceAt(stock, part, location);

        Assert.InRange(Assert.Single(candidate.Placements).Y - location.Y, 0.000004, 0.000005);
        Validate(candidate, stock, part);
    }

    /// <summary>The filler's tolerance and the outline's reach past the box add up.</summary>
    [Fact]
    public void PartPastTheEdgeByBothItsBoxAndItsOutline_IsMovedBackToTheEdge()
    {
        var stock = SmallSheet();
        var program = ArcWithUnevenRadii(out var lowest);
        var part = new NestJobPart("arc", PartGeometrySnapshot.FromProgram(program), 1);

        var candidate = PlaceAt(stock, part, new Vector(5, 1 - lowest - 0.000009));

        Validate(candidate, stock, part);
    }

    /// <summary>A part as tall as the work area, but for the last bit of a rounded sum.</summary>
    [Fact]
    public void PartThatFillsTheWorkArea_IsMovedBackOntoIt()
    {
        var stock = SmallSheet();
        var height = 8 + 2e-15;
        var part = new NestJobPart(
            "tall", PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, height)), 1);

        var candidate = PlaceAt(stock, part, new Vector(5, 1.000005));

        Validate(candidate, stock, part);
    }

    private static NestJobPart TallPlate(double height) =>
        new("tall", PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, height)), 1);

    /// <summary>
    /// A part may be larger than the work area by the layout check's own slack, wherever in the
    /// fillers' tolerance it was put down.
    /// </summary>
    [Theory]
    [InlineData(1.000003)]
    [InlineData(1.00001)]
    [InlineData(0.999986)]
    public void PartALittleTallerThanTheWorkArea_IsAccepted(double y)
    {
        var stock = SmallSheet();
        var part = TallPlate(8.000006);

        var candidate = PlaceAt(stock, part, new Vector(5, y));

        Validate(candidate, stock, part);
    }

    /// <summary>Moving it off one edge would only push it past the other.</summary>
    [Fact]
    public void PartTallerThanTheWorkArea_IsNotMovedAndIsRefused()
    {
        var stock = SmallSheet();
        var part = TallPlate(8.000015);

        var candidate = PlaceAt(stock, part, new Vector(5, 1));

        Assert.Equal(1, Assert.Single(candidate.Placements).Y);
        Assert.Throws<InvalidOperationException>(() => Validate(candidate, stock, part));
    }

    /// <summary>
    /// What is placed a few millionths past the work area also passes the final layout check, whose
    /// area budget is the work area's: the parts here leave no area over on a full-size sheet.
    /// </summary>
    [Theory]
    [InlineData("Lattice", 96, 1)]
    [InlineData("Strip", 96, 1)]
    [InlineData("Default", 96, 1)]
    [InlineData("Lattice", 48, 2)]
    [InlineData("Strip", 48, 2)]
    public void PartsThatCoverTheWorkArea_PassTheLayoutCheck(
        string strategy, double length, int count)
    {
        var stock = new NestPlateStock("sheet", new Size(48, 96), 1, 0, new Spacing(0, 0, 0, 0));
        var part = new NestJobPart("full", PartGeometrySnapshot.FromProgram(
            TestDrawingFactory.Rectangle(length, 48.000006)), count);
        var job = new NestJob([part], [stock], new NestJobOptions(strategy));

        var result = NestingEngineRegistry.Create(strategy).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(count, result.Plates.Sum(plate => plate.Placements.Count));
    }

    /// <summary>Fixed rotations take another path, which once skipped the big part.</summary>
    [Theory]
    [InlineData("Lattice")]
    [InlineData("Strip")]
    public void FixedRotationPartThatCoversTheWorkArea_PassesTheLayoutCheck(string strategy)
    {
        NestJobPart Part(string id, double length, double width, int quantity) => new(
            id, PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(length, width)),
            quantity, rotation: RotationPolicy.Fixed(0));
        var stock = new NestPlateStock("sheet", new Size(8, 10), 1, 0, new Spacing(0, 0, 0, 0));
        var job = new NestJob([Part("big", 10.000006, 8, 1), Part("small", 2, 1, 6)], [stock],
            new NestJobOptions(strategy));

        var result = NestingEngineRegistry.Create(strategy).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.NotEmpty(result.Plates);
    }

    /// <summary>
    /// With fixed rotations and room for only one of the two, the part with the higher priority is
    /// placed, wherever it stands in the job. Equal priorities keep the job's order.
    /// </summary>
    [Theory]
    [InlineData("Lattice", 0, 1, 0, 6)]
    [InlineData("Strip", 0, 1, 0, 6)]
    [InlineData("Lattice", 1, 0, 1, 0)]
    [InlineData("Lattice", 0, 0, 1, 0)]
    public void FixedRotationParts_ArePlacedByPriority(
        string strategy, int bigPriority, int smallPriority, int bigPlaced, int smallPlaced)
    {
        NestJobPart Part(string id, double length, double width, int quantity, int priority) => new(
            id, PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(length, width)),
            quantity, priority, RotationPolicy.Fixed(0));
        var stock = new NestPlateStock("sheet", new Size(8, 10), 1, 0, new Spacing(0, 0, 0, 0));
        var job = new NestJob(
            [Part("big", 10, 8, 1, bigPriority), Part("small", 2, 1, 6, smallPriority)], [stock],
            new NestJobOptions(strategy));

        var result = NestingEngineRegistry.Create(strategy).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(bigPlaced, result.Fulfillment.Single(part => part.PartId == "big").Placed);
        Assert.Equal(smallPlaced, result.Fulfillment.Single(part => part.PartId == "small").Placed);
    }

    /// <summary>Exported dimensions often are a few millionths over the sheet's.</summary>
    [Theory]
    [InlineData("Lattice")]
    [InlineData("Strip")]
    [InlineData("Default")]
    public void WholeJobWithAPartALittleTallerThanTheWorkArea_IsPlaced(string strategy)
    {
        var job = new NestJob([TallPlate(8.000006)], [SmallSheet()], new NestJobOptions(strategy));

        var result = NestingEngineRegistry.Create(strategy).Solve(job);

        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Single(result.Plates);
    }

    [Fact]
    public void PartOnTheEdgeButForRounding_IsNotMoved()
    {
        var stock = SmallSheet();
        var part = Plate4x3();
        // 5e-8 past the top.
        var location = new Vector(5, 6.00000005);

        var placement = Assert.Single(PlaceAt(stock, part, location).Placements);

        Assert.Equal(location.X, placement.X);
        Assert.Equal(location.Y, placement.Y);
    }

    [Fact]
    public void PartFartherOutThanTheFillersTolerance_IsLeftForTheValidationToRefuse()
    {
        var stock = SmallSheet();
        var part = Plate4x3();
        var location = new Vector(5, 6.001);

        var candidate = PlaceAt(stock, part, location);

        Assert.Equal(location.Y, Assert.Single(candidate.Placements).Y);
        Assert.Throws<InvalidOperationException>(() => Validate(candidate, stock, part));
    }
}
