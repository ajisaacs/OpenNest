using OpenNest.CommonLines;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>update_drawing and remove_drawing, and the nesting tools held to the rotation limits set.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpDrawingToolsTests
{
    private const string First = "1001 A01 PT01";
    private const string Second = "1001 A01 PT02";

    private readonly NestSession session = new();

    public McpDrawingToolsTests()
    {
        var input = new InputTools(session);
        input.CreateDrawing(First, "rectangle", 10, 20);
        input.CreateDrawing(Second, "rectangle", 5, 5);
        input.CreateDrawing("1001 A01 PT03", "rectangle", 6, 6);
        new SetupTools(session).CreatePlate(48, 96, 0.25, 0.5, 1);
    }

    private DrawingTools Drawings => new(session);

    private Plate Plate => session.Nest.Plates[0];

    [Fact]
    public void FieldsAreChangedAndListedOldToNew()
    {
        var drawing = session.GetDrawing(First);

        var answer = Drawings.UpdateDrawing(First, quantity: 12, priority: 3, cutFirst: true, allowCommonLine: true, formed: true,
            treadSide: TreadSide.Down, name: "1001 A01 PT09", customer: "Acme", rotationStart: 0, rotationEnd: 270, rotationStep: 90);

        Assert.StartsWith("Updated '1001 A01 PT09'", answer);
        Assert.Contains($"  Name: {First} -> 1001 A01 PT09", answer);
        Assert.Contains("  Customer: (none) -> Acme", answer);
        Assert.Contains("  Priority: 10 -> 3", answer);
        Assert.Contains("  Cut first: no -> yes", answer);
        Assert.Contains("  Tread side: Not set -> Down", answer);
        Assert.Equal(TreadSide.Down, drawing.TreadSide);
        Assert.Contains("  Rotation (degrees): any -> 0 to 270 in steps of 90", answer);
        Assert.Equal((12, 3, true, true, true),
            (drawing.Quantity.Required, drawing.Priority, drawing.CutFirst, drawing.AllowCommonLine, drawing.IsFormed));

        // Still found by its new name, in its old place.
        Assert.Contains(drawing, session.Nest.Drawings);
        Assert.Same(drawing, session.Nest.Drawings.First());
        Assert.Null(session.GetDrawing(First));

        var shown = Drawings.UpdateDrawing("1001 A01 PT09", quantity: 12);
        Assert.StartsWith("Nothing changed.", shown);
        Assert.Contains("  Required quantity: 12", shown);
        Assert.Contains("  Rotation (degrees): 0 to 270 in steps of 90 -> any", Drawings.UpdateDrawing("1001 A01 PT09", anyRotation: true));
    }

    [Fact]
    public void UnusableValuesChangeNothing()
    {
        var before = Drawings.UpdateDrawing(First);

        Assert.All(new[]
        {
            Drawings.UpdateDrawing(First, quantity: -1),
            Drawings.UpdateDrawing(First, quantity: 5, priority: 1000000),
            Drawings.UpdateDrawing(First, quantity: 5, name: Second),
            Drawings.UpdateDrawing(First, quantity: 5, name: " "),
            Drawings.UpdateDrawing(First, quantity: 5, rotationEnd: 90),
            Drawings.UpdateDrawing(First, quantity: 5, rotationStart: 0, rotationEnd: 90),
            Drawings.UpdateDrawing(First, quantity: 5, rotationStart: 90, rotationEnd: 0, rotationStep: 45),
            Drawings.UpdateDrawing(First, quantity: 5, rotationStart: 0, rotationEnd: 90, rotationStep: 0),
            Drawings.UpdateDrawing(First, quantity: 5, rotationStart: double.NaN),
            Drawings.UpdateDrawing(First, quantity: 5, allow180: true),
            Drawings.UpdateDrawing(First, quantity: 5, rotationStart: 0, anyRotation: true),
        }, answer =>
        {
            Assert.StartsWith("Error:", answer);
            Assert.EndsWith("Nothing changed.", answer);
        });
        Assert.StartsWith("Error: drawing 'missing' not found", Drawings.UpdateDrawing("missing", quantity: 1));
        session.Nest.Status = NestStatus.HasBeenCut;
        Assert.StartsWith("Error: this nest Has Been Cut", Drawings.UpdateDrawing(First, quantity: 5));
        Assert.StartsWith("Error: this nest Has Been Cut", Drawings.RemoveDrawing(Second));
        session.Nest.Status = NestStatus.Draft;
        Assert.Equal(before, Drawings.UpdateDrawing(First));
    }

    [Fact]
    public void NewLimitsCountThePlacedPartsOutsideThem()
    {
        new PartTools(session).PlacePart(First, 0, 1, 1, 90);

        Assert.Contains("1 placed part(s) lie outside", Drawings.UpdateDrawing(First, rotationStart: 0));
        Assert.DoesNotContain("lie outside", Drawings.UpdateDrawing(First, rotationStart: 270, allow180: true));
        Assert.Contains("270 only, or turned 180", new InspectionTools(session).InspectPlate(0));
        Assert.Equal(Angle.HalfPI, Plate.Parts[0].Rotation, 6);
    }

    [Fact]
    public void ADrawingWithPartsIsRemovedOnlyWithThem()
    {
        var parts = new PartTools(session);
        parts.PlacePart(First, 0, 1, 1);
        parts.PlacePart(Second, 0, 40, 1);

        Assert.StartsWith("Error: 1 plate(s) hold 1 part(s)", Drawings.RemoveDrawing(First));
        Assert.Equal(3, session.Nest.Drawings.Count);
        Assert.StartsWith("Removed drawing '1001 A01 PT03'; 2 drawing(s) left.", Drawings.RemoveDrawing("1001 A01 PT03"));
        Assert.StartsWith($"Removed drawing '{First}' and its 1 part(s) on 1 plate(s); 1", Drawings.RemoveDrawing(First, removeParts: true));
        Assert.Equal(Second, Assert.Single(Plate.Parts).BaseDrawing.Name);
        Assert.StartsWith("Error: drawing", Drawings.RemoveDrawing(First));
    }

    // Free to turn, a 10 x 20 part goes the way that places more; an L also nests in half-turned pairs.
    [Theory]
    [InlineData("rectangle", 0)]
    [InlineData("rectangle", 90)]
    [InlineData("l_shape", 0)]
    [InlineData("l_shape", 90)]
    public void TheNestingToolsKeepTheRotationLimits(string shape, double degrees)
    {
        const string name = "1001 A01 PT04";
        new InputTools(session).CreateDrawing(name, shape, 10, 20);
        Drawings.UpdateDrawing(name, rotationStart: degrees);
        var tools = new NestingTools(session);
        var nesting = new Dictionary<string, Func<string>>
        {
            ["fill_plate"] = () => tools.FillPlate(0, name),
            ["fill_plate of two"] = () => tools.FillPlate(0, name, 2),
            ["fill_plate remnants"] = () => tools.FillPlate(0, name, remnants: true),
            ["pack_plate"] = () => tools.PackPlate(0, McpItems.Of((name, 6))),
            ["autonest_plate"] = () => tools.AutoNestPlate(0, McpItems.Of((name, 6)), "Default"),
            ["autonest_job"] = () => tools.AutoNestJob(0, McpItems.Of((name, 6)), "Default"),
        };

        foreach (var (tool, nest) in nesting)
        {
            Plate.Parts.Clear();
            var answer = nest();
            Assert.True(Plate.Parts.Count > 0, $"{tool}: {answer}");
            Assert.All(Plate.Parts, part =>
                Assert.True(RotationIs(part, degrees), $"{tool}: a part at {Angle.ToDegrees(part.Rotation)}. {answer}"));
            Assert.Empty(NestLayoutCheck.EditViolations(Plate, Plate.Parts.ToList()));
            if (tool != "fill_plate of two")
                Assert.True(Plate.Parts.Count >= 6, $"{tool}: {answer}");
        }
    }

    private static bool RotationIs(Part part, double degrees) =>
        System.Math.Abs(System.Math.IEEERemainder(Angle.ToDegrees(part.Rotation) - degrees, 360)) < 1e-4;

    [Fact]
    public void TheNestsCommonLineUsageIsSet()
    {
        using var folder = new McpMachineFolder();
        var nests = new SessionNestTools(session, folder.Settings());

        Assert.Contains("  Common lines: off -> whenItAddsParts", nests.UpdateNest(commonLineUsage: "whenItAddsParts"));
        Assert.Equal(CommonLineUsage.WhenItAddsParts, session.Nest.CommonLineUsage);
        Assert.StartsWith("Error: unknown commonLineUsage", nests.UpdateNest(commonLineUsage: "sometimes"));
        Assert.StartsWith("Nothing changed", nests.UpdateNest(commonLineUsage: "whenitaddsparts"));
        Assert.Contains("-> off", nests.UpdateNest(commonLineUsage: "off"));
    }
}
