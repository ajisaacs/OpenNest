using OpenNest.CNC;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>check_nest: Validate Nest's findings, the plan status and the quantities, with nothing changed.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpCheckNestTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public McpCheckNestTests()
    {
        folder.Save(McpMachineFolder.Fiber());
        new SessionNestTools(session, folder.Settings()).NewNest("Mild Steel", "A36", 0.25);
        new InputTools(session).CreateDrawing("1001 A01 PT01", "rectangle", 10, 10);
        AddPlate(new Vector(10, 10));
    }

    public void Dispose() => folder.Dispose();

    private Drawing Square => session.Nest.Drawings.Single();

    private Plate AddPlate(params Vector[] corners)
    {
        new SetupTools(session).CreatePlate(48, 96);
        var plate = session.Nest.Plates[^1];
        foreach (var corner in corners)
            plate.Parts.Add(new Part(Square, corner));
        return plate;
    }

    private string Check(int plateIndex = -1) => new ValidationTools(session).CheckNest(plateIndex);

    [Fact]
    public void APlannedNestIsClear_WithItsPlanAndQuantities()
    {
        var cutting = new CuttingTools(session, folder.Settings());
        cutting.PlanCutting();
        cutting.ApplyCuttingPlan();
        Square.Quantity.Required = 3;

        var report = Check();

        Assert.StartsWith("Result: no warnings.", report);
        Assert.Contains("Overlap: 0 warning(s).", report);
        Assert.Contains("  Plate 1 (plateIndex 0): Plan: ready", report);
        Assert.Contains("  1001 A01 PT01: required 3, nested 1 (2 short)", report);
        Assert.Contains("Left to post_nest", report);

        session.Nest.Plates[0].Parts[0].Offset(1, 0);
        Assert.Contains("Plan: out of date", Check());
    }

    [Fact]
    public void OnePlateIsCheckedOnItsOwn_NumberedAsInTheNest()
    {
        AddPlate(new Vector(20, 20), new Vector(25, 25));

        var second = Check(1);
        Assert.StartsWith("Result: ", second);
        Assert.Contains("Plate 2, part 1, other part 2: Overlap:", second);
        Assert.DoesNotContain("Plate 1", second);
        Assert.DoesNotContain("Overlap:", Check(0).Replace("Overlap: 0 warning(s)", ""));
        Assert.Contains("Plate 2, part 1, other part 2: Overlap:", Check());
        Assert.DoesNotContain(Check().Split('\n'), line => line.StartsWith("Error:"));
    }

    [Fact]
    public void AnIncompleteCheckIsNeverClear()
    {
        var empty = new Drawing("1001 A01 PT02", new Program());
        session.Nest.Drawings.Add(empty);
        session.Nest.Plates[0].Parts.Add(new Part(empty, new Vector(40, 10)));

        var report = Check();

        Assert.StartsWith("Result: INCOMPLETE, not clear", report);
        Assert.Contains("verification incomplete", report);
    }

    [Fact]
    public void NothingToCheckIsRefused_AndACheckCanBeCanceled()
    {
        AddPlate();
        Assert.StartsWith("Error: plate 1 has no parts", Check(1));
        Assert.StartsWith("Error: plate 5 not found", Check(5));
        Assert.Throws<OperationCanceledException>(() =>
            new ValidationTools(session).CheckNest(cancellationToken: new CancellationToken(canceled: true)));
    }
}
