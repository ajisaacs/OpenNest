using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Tests.CuttingPlanning;

public class CuttingHeatOrderTests
{
    private static CuttingParameters Parameters(double limit)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.125;
        parameters.HeatStartLimit = limit;
        return parameters;
    }

    // A dense grid of small squares: the run of neighbors whose heat builds up.
    private static Plate Grid(int columns = 10, int rows = 10, double size = 0.75, double gap = 0.25)
    {
        var drawing = TestHelpers.MakeSquareDrawing(size);
        var plate = new Plate(30, 30);
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
                plate.Parts.Add(new Part(drawing, new Vector(1 + column * (size + gap), 1 + row * (size + gap))));
        return plate;
    }

    private static CuttingPlanResult Plan(Plate plate, double limit) =>
        CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, Vector.Zero, confirmedParameters: Parameters(limit)));

    private static string[] Order(CuttingPlanResult result) =>
        result.ProposedOrder.Select(p => $"{p.SourceOrdinal}:{ExplicitContourTests.Fingerprint(p.CopyProgram())}").ToArray();

    [Fact]
    public void Setting_RoundTripsAndIsLeftOutWhenOff()
    {
        var on = CuttingParametersSerializer.Serialize(Parameters(25));
        var off = CuttingParametersSerializer.Serialize(Parameters(0));

        Assert.Contains("heatStartLimit", on, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("heatStartLimit", off, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(25, CuttingParametersSerializer.Deserialize(on).HeatStartLimit);
        Assert.Equal(0, CuttingParametersSerializer.Deserialize(off).HeatStartLimit);
    }

    [Fact]
    public void Setting_IsCopiedAndChangesTheFingerprintOnlyWhenSet()
    {
        Assert.Equal(25, OwnedCuttingParameters.Copy(Parameters(25)).HeatStartLimit);

        var withoutProperty = StateFingerprint.Of(Parameters(0));
        Assert.DoesNotContain("heatStartLimit", withoutProperty);
        Assert.NotEqual(withoutProperty, StateFingerprint.Of(Parameters(25)));
    }

    [Fact]
    public void LimitOff_PlansTheTravelOrder()
    {
        var plain = Plan(Grid(), 0);
        var again = Plan(Grid(), 0);

        Assert.Equal(CuttingPlanStatus.Ready, plain.Status);
        Assert.Equal(0, plain.HeatRaises);
        Assert.Equal(Order(plain), Order(again));
    }

    [Fact]
    public void LowLimit_LeavesTheTourWithMarkedRaises()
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

    private static CuttingHeat Heat(double limit) => CuttingHeat.For(limit,
        OpenNest.CNC.Thermal.ThermalParameters.For("Mild Steel", null, 0.125, Units.Inches), CutParameters.Default);

    // A row of parts one inch apart along X, each reached and left at its center.
    private static CuttingHeatItem[] Row(int count) => Enumerable.Range(0, count).Select(i =>
    {
        var center = new Vector(i, 0);
        return new CuttingHeatItem(center, center, new Box(i - 0.4, -0.4, 0.8, 0.8), 3, 1);
    }).ToArray();

    private static IReadOnlyCollection<int>[] NoPrerequisites(int count) =>
        Enumerable.Range(0, count).Select(_ => (IReadOnlyCollection<int>)Array.Empty<int>()).ToArray();

    [Fact]
    public void HighLimit_KeepsThePlainTour()
    {
        var items = Row(10);
        var plain = Enumerable.Range(0, 10).ToArray();

        var (order, jumps, _) = CuttingHeatOrder.Plan(plain,
            new CuttingHeatJob(new Vector(-1, 0), items, NoPrerequisites(10), Heat(1e6), CancellationToken.None));

        Assert.Equal(plain, order);
        Assert.Empty(jumps);
    }

    [Fact]
    public void LowLimit_SkipsTheHotNeighborForTheNearestCoolPart()
    {
        var items = Row(10);
        var plain = Enumerable.Range(0, 10).ToArray();

        var (order, jumps, _) = CuttingHeatOrder.Plan(plain,
            new CuttingHeatJob(new Vector(-1, 0), items, NoPrerequisites(10), Heat(1), CancellationToken.None));

        Assert.Equal(plain, order.Order());
        Assert.NotEqual(plain, order);
        Assert.Equal(0, order[0]);
        Assert.NotEqual(1, order[1]);
        // A move back over a cut part is a jump.
        Assert.NotEmpty(jumps);
    }

    [Fact]
    public void Jumps_AreWeighedAtTheHeadRaiseTime()
    {
        // Parts 0 and 1 are cut and the tool is on 1. Part 2 beside it is hot; 3 is 6.2 s away across
        // part 0 (a jump) and 4 is 9 s away head-down, at the default 5 in/s rapid.
        var items = new[] { (0.0, 0.0), (1, 0), (2, 0), (-30, 0), (1, 45) }.Select(at =>
        {
            var center = new Vector(at.Item1, at.Item2);
            return new CuttingHeatItem(center, center, new Box(center.X - 0.4, center.Y - 0.4, 0.8, 0.8), 3, 1);
        }).ToArray();
        (int First, bool Jumped) Next(double? raiseSeconds, double longRapid = 0)
        {
            var heat = Heat(1);
            heat = heat with
            {
                LongRapidRaiseDistance = longRapid,
                Times = new CutParameters
                {
                    Feedrate = heat.Times.Feedrate,
                    RapidTravelRate = heat.Times.RapidTravelRate,
                    PierceTime = heat.Times.PierceTime,
                    HeadRaiseTime = raiseSeconds is { } s ? TimeSpan.FromSeconds(s) : null,
                },
            };
            var (order, jumps, _) = CuttingHeatOrder.Plan([2, 3, 4],
                new CuttingHeatJob(new Vector(1, 0), items, NoPrerequisites(5), heat, CancellationToken.None),
                new CuttingHeatReplan([0, 1], new Vector(0, 0), MovedBefore: false));
            return (order[0], jumps.Contains(order[0]));
        }

        Assert.Equal((3, true), Next(0));
        Assert.Equal((3, true), Next(null)); // the 2 s stand-in: 8.2 s against 9
        Assert.Equal((4, false), Next(4));
        // Both moves are long enough for the safety raise, so it tips neither.
        Assert.Equal((3, true), Next(4, longRapid: 12));
        Assert.Equal((4, false), Next(4, longRapid: 50));
    }

    [Fact]
    public void Limit_WaitsForPrerequisites()
    {
        var items = Row(6);
        var plain = new[] { 0, 1, 2, 3, 4, 5 };
        var prerequisites = NoPrerequisites(6);
        prerequisites[5] = [1];

        var (order, _, _) = CuttingHeatOrder.Plan(plain,
            new CuttingHeatJob(new Vector(-1, 0), items, prerequisites, Heat(1), CancellationToken.None));

        Assert.True(Array.IndexOf(order, 1) < Array.IndexOf(order, 5));
    }

    [Fact]
    public void Limit_ReachesAPartThatCannotBeRaisedHeadDownOnlyWhenNothingElseIsReady()
    {
        var items = Row(5);
        // Part 1 cannot take a raise; reaching it from beyond part 2 crosses part 2.
        items[1] = items[1] with { CanRaise = false };
        var plain = new[] { 0, 1, 2, 3, 4 };

        var (order, jumps, _) = CuttingHeatOrder.Plan(plain,
            new CuttingHeatJob(new Vector(-1, 0), items, NoPrerequisites(5), Heat(1), CancellationToken.None));

        Assert.DoesNotContain(1, jumps);
        Assert.Equal(plain, order.Order());
    }
}
