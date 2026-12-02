using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Tests.CuttingPlanning;

public class CuttingHeatOrderTests
{
    private static CuttingParameters Parameters(double weight)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.125;
        parameters.HeatWeight = weight;
        return parameters;
    }

    // A dense grid of small squares: the run of neighbors the heat weight spreads out.
    private static Plate Grid(int columns = 10, int rows = 10, double size = 0.75, double gap = 0.25)
    {
        var drawing = TestHelpers.MakeSquareDrawing(size);
        var plate = new Plate(30, 30);
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
                plate.Parts.Add(new Part(drawing, new Vector(1 + column * (size + gap), 1 + row * (size + gap))));
        return plate;
    }

    private static CuttingPlanResult Plan(Plate plate, double weight) =>
        CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, Vector.Zero, confirmedParameters: Parameters(weight)));

    private static string[] Order(CuttingPlanResult result) =>
        result.ProposedOrder.Select(p => $"{p.SourceOrdinal}:{ExplicitContourTests.Fingerprint(p.CopyProgram())}").ToArray();

    [Fact]
    public void Setting_RoundTripsAndIsLeftOutWhenOff()
    {
        var on = CuttingParametersSerializer.Serialize(Parameters(0.25));
        var off = CuttingParametersSerializer.Serialize(Parameters(0));

        Assert.Contains("heatWeight", on, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("heatWeight", off, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(0.25, CuttingParametersSerializer.Deserialize(on).HeatWeight);
        Assert.Equal(0, CuttingParametersSerializer.Deserialize(off).HeatWeight);
    }

    [Fact]
    public void Setting_IsCopiedAndChangesTheFingerprintOnlyWhenSet()
    {
        Assert.Equal(0.25, OwnedCuttingParameters.Copy(Parameters(0.25)).HeatWeight);

        var withoutProperty = StateFingerprint.Of(Parameters(0));
        Assert.DoesNotContain("heatWeight", withoutProperty);
        Assert.NotEqual(withoutProperty, StateFingerprint.Of(Parameters(0.25)));
    }

    [Fact]
    public void WeightOff_PlansTheTravelOrder()
    {
        var plain = Plan(Grid(), 0);
        var again = Plan(Grid(), 0);

        Assert.Equal(CuttingPlanStatus.Ready, plain.Status);
        Assert.Equal(0, plain.HeatRaises);
        Assert.Equal(Order(plain), Order(again));
    }

    [Fact]
    public void HighWeight_JumpsBetweenBlocksWithMarkedRaises()
    {
        var plain = Plan(Grid(), 0);
        var heated = Plan(Grid(), 1);

        Assert.Equal(CuttingPlanStatus.Ready, heated.Status);
        Assert.False(heated.IsSafestRouteFallback);
        Assert.Equal(0, heated.HeadRaises);
        Assert.True(heated.HeatRaises > 0);
        Assert.True(heated.RapidDistance > plain.RapidDistance);
        Assert.NotEqual(plain.ProposedOrder.Select(p => p.SourceOrdinal), heated.ProposedOrder.Select(p => p.SourceOrdinal));
        Assert.Equal(heated.HeatRaises, heated.ProposedOrder.Count(p => HeadRaise.IsMarked(p.CopyProgram())));
    }
}
