using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// The rapid to a cut-off segment takes the safety raise when it is long, as any planned rapid does.
/// Cut-off programs are regenerated from their definitions, so the definition keeps the mark.
/// </summary>
public class CutOffSafetyRaiseTests
{
    [Fact]
    public void LongRapidToACutOffSegment_IsMarked_AndOutlivesRegenerationAndReload()
    {
        var (nest, plate, cutOff) = LineAcrossAPart();

        Apply(plate, 12, expectedRaises: 2);

        // The stub at the origin edge is beside the start point; the one past the part is not.
        Assert.Equal([false, true], Raises(plate, cutOff));
        Assert.Equal([false, true], cutOff.SafetyRaises);
        // That rapid and the one on to the part, from the cut-off's far end.
        Assert.Equal(2, CutSimulation.Build(plate, CutParameters.Default).Steps
            .Count(s => s.Kind == CutSimulationStepKind.Rapid && s.HeadRaised));

        plate.RegenerateCutOffs(new CutOffSettings());
        Assert.Equal([false, true], Raises(plate, cutOff));
        // The other cut direction writes the segments in the other order along the line.
        plate.RegenerateCutOffs(new CutOffSettings { CutDirection = CutDirection.TowardOrigin });
        Assert.Equal([false, true], Raises(plate, cutOff));
        plate.RegenerateCutOffs(new CutOffSettings());

        var copy = plate.CopyLayout();
        Assert.Equal([false, true], Raises(copy, copy.CutOffs[0]));
        using var stream = new MemoryStream();
        Assert.True(new NestWriter(nest).Write(stream));
        var loaded = new NestReader(new MemoryStream(stream.ToArray())).Read().Plates[0];
        Assert.Equal([false, true], Raises(loaded, loaded.CutOffs[0]));
        Assert.True(loaded.CuttingPlan.Matches(loaded));
    }

    [Fact]
    public void Replanning_DropsTheRaisesOfTheEarlierPlan()
    {
        var (_, plate, cutOff) = LineAcrossAPart();
        Apply(plate, 12, expectedRaises: 2);

        // Planning again with the same settings changes nothing.
        Apply(plate, 12, expectedRaises: 2);
        Assert.Equal([false, true], Raises(plate, cutOff));

        Apply(plate, 0, expectedRaises: 0);
        Assert.Equal([false, false], Raises(plate, cutOff));
        Assert.Empty(cutOff.SafetyRaises);
        Assert.False(HeadRaise.IsMarked(cutOff.Drawing.Program));
    }

    [Fact]
    public void Regeneration_WithAnotherSegmentCount_RaisesToEverySegment()
    {
        var (_, plate, cutOff) = LineAcrossAPart();
        Apply(plate, 12, expectedRaises: 2);

        plate.Parts.Remove(plate.Parts.Single(p => !p.BaseDrawing.IsCutOff));
        plate.RegenerateCutOffs(new CutOffSettings());

        Assert.Equal([true], Raises(plate, cutOff));
    }

