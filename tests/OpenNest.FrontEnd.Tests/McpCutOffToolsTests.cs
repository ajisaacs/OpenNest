using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>auto_cutoffs, add_cutoff and remove_cutoffs, and how inspect_plate lists cut-offs.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpCutOffToolsTests : IDisposable
{
    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public void Dispose() => folder.Dispose();

    private CutOffTools CutOffs() => new(session, folder.Settings());

    private Plate PlateWithSquares(params Vector[] corners)
    {
        if (session.Nest.Drawings.Count == 0)
            new InputTools(session).CreateDrawing("1001 A01 PT01", "rectangle", 10, 10);
        new SetupTools(session).CreatePlate(48, 96, 0.25, 0.5, 1);
        var plate = session.Nest.Plates[^1];
        foreach (var corner in corners)
            plate.Parts.Add(new Part(session.Nest.Drawings.Single(), corner));
        return plate;
    }

    [Fact]
    public void AutomaticCutOffsAreReportedThenAddedOnce()
    {
        var plate = PlateWithSquares(new Vector(1, 1), new Vector(50, 1));
        var empty = PlateWithSquares();

        Assert.StartsWith("Dry run:", CutOffs().AutoCutOffs(dryRun: true));
        Assert.Empty(plate.CutOffs);

        var added = CutOffs().AutoCutOffs();
        Assert.StartsWith("Added", added);
        Assert.Contains("Plate 0:", added);
        Assert.Contains("vertical at X", added);
        Assert.NotEmpty(plate.CutOffs);
        Assert.Empty(empty.CutOffs);
        Assert.Contains(plate.Parts, part => part.BaseDrawing.IsCutOff);

        var count = plate.CutOffs.Count;
        Assert.StartsWith("No new cut-offs", CutOffs().AutoCutOffs(0));
        Assert.Equal(count, plate.CutOffs.Count);
    }

    [Fact]
    public void ARefusedAutomaticPlanChangesNoPlate()
    {
        var plate = PlateWithSquares(new Vector(1, 1), new Vector(50, 1));
        var outlined = PlateWithSquares();
        outlined.Outline = new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(96, 0), new Vector(96, 24), new Vector(48, 24), new Vector(48, 48), new Vector(0, 48),
        });
        outlined.Parts.Add(new Part(session.Nest.Drawings.Single(), new Vector(2, 2)));

        Assert.StartsWith("Error: plate 1:", CutOffs().AutoCutOffs());
        Assert.StartsWith("Error:", CutOffs().AutoCutOffs(0, spacing: -1));
        Assert.StartsWith("Error:", CutOffs().AutoCutOffs(0, spacing: double.NaN));
        Assert.StartsWith("Error:", CutOffs().AutoCutOffs(0, headLockOvercut: -1));
        Assert.StartsWith("Error: plate 7", CutOffs().AutoCutOffs(7));
        Assert.Empty(plate.CutOffs);
        Assert.Empty(outlined.CutOffs);
    }

    [Fact]
    public void AManualCutOffStopsAtTheFirstCrossingAndCanBeRemoved()
    {
        var plate = PlateWithSquares(new Vector(1, 1));

        Assert.StartsWith("Added cut-off 0 to plate 0: horizontal at Y 30", CutOffs().AddCutOff(0, "horizontal", 30));
        Assert.StartsWith("Added cut-off 1 to plate 0: vertical at X 20, from edge to 30", CutOffs().AddCutOff(0, "vertical", 20));
        Assert.StartsWith("Added cut-off 2", CutOffs().AddCutOff(0, "vertical", 40, fullLength: true, headLockOvercut: 1.5));
        Assert.StartsWith("Added cut-off 3", CutOffs().AddCutOff(0, "vertical", 60, 5, 25));
        Assert.Equal((5d, 25d), (plate.CutOffs[3].StartLimit, plate.CutOffs[3].EndLimit));
        Assert.Equal(1.5, plate.CutOffs[2].HeadLockOvercut);
        Assert.Null(plate.CutOffs[2].EndLimit);

        var inspected = new InspectionTools(session).InspectPlate(0, includeParts: true);
        Assert.Contains("  Parts: 1" + Environment.NewLine, inspected);
        Assert.Contains("  Cut-offs: 4", inspected);
        Assert.Contains("    [1] vertical at X 20, from edge to 30, cut 0 to 30", inspected);
        Assert.Contains("(cut-off piece)", inspected);

        Assert.StartsWith("Error:", CutOffs().RemoveCutOffs(0));
        Assert.StartsWith("Error:", CutOffs().RemoveCutOffs(0, [4]));
        Assert.StartsWith("Removed 2 cut-off(s) from plate 0; 2 left.", CutOffs().RemoveCutOffs(0, [0, 3]));
        Assert.All(plate.CutOffs, cutOff => Assert.Equal(CutOffAxis.Vertical, cutOff.Axis));
        Assert.StartsWith("Removed 2", CutOffs().RemoveCutOffs(0, all: true));
        Assert.Single(plate.Parts);
    }

    [Theory]
    [InlineData("vertical", 0d, null, null)]
    [InlineData("vertical", 96d, null, null)]
    [InlineData("horizontal", 50d, null, null)]
    [InlineData("vertical", double.NaN, null, null)]
    [InlineData("vertical", 20d, 10d, 5d)]
    [InlineData("vertical", 20d, null, 60d)]
    [InlineData("vertical", 20d, double.NaN, null)]
    [InlineData("diagonal", 20d, null, null)]
    [InlineData("vertical", 40d, null, null)] // On an existing cut-off.
    [InlineData("vertical", 5d, 2d, 8d)] // Wholly inside the part.
    public void AnUnusableCutOffIsRefused(string axis, double position, double? start, double? end)
    {
        var plate = PlateWithSquares(new Vector(1, 1));
        CutOffs().AddCutOff(0, "vertical", 40);

        Assert.StartsWith("Error:", CutOffs().AddCutOff(0, axis, position, start, end));
        Assert.Single(plate.CutOffs);
    }

    [Fact]
    public void TheMachinesClearanceIsUsed_AndACutNestIsRefused()
    {
        var machine = McpMachineFolder.Fiber();
        machine.Materials[0].Thicknesses[0].CutOff = new CutOffConfig { PartClearance = 0.4, MinSegmentLength = 0.5 };
        folder.Save(machine);
        new SessionNestTools(session, folder.Settings()).NewNest("Mild Steel", "A36", 0.25);
        var plate = PlateWithSquares(new Vector(1, 1));

        CutOffs().AddCutOff(0, "vertical", 5);
        Assert.Equal(0.4, plate.CutOffSettings.PartClearance);

        session.Nest.Status = NestStatus.HasBeenCut;
        Assert.All(new[]
        {
            CutOffs().AutoCutOffs(), CutOffs().AddCutOff(0, "vertical", 30), CutOffs().RemoveCutOffs(0, all: true),
        }, answer => Assert.StartsWith("Error: this nest Has Been Cut", answer));
        Assert.Single(plate.CutOffs);
    }

    [Fact]
    public void ACutOffPutsAnAppliedPlanOutOfDateAndDropsAPendingOne()
    {
        folder.Save(McpMachineFolder.Fiber());
        new SessionNestTools(session, folder.Settings()).NewNest("Mild Steel", "A36", 0.25);
        var plate = PlateWithSquares(new Vector(10, 10));
        var cutting = new CuttingTools(session, folder.Settings());
        cutting.PlanCutting();
        Assert.StartsWith("Applied", cutting.ApplyCuttingPlan());
        Assert.Equal(PlatePlanState.Ready, PlatePlanStatus.Of(plate).State);
        cutting.PlanCutting();

        Assert.Contains("Dropped the pending cutting plan", CutOffs().AddCutOff(0, "vertical", 40));

        Assert.Equal(PlatePlanState.OutOfDate, PlatePlanStatus.Of(plate).State);
        Assert.StartsWith("Error: no cutting plan", cutting.ApplyCuttingPlan());
    }
}
