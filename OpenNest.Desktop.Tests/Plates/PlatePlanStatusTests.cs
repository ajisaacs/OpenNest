using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.CutOffs;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Plates;

public class PlatePlanStatusTests
{
    private static CuttingParameters Parameters() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        ExternalLeadOut = new NoLeadOut(),
        InternalLeadOut = new NoLeadOut(),
        PierceClearance = 0.05,
    };

    private static void Plan(Plate plate)
    {
        var proposal = CuttingPlanBatch.Capture([plate], Parameters(), preservePartOrder: false).Plan();
        Assert.True(proposal.CanApply);
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
    }

    /// <summary>Two squares, the second turned a quarter about its center so a rotation is saved.</summary>
    private static Nest Planned()
    {
        var nest = TestNests.TwoSquares();
        var plate = nest.Plates[0];
        plate.Parts[1].Rotate(System.Math.PI / 2, new Vector(25, 5));
        Plan(plate);
        return nest;
    }

    private static PlatePlanState State(Plate plate) => PlatePlanStatus.Of(plate).State;

    private static Nest Reload(Nest nest)
    {
        using var stream = new MemoryStream(new Document { Nest = nest }.Serialize());
        return new NestReader(stream).Read();
    }

    [Fact]
    public void UnplannedPlate_IsNotPlannedWithNoBadge()
    {
        var status = PlatePlanStatus.Of(TestNests.TwoSquares().Plates[0]);

        Assert.Equal(PlatePlanState.NotPlanned, status.State);
        Assert.Equal("Plan: none", status.Text);
        Assert.Equal(string.Empty, status.Badge);
        Assert.False(status.NeedsAttention);
        Assert.Equal(PlatePlanState.NotPlanned, PlatePlanStatus.Of(null).State);
    }

    [Fact]
    public void AppliedPlan_IsReady()
    {
        var plate = Planned().Plates[0];

        var status = PlatePlanStatus.Of(plate);

        Assert.Equal(PlatePlanState.Ready, status.State);
        Assert.Equal("Plan: ready", status.Text);
        Assert.Equal("Planned", status.Badge);
        Assert.True(plate.CuttingPlan.Verified);
    }

    [Fact]
    public void UnverifiedStamp_IsUnverified()
    {
        var plate = Planned().Plates[0];
        plate.CuttingPlan = plate.CuttingPlan with { Verified = false };

        Assert.Equal(PlatePlanState.Unverified, State(plate));
        Assert.Equal("Unverified", PlatePlanStatus.Of(plate).Badge);
    }

    [Fact]
    public void MovingAPart_MakesThePlanOutOfDate_AndMovingItBackRestoresIt()
    {
        var plate = Planned().Plates[0];

        plate.Parts[0].Offset(0.5, 0);
        var status = PlatePlanStatus.Of(plate);

        Assert.Equal(PlatePlanState.OutOfDate, status.State);
        Assert.Equal("Plan: out of date", status.Text);
        Assert.True(status.NeedsAttention);

        plate.Parts[0].Offset(-0.5, 0);
        Assert.Equal(PlatePlanState.Ready, State(plate));
    }

    [Fact]
    public void RotatingAddingRemovingOrResequencing_MakesThePlanOutOfDate()
    {
        var rotated = Planned().Plates[0];
        rotated.Parts[0].Rotate(System.Math.PI / 2, rotated.Parts[0].BoundingBox.Center);
        Assert.Equal(PlatePlanState.OutOfDate, State(rotated));

        var added = Planned().Plates[0];
        var extra = new Part(added.Parts[0].BaseDrawing);
        extra.Offset(new Vector(0, 40));
        added.Parts.Add(extra);
        Assert.Equal(PlatePlanState.OutOfDate, State(added));

        var removed = Planned().Plates[0];
        removed.Parts.RemoveAt(1);
        Assert.Equal(PlatePlanState.OutOfDate, State(removed));

        var resequenced = Planned().Plates[0];
        var first = resequenced.Parts[0];
        resequenced.Parts.RemoveAt(0);
        resequenced.Parts.Add(first);
        Assert.Equal(PlatePlanState.OutOfDate, State(resequenced));

        var resized = Planned().Plates[0];
        resized.Size = new Size(60, 96);
        Assert.Equal(PlatePlanState.OutOfDate, State(resized));
    }

    [Fact]
    public void RemovingOneLeadIn_IsOutOfDate_ClearingThemAll_IsNotPlanned()
    {
        var plate = Planned().Plates[0];

        plate.Parts[0].RemoveLeadIns();
        Assert.Equal(PlatePlanState.OutOfDate, State(plate));

        plate.Parts[1].RemoveLeadIns();
        Assert.Equal(PlatePlanState.NotPlanned, State(plate));
    }

    [Fact]
    public void LeadInsWithoutAStamp_AreNotPlanned_AndTheTipCountsThem()
    {
        var plate = Planned().Plates[0];
        plate.CuttingPlan = null;

        var status = PlatePlanStatus.Of(plate);

        Assert.Equal(PlatePlanState.NotPlanned, status.State);
        Assert.Equal("2 of 2 parts have lead-ins, but Plan Cutting has not been applied to this plate.", status.ToolTip);
    }

    [Fact]
    public void SaveAndReload_KeepsAReadyPlanReady_AndAMovedOneOutOfDate()
    {
        var nest = Planned();

        var reloaded = Reload(nest);
        Assert.Equal(nest.Plates[0].CuttingPlan, reloaded.Plates[0].CuttingPlan);
        Assert.Equal(PlatePlanState.Ready, State(reloaded.Plates[0]));

        nest.Plates[0].Parts[1].Offset(1, 1);
        Assert.Equal(PlatePlanState.OutOfDate, State(Reload(nest).Plates[0]));

        nest.Plates[0].CuttingPlan = nest.Plates[0].CuttingPlan with { Verified = false };
        Assert.Equal(PlatePlanState.OutOfDate, State(Reload(nest).Plates[0]));
        nest.Plates[0].Parts[1].Offset(-1, -1);
        Assert.Equal(PlatePlanState.Unverified, State(Reload(nest).Plates[0]));
    }

    [Fact]
    public void RenamingADrawing_KeepsThePlanReady()
    {
        var plate = Planned().Plates[0];

        plate.Parts[0].BaseDrawing.Name = "renamed";

        Assert.Equal(PlatePlanState.Ready, State(plate));
    }

    [Fact]
    public void ClearedThenHandPlacedLeadIns_AreNotPlanned()
    {
        var plate = Planned().Plates[0];

        AppliedCuttingWork.Clear([plate]);
        Assert.Null(plate.CuttingPlan);
        foreach (var part in plate.Parts)
            part.ApplyLeadIns(Parameters(), Vector.Zero);

        Assert.All(plate.Parts, part => Assert.True(part.HasManualLeadIns));
        Assert.Equal(PlatePlanState.NotPlanned, State(plate));
    }

    [Fact]
    public void CutOffsAndCommonLines_SurviveSaveAndReload()
    {
        var nest = TestNests.TwoSquares();
        var plate = nest.Plates[0];
        plate.CutOffs.Add(new CutOff(new Vector(15, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(0, 30), CutOffAxis.Horizontal) { StartLimit = 2, EndLimit = 40 });
        plate.RegenerateCutOffs(new CutOffSettings());
        Plan(plate);
        Assert.Contains(plate.Parts, part => part.BaseDrawing.IsCutOff);
        // Stamped directly: the fingerprint must round-trip groups as the file saves them.
        plate.CommonLines.Add(new CommonLineGroup([plate.Parts.First(p => !p.BaseDrawing.IsCutOff),
            plate.Parts.Last(p => !p.BaseDrawing.IsCutOff)], 0.01));
        plate.CuttingPlan = CuttingPlanStamp.Capture(plate, true);

        var reloaded = Reload(nest).Plates[0];

        Assert.Equal(PlatePlanState.Ready, State(reloaded));
        reloaded.CutOffs[0].Position = new Vector(16, 0);
        Assert.Equal(PlatePlanState.OutOfDate, State(reloaded));
    }

    [Fact]
    public void FileWithoutAPlan_LoadsNotPlanned()
    {
        var nest = TestNests.TwoSquares();

        var reloaded = Reload(nest);

        Assert.Null(reloaded.Plates[0].CuttingPlan);
        Assert.Equal(PlatePlanState.NotPlanned, State(reloaded.Plates[0]));
    }

    [Fact]
    public void CopyLayout_KeepsTheStamp()
    {
        var plate = Planned().Plates[0];

        var copy = plate.CopyLayout();

        Assert.Equal(PlatePlanState.Ready, State(copy));
    }

    [Fact]
    public void UndoAndRedo_FollowThePlanAndTheMoveAfterIt()
    {
        var document = new Document { Nest = TestNests.TwoSquares() };
        var recorder = new NestUndoRecorder(document);
        recorder.Reset();
        PlatePlanState Current() => State(document.Nest.Plates[0]);

        recorder.RecordChange("Plan Cutting", () => Plan(document.Nest.Plates[0]));
        recorder.RecordChange("Move", () => document.Nest.Plates[0].Parts[0].Offset(2, 0));
        Assert.Equal(PlatePlanState.OutOfDate, Current());

        recorder.Undo();
        Assert.Equal(PlatePlanState.Ready, Current());
        recorder.Undo();
        Assert.Equal(PlatePlanState.NotPlanned, Current());
        recorder.Redo();
        Assert.Equal(PlatePlanState.Ready, Current());
        recorder.Redo();
        Assert.Equal(PlatePlanState.OutOfDate, Current());
    }
}
