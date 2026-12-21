using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Estimating;
using OpenNest.Geometry;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests;

/// <summary>
/// A display-only part stays on its plate but is never counted, planned or timed
/// (docs/display-only-parts.md).
/// </summary>
public class DisplayOnlyPartTests
{
    [Fact]
    public void SetDisplayOnly_MovesThePartsCountOutOfAndBackIntoItsDrawingsQuantity()
    {
        var (nest, plate, part, _) = TwoPartPlate();
        plate.Quantity = 3;
        nest.UpdateDrawingQuantities();
        var drawing = part.BaseDrawing;
        Assert.Equal(3, drawing.Quantity.Nested);

        plate.SetDisplayOnly(part, true);
        Assert.True(part.DisplayOnly);
        Assert.Equal(0, drawing.Quantity.Nested);

        // Setting it again changes nothing.
        plate.SetDisplayOnly(part, true);
        Assert.Equal(0, drawing.Quantity.Nested);

        // Removing a display-only part takes nothing off the count.
        plate.Parts.Remove(part);
        Assert.Equal(0, drawing.Quantity.Nested);

        // Adding one back, still display only, adds nothing.
        plate.Parts.Add(part);
        Assert.Equal(0, drawing.Quantity.Nested);

        plate.SetDisplayOnly(part, false);
        Assert.Equal(3, drawing.Quantity.Nested);
    }

    [Fact]
    public void SetDisplayOnly_RefusesAPartOffThePlate()
    {
        var (_, plate, _, _) = TwoPartPlate();
        var stray = new Part(new Drawing("stray", ExplicitContourTests.Square(false)));

        Assert.Throws<ArgumentException>(() => plate.SetDisplayOnly(stray, true));
    }

    [Fact]
    public void UpdateDrawingQuantities_AndUtilization_LeaveDisplayOnlyPartsOut()
    {
        var (nest, plate, part, other) = TwoPartPlate();
        var before = plate.Utilization();
        plate.SetDisplayOnly(part, true);

        nest.UpdateDrawingQuantities();

        Assert.Equal(0, part.BaseDrawing.Quantity.Nested);
        Assert.Equal(1, other.BaseDrawing.Quantity.Nested);
        Assert.Equal(before / 2, plate.Utilization(), 9);
    }

    [Fact]
    public void Clone_KeepsTheFlag()
    {
        var part = new Part(new Drawing("a", ExplicitContourTests.Square(false))) { DisplayOnly = true };

        Assert.True(((Part)part.Clone()).DisplayOnly);
        Assert.True(part.CloneFor(part.BaseDrawing).DisplayOnly);
    }

    [Fact]
    public void CutParts_LeavesDisplayOnlyPartsOut()
    {
        var (_, plate, part, other) = TwoPartPlate();
        plate.SetDisplayOnly(part, true);

        Assert.Equal([other], plate.CutParts);
        Assert.False(part.IsProduced);
        Assert.True(other.IsProduced);
    }

    [Fact]
    public void PlanStamp_IsUnchangedWithoutTheFlag_AndGoesOutOfDateWhenItIsSet()
    {
        var (_, plate, part, _) = TwoPartPlate();
        var stamp = CuttingPlanStamp.Capture(plate, verified: true);

        Assert.True(stamp.Matches(plate));
        plate.SetDisplayOnly(part, true);
        Assert.False(stamp.Matches(plate));
        plate.SetDisplayOnly(part, false);
        Assert.True(stamp.Matches(plate));
    }

    [Fact]
    public void PlanCutting_PlansOnlyTheCutParts_AndApplyPutsDisplayOnlyPartsLast()
    {
        var (_, plate, part, other) = TwoPartPlate();
        plate.SetDisplayOnly(part, true);
        var program = part.Program;

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate,
            confirmedParameters: ExplicitContourTests.Parameters()));

        Assert.Equal(CuttingPlanStatus.Ready, result.Status);
        Assert.Single(result.ProposedOrder);
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        Assert.Equal([other, part], plate.Parts);
        Assert.Same(program, part.Program);
        Assert.False(part.HasManualLeadIns);
        Assert.True(other.HasManualLeadIns);
    }

    [Fact]
    public void PlanCutting_AppliesNothingOnAPlateOfOnlyDisplayOnlyParts()
    {
        var (_, plate, part, other) = TwoPartPlate();
        plate.SetDisplayOnly(part, true);
        plate.SetDisplayOnly(other, true);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate,
            confirmedParameters: ExplicitContourTests.Parameters()));

        Assert.Empty(result.ProposedOrder);
        Assert.False(part.HasManualLeadIns);
        Assert.False(other.HasManualLeadIns);
    }

    [Fact]
    public void Apply_IsStaleWhenAPartIsMadeDisplayOnlyAfterCapture()
    {
        var (_, plate, part, _) = TwoPartPlate();
        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate,
            confirmedParameters: ExplicitContourTests.Parameters()));
        Assert.Equal(CuttingPlanStatus.Ready, result.Status);

        plate.SetDisplayOnly(part, true);

        Assert.Equal(CuttingCommitStatus.Stale, CuttingPlanService.Apply([result]).Status);
    }

    [Fact]
    public void CutTime_LeavesDisplayOnlyPartsOut()
    {
        var (_, plate, part, other) = TwoPartPlate();
        var parameters = new CutParameters
        {
            Feedrate = 100,
            RapidTravelRate = 600,
            PierceTime = TimeSpan.FromSeconds(1),
            Units = Units.Inches,
        };
        var both = CutTimeAnalysis.ForPlate(plate, parameters).Plates[0];
        plate.SetDisplayOnly(part, true);

        var analysis = CutTimeAnalysis.ForPlate(plate, parameters).Plates[0];

        Assert.Equal(2, both.Parts.Count);
        Assert.Same(other, Assert.Single(analysis.Parts).Part);
        Assert.True(analysis.PerSheet.Total < both.PerSheet.Total);
    }

    [Fact]
    public void PrePostReview_StillReportsALockedLeadIntoADisplayOnlyPart()
    {
        var (plate, _, nested, nest) = PlanningCharacterizationTests.LockedHoleLeadFixture();
        plate.SetDisplayOnly(nested, true);

        var review = PostVerificationAnalyzer.Analyze(nest);

        var posted = Assert.Single(review.Findings, f => f.Kind == PostVerificationKind.FixedLead);
        Assert.Equal((2, 1), (posted.PartNumber, posted.OtherPartNumber));
        // The display-only part is never cut, so its place in the order is not a finding.
        Assert.DoesNotContain(review.Findings, f => f.Kind == PostVerificationKind.NestedCutOrder);
    }

    private static (Nest Nest, Plate Plate, Part Part, Part Other) TwoPartPlate()
    {
        var nest = new Nest();
        var first = new Drawing("first", ExplicitContourTests.Square(false));
        var second = new Drawing("second", ExplicitContourTests.Square(false));
        nest.Drawings.Add(first);
        nest.Drawings.Add(second);
        var plate = nest.CreatePlate();
        var part = new Part(first, new Vector(5, 5));
        var other = new Part(second, new Vector(30, 5));
        plate.Parts.Add(part);
        plate.Parts.Add(other);
        return (nest, plate, part, other);
    }
}