    [Fact]
    public void HeadLockedSegment_CanBeReversedAndRaisedTogether()
    {
        var plate = new Plate(new Size(60, 120));
        var cutOff = new CutOff(new Vector(40, 0), CutOffAxis.Vertical) { HeadLockOvercut = 1.5 };
        plate.CutOffs.Add(cutOff);
        plate.RegenerateCutOffs(new CutOffSettings());

        PlanFrom(new Vector(80, 60));
        Assert.True(cutOff.FarEdgeFirst);
        Check(farEdge: true);

        // Cut the other way back from the raised far-edge form.
        PlanFrom(new Vector(80, 0));
        Assert.False(cutOff.FarEdgeFirst);
        Check(farEdge: false);

        void PlanFrom(Vector start)
        {
            var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, startPoint: start,
                confirmedParameters: Parameters(12)));
            Assert.Equal(CuttingPlanStatus.Ready, result.Status);
            Assert.Equal(1, result.LongRapidRaises);
            Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        }

        void Check(bool farEdge)
        {
            for (var pass = 0; pass < 2; pass++)
            {
                var program = Assert.Single(plate.Parts).Program;
                Assert.True(HeadRaise.IsSafetyMarker(program.Codes[0]));
                Assert.Single(program.Codes, HeadRaise.IsMarker);
                Assert.Equal(farEdge, CutOff.StartsAtFarEdge(program));
                plate.RegenerateCutOffs(new CutOffSettings());
            }
        }
    }

    [Fact]
    public void HalfTurn_KeepsTheRaiseOnItsSegment()
    {
        var (_, plate, cutOff) = LineAcrossAPart();
        Apply(plate, 12, expectedRaises: 2);

        plate.Rotate180();

        Assert.Equal([true, false], cutOff.SafetyRaises);
        Assert.Equal([true, false], Raises(plate, cutOff));
    }

    [Fact]
    public void ClearCutOffRaises_LeavesOnlyTheCuts()
    {
        var (_, plate, cutOff) = LineAcrossAPart();
        Apply(plate, 12, expectedRaises: 2);
        var order = plate.Parts.ToList();

        plate.ClearCutOffRaises();

        Assert.Equal(order, plate.Parts);
        Assert.Empty(cutOff.SafetyRaises);
        Assert.False(HeadRaise.IsMarked(cutOff.Drawing.Program));
        Assert.Equal([false, false], Raises(plate, cutOff));
        Assert.Equal(2, CutOffSegments.Of(plate, cutOff).Count);
    }

    // The kept order must cross the wall from the left square to the cut-off. A long rapid there is
    // made head-up, so the crossing is a raise; a head-down one stays a violation.
    [Theory]
    [InlineData(12, CuttingPlanStatus.Ready, 1)]
    [InlineData(40, CuttingPlanStatus.BestEffort, 0)]
    public void SafestRoute_ALongRapidToACutOffOverACutPart_IsARaise(double distance, CuttingPlanStatus status, int raises)
    {
        var plate = new Plate(new Size(40, 40));
        plate.Parts.Add(new Part(new Drawing("wall", LeadPathValidationTests.Rectangle(0, 0, 2, 22)), new Vector(5, 1)));
        plate.Parts.Add(new Part(new Drawing("left", LeadPathValidationTests.Rectangle(0, 0, 2, 2)), new Vector(1, 11)));
        plate.CutOffs.Add(new CutOff(new Vector(12, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());

        var result = Plan(plate, distance).Plates[0].Result;

        Assert.Equal(status, result.Status);
        Assert.Equal(raises, result.HeadRaises);
    }

    [Fact]
    public void FailedApply_RestoresEveryCutOff()
    {
        var plate = new Plate(new Size(30, 60));
        foreach (var x in new[] { 20, 45 })
            plate.CutOffs.Add(new CutOff(new Vector(x, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        var first = plate.CutOffs[0];
        var whole = first.Drawing.Program;
        var result = Plan(plate, 12).Plates[0].Result;
        Assert.Equal(2, result.LongRapidRaises);
        var installs = 0;

        var commit = CuttingPlanService.Apply([result], default, (_, _) =>
        {
            if (installs++ == 1)
                throw new InvalidOperationException("second cut-off");
        });

        Assert.Equal(CuttingCommitStatus.Failed, commit.Status);
        Assert.Empty(first.SafetyRaises);
        Assert.Same(whole, first.Drawing.Program);
        Assert.All(plate.Parts, part => Assert.False(HeadRaise.IsMarked(part.Program)));
    }

    private static void Apply(Plate plate, double distance, int expectedRaises)
    {
        var proposal = Plan(plate, distance);
        Assert.True(proposal.Plates[0].IsReady, string.Join("\n", proposal.Describe("in")));
        Assert.Equal(expectedRaises, proposal.Plates[0].Result.LongRapidRaises);
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
    }

    private static CuttingPlanProposal Plan(Plate plate, double distance) =>
        CuttingPlanBatch.Capture([plate], Parameters(distance), preservePartOrder: true).Plan();

    private static bool[] Raises(Plate plate, CutOff cutOff) => CutOffSegments.Of(plate, cutOff)
        .Select(segment => HeadRaise.IsMarked(segment.Part.Program)).ToArray();

    // A line at X = 5 through a 10 x 20 part: a stub below it and one above it, both cut before it.
    private static (Nest Nest, Plate Plate, CutOff CutOff) LineAcrossAPart()
    {
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(30, 60);
        var drawing = new Drawing("part", LeadPathValidationTests.Rectangle(0, 0, 10, 20));
        nest.Drawings.Add(drawing);
        plate.Parts.Add(new Part(drawing, new Vector(1, 3)));
        var cutOff = new CutOff(new Vector(5, 0), CutOffAxis.Vertical);
        plate.CutOffs.Add(cutOff);
        plate.RegenerateCutOffs(new CutOffSettings());
        var segments = CutOffSegments.Of(plate, cutOff).Select(s => s.Part);
        plate.Parts.Reorder([.. segments, plate.Parts.Single(p => !p.BaseDrawing.IsCutOff)]);
        return (nest, plate, cutOff);
    }

    private static CuttingParameters Parameters(double distance)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.LongRapidRaiseDistance = distance;
        return parameters;
    }
}
