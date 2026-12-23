using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>Every tool that adds or removes parts trims the plate's cut-offs around what is left on it.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpCutOffTrimTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public McpCutOffTrimTests()
    {
        folder.Save(McpMachineFolder.Fiber());
        new SessionNestTools(session, folder.Settings()).NewNest("Mild Steel", "A36", 0.25);
        new InputTools(session).CreateDrawing("square", "rectangle", 10, 10);
        session.Nest.Plates.Add(new Plate(48, 96) { PartSpacing = 0.25 });
    }

    public void Dispose() => folder.Dispose();

    private Plate Plate => session.Nest.Plates[0];

    private CuttingTools Cutting() => new(session, folder.Settings());

    private void PlacePartAndCutOff()
    {
        Assert.StartsWith("Placed", new PartTools(session).PlacePart("square", 0, 2, 2));
        Assert.StartsWith("Added cut-off 0", new CutOffTools(session, folder.Settings()).AddCutOff(0, "vertical", 40));
    }

    private void AssertTrimmed()
    {
        var report = PostVerificationAnalyzer.Analyze(session.Nest);
        Assert.DoesNotContain(report.Findings, finding => finding.Kind is PostVerificationKind.CutOffCrossing
            or PostVerificationKind.Overlap or PostVerificationKind.PartSpacing);
    }

    public static TheoryData<string> Fills => new() { "area", "plate", "remnants", "pack" };

    [Theory]
    [MemberData(nameof(Fills))]
    public void AFillTrimsTheCutOffsAndDropsAPendingPlan(string fill)
    {
        PlacePartAndCutOff();
        Assert.Contains("Ready to apply", Cutting().PlanCutting());
        var tools = new NestingTools(session);

        var answer = fill switch
        {
            "area" => tools.FillPlate(0, "square", area: new FillAreaInput { X = 20, Y = 5, Width = 40, Length = 60 }),
            "plate" => tools.FillPlate(0, "square"),
            "remnants" => tools.FillPlate(0, "square", remnants: true),
            _ => tools.PackPlate(0, McpItems.Of(("square", 20))),
        };

        Assert.True(Plate.Parts.Count(part => !part.BaseDrawing.IsCutOff) > 1, answer);
        AssertTrimmed();
        Assert.Contains("Dropped the pending cutting plan", answer);
        Assert.StartsWith("Error: no cutting plan", Cutting().ApplyCuttingPlan());
    }

    [Fact]
    public void CheckNestWarnsOfACutOffLeftThroughAPart()
    {
        PlacePartAndCutOff();
        Plate.Parts.Add(new Part(session.Nest.Drawings.Single(), new Vector(35, 20)));

        Assert.Contains("CutOffCrossing", new ValidationTools(session).CheckNest());
    }

    [Fact]
    public void ClearingAPlateKeepsItsCutOffsCutWhole()
    {
        PlacePartAndCutOff();
        new CutOffTools(session, folder.Settings()).AddCutOff(0, "vertical", 5);
        Cutting().PlanCutting();

        var answer = new SetupTools(session).ClearPlate(0);

        Assert.StartsWith("Cleared plate 0: removed 1 parts", answer);
        Assert.Contains("2 cut-off(s) kept", answer);
        Assert.Contains("Dropped the pending cutting plan", answer);
        Assert.Contains("[0] vertical at X 40, from edge to edge, cut 0 to 48", new InspectionTools(session).InspectPlate(0));
        Assert.Contains("[1] vertical at X 5, from edge to edge, cut 0 to 48", new InspectionTools(session).InspectPlate(0));
        Assert.Contains("cutoff definitions", new SetupTools(session).DeletePlate(0));
        Assert.Contains("cutoff definitions", new OutputTools(session).SetPlateOutline(0));
        Assert.StartsWith("Error: no occupied plates", Cutting().PlanCutting());
    }

    [Fact]
    public void AutonestPlateRefusesAPlateWithCutOffs()
    {
        new CutOffTools(session, folder.Settings()).AddCutOff(0, "vertical", 40);

        var answer = new NestingTools(session).AutoNestPlate(0, McpItems.Of(("square", 2)), "Rectangles");

        Assert.StartsWith("Error:", answer);
        Assert.Contains("remove_cutoffs", answer);
        Assert.DoesNotContain(Plate.Parts, part => !part.BaseDrawing.IsCutOff);
        Assert.Single(Plate.CutOffs);
    }
}
