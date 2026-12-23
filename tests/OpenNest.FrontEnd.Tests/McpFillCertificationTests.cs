using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>fill_plate and pack_plate on a plate that already holds parts, and fill_plate's area.</summary>
public sealed class McpFillCertificationTests
{
    private readonly NestSession session = new();
    private readonly NestingTools tools;

    public McpFillCertificationTests()
    {
        new InputTools(session).CreateDrawing("square", "rectangle", 4, 4);
        new SetupTools(session).CreatePlate(48, 96, 0.5, 1);
        tools = new NestingTools(session);
    }

    private Plate Plate => session.Nest.Plates[0];

    private void Occupy(double x, double y) =>
        Assert.StartsWith("Placed", new PartTools(session).PlacePart("square", 0, x, y));

    private void AssertValid() => Assert.Empty(NestLayoutCheck.EditViolations(Plate, Plate.Parts.ToList()));

    [Theory]
    [InlineData("Lattice")]
    [InlineData("Strip")]
    [InlineData("Vertical Remnant")]
    [InlineData("Horizontal Remnant")]
    public void AFillLeavesOutThePartsThatHitTheOnesOnThePlate(string strategy)
    {
        Occupy(20, 20);

        var answer = tools.FillPlate(0, "square", engine: strategy);

        Assert.Contains(": success", answer);
        Assert.Contains("Left out", answer);
        AssertValid();
    }

    [Fact]
    public void APackLeavesOutThePartsThatHitTheOnesOnThePlate()
    {
        Occupy(3, 3);

        var answer = tools.PackPlate(0, McpItems.Of(("square", 30)));

        Assert.Contains("Left out", answer);
        AssertValid();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void RemnantsThatOverlapAreFilledOnce(int quantity)
    {
        // Free space on both sides and above makes remnants that overlap in the corners.
        Occupy(46, 20);

        var answer = tools.FillPlate(0, "square", quantity, remnants: true);

        Assert.True(Plate.Parts.Count > 1, answer);
        AssertValid();
    }

    [Fact]
    public void AGrainMarkPlacedByHandIsKeptClear()
    {
        Plate.GrainMarkSpots.Add(new Vector(20, 20));

        tools.FillPlate(0, "square");

        Assert.NotEmpty(Plate.Parts);
        AssertValid();
    }

    [Fact]
    public void AFillThatPlacesNothingSaysSo()
    {
        Occupy(1, 1);
        var area = new FillAreaInput { X = 1, Y = 1, Width = 5, Length = 5 };

        var answer = tools.FillPlate(0, "square", area: area);

        Assert.Contains("nothing placed", answer);
        Assert.DoesNotContain("success", answer);
        Assert.Single(Plate.Parts);
    }

    [Fact]
    public void AnAreaIsWidthAlongYAndLengthAlongX_AsARemnantIsPrinted()
    {
        Assert.Contains("success", tools.FillPlate(0, "square", area: new FillAreaInput { X = 10, Y = 5, Width = 9, Length = 40 }));

        var box = Plate.Parts.GetBoundingBox();
        Assert.True(box.Right <= 50 + 1e-6 && box.Right > 40 && box.Top <= 14 + 1e-6, box.ToString());
    }

    [Fact]
    public void ARemnantInspectPlatePrintsCanBeFilledUnchanged()
    {
        new InputTools(session).CreateDrawing("odd", "rectangle", 13.0625, 9.1875);
        new PartTools(session).PlacePart("odd", 0, 1, 1);
        var line = new InspectionTools(session).InspectPlate(0).Split('\n').First(text => text.Contains("Remnant 0:"));
        var numbers = System.Text.RegularExpressions.Regex.Matches(line.Split(':')[1], @"[\d.]+")
            .Take(4).Select(match => double.Parse(match.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();

        var answer = tools.FillPlate(0, "square",
            area: new FillAreaInput { X = numbers[0], Y = numbers[1], Width = numbers[2], Length = numbers[3] });

        Assert.Contains("success", answer);
        Assert.DoesNotContain("Left out", answer);
        AssertValid();
    }

    [Fact]
    public void AnAreaIsClippedToTheWorkAreaAndRefusedOffIt()
    {
        Assert.Contains("success", tools.FillPlate(0, "square", area: new FillAreaInput { X = -50, Y = -50, Width = 500, Length = 500 }));
        AssertValid();

        var count = Plate.Parts.Count;
        foreach (var area in new[]
        {
            new FillAreaInput { X = 200, Y = 5, Width = 10, Length = 10 },
            new FillAreaInput { X = 5, Y = 5, Width = 0, Length = 10 },
            new FillAreaInput { X = 5, Y = 5, Width = 10, Length = -4 },
            new FillAreaInput { X = double.NaN, Y = 5, Width = 10, Length = 10 },
        })
            Assert.StartsWith("Error: ", tools.FillPlate(0, "square", area: area));
        Assert.Equal(count, Plate.Parts.Count);
    }
}
