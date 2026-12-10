using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// Plan Cutting marks every rapid it plans that is longer than
/// <see cref="CuttingParameters.LongRapidRaiseDistance"/> for the safety raise; posts follow the marks.
/// </summary>
public class LongRapidRaisePlanningTests
{
    [Fact]
    public void LongRapid_IsMarkedForTheSafetyRaise()
    {
        var plate = FarApartPlate();

        var proposal = CuttingPlanBatch.Capture([plate], Parameters(12), preservePartOrder: false).Plan();
        var result = proposal.Plates[0].Result;

        Assert.True(proposal.Plates[0].IsReady, string.Join("\n", proposal.Describe("in")));
        Assert.Equal(1, result.LongRapidRaises);
        Assert.Equal(0, result.HeadRaises);
        var far = result.ProposedOrder.Single(p => p.SourcePart == plate.Parts[1]).CopyProgram();
        var marker = far.Codes.FindIndex(HeadRaise.IsMarker);
        Assert.True(HeadRaise.IsSafetyMarker(far.Codes[marker]));
        Assert.IsType<RapidMove>(far.Codes[marker + 1]);
        Assert.False(HeadRaise.IsMarked(result.ProposedOrder.Single(p => p.SourcePart == plate.Parts[0]).CopyProgram()));
        Assert.Contains(proposal.Describe("in"), line => line.Contains("1 rapid longer than 12 in takes the safety head raise"));

        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        // The estimate and the simulator see it as head-raised travel.
        var simulation = CutSimulation.Build(plate, CutParameters.Default);
        Assert.Single(simulation.Steps, s => s.Kind == CutSimulationStepKind.Rapid && s.HeadRaised);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)]
    public void NoRapidLongerThanTheDistance_IsMarked(double distance)
    {
        var plate = FarApartPlate();

        var result = CuttingPlanBatch.Capture([plate], Parameters(distance), preservePartOrder: false).Plan().Plates[0].Result;

        Assert.Equal(0, result.LongRapidRaises);
        Assert.All(result.ProposedOrder, p => Assert.False(HeadRaise.IsMarked(p.CopyProgram())));
    }

    [Fact]
    public void ARaiseOverCutParts_ThatIsLong_BecomesTheSafetyRaise()
    {
        // The kept order must cross the wall from the left square to the right one: a raise over
        // cut parts, here also longer than the distance.
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(40, 40);
        plate.Parts.Add(new Part(new Drawing("wall", LeadPathValidationTests.Rectangle(0, 0, 2, 22)), new Vector(5, 1)));
        plate.Parts.Add(new Part(new Drawing("left", LeadPathValidationTests.Rectangle(0, 0, 2, 2)), new Vector(1, 11)));
        plate.Parts.Add(new Part(new Drawing("right", LeadPathValidationTests.Rectangle(0, 0, 2, 2)), new Vector(9, 11)));

        var result = CuttingPlanBatch.Capture([plate], Parameters(6), preservePartOrder: true).Plan().Plates[0].Result;

        Assert.Equal(1, result.HeadRaises);
        var right = result.ProposedOrder[2].CopyProgram().Codes;
        Assert.Single(right, HeadRaise.IsMarker);
        Assert.Single(right, HeadRaise.IsSafetyMarker);
    }

    [Fact]
    public void MarkSafety_UpgradesARaiseAndMarksAnUnmarkedRapid()
    {
        var program = LeadPathValidationTests.Rectangle(0, 0, 2, 2);
        program.MoveTo(0.5, 0.5);
        program.LineTo(1, 1);
        var rapids = program.Codes.Select((code, index) => (code, index))
            .Where(c => c.code is RapidMove).Select(c => c.index).ToArray();
        var raised = HeadRaise.Mark(program, [rapids[0]]);

        // The marker shifts every code after it by one.
        var marked = HeadRaise.MarkSafety(raised, [rapids[0] + 1, rapids[1] + 1]);

        Assert.Equal(2, marked.Codes.Count(HeadRaise.IsSafetyMarker));
        Assert.DoesNotContain(marked.Codes, code => code is Comment { Value: HeadRaise.Marker });
        Assert.Equal(raised.Codes.Count + 1, marked.Codes.Count);
        Assert.Throws<ArgumentException>(() => HeadRaise.MarkSafety(program, [1])); // Not a rapid.
    }

    [Fact]
    public void ParametersSavedBeforeTheSetting_LoadWithTwelve()
    {
        var json = CuttingParametersSerializer.Serialize(new CuttingParameters());
        var old = System.Text.RegularExpressions.Regex.Replace(json, @",?\s*""LongRapidRaiseDistance""\s*:\s*[0-9.]+", "");
        Assert.DoesNotContain("LongRapidRaiseDistance", old);

        Assert.Equal(12, CuttingParametersSerializer.Deserialize(old).LongRapidRaiseDistance);
        Assert.Equal(0, CuttingParametersSerializer.Deserialize(
            CuttingParametersSerializer.Serialize(new CuttingParameters { LongRapidRaiseDistance = 0 })).LongRapidRaiseDistance);
    }

    // Two squares 25 apart along X: the rapid from the first to the second is long.
    private static Plate FarApartPlate()
    {
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(48, 24);
        plate.Parts.Add(new Part(new Drawing("near", LeadPathValidationTests.Rectangle(0, 0, 2, 2)), new Vector(1, 1)));
        plate.Parts.Add(new Part(new Drawing("far", LeadPathValidationTests.Rectangle(0, 0, 2, 2)), new Vector(28, 1)));
        return plate;
    }

    private static CuttingParameters Parameters(double distance)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.LongRapidRaiseDistance = distance;
        return parameters;
    }
}
