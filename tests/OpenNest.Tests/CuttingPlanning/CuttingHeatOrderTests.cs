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

    [Fact]
    public void RaiseTime_PlansReadyWithMarkedRaises()
    {
        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(Grid(), Vector.Zero,
            confirmedParameters: Parameters(1), cutTimes: Raising(Heat(1), 4).Times));

        Assert.Equal(CuttingPlanStatus.Ready, result.Status);
        Assert.False(result.IsSafestRouteFallback);
        Assert.Equal(0, result.HeadRaises);
        Assert.True(result.HeatRaises > 0);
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
            var heat = Raising(Heat(1), raiseSeconds, longRapid);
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

    // The heat with a measured head raise time (null for none) and safety raise distance.
    private static CuttingHeat Raising(CuttingHeat heat, double? raiseSeconds, double longRapid = 0) => heat with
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

    private static CuttingHeatItem Item(double x, double y, double size = 0.8)
    {
        var center = new Vector(x, y);
        return new CuttingHeatItem(center, center, new Box(x - size / 2, y - size / 2, size, size), 3, 1);
    }

    // Part 0, part 1 to its right, part 2 to its left (a jump back over 0), part 3 just above 0 and
    // part 4 far off. Parts this small and close are past the peak of 0's heat within seconds; at wider
    // spacing the heat is still arriving and a raise would warm them.
    private static CuttingHeatItem[] Around() =>
        [Item(0, 0, 0.3), Item(3, 0, 0.3), Item(-3, 0, 0.3), Item(0, 0.4, 0.3), Item(-60, 0, 0.3)];

    // The estimate's reading at a part after cutting others in turn, each move's raise seconds given.
    private static double Reading(CuttingHeatItem[] items, (int Part, double Raise)[] cut, (int Part, double Raise) next)
    {
        var estimate = new CuttingHeatOrder.HeatEstimate(Heat(1));
        var position = items[cut[0].Part].Arrival;
        foreach (var (part, raise) in cut)
        {
            estimate.Cut(items[part], estimate.TravelSeconds(position.DistanceTo(items[part].Arrival)) + raise);
            position = items[part].Exit;
        }
        var travel = estimate.TravelSeconds(position.DistanceTo(items[next.Part].Arrival));
        return estimate.TemperatureAt(items[next.Part].Arrival, estimate.Time + travel + next.Raise);
    }

    [Fact]
    public void RaiseTime_LetsAPieceCoolUnderTheLimitByArrival()
    {
        // Parts 0 and 1 are cut and the tool is on 1. Part 2 lies just beyond part 0, a jump, and is
        // over the limit on a head-down arrival but under it after a 6 s raise; 3 is cool, 18 s away.
        var items = new[] { Item(0, 0, 0.3), Item(3, 0, 0.3), Item(-0.4, 0, 0.3), Item(3, 90, 0.3) };
        const double raise = 6;
        var now = Reading(items, [(0, 0), (1, 0)], (2, 0));
        var raised = Reading(items, [(0, 0), (1, 0)], (2, raise));
        Assert.True(raised < now);
        (int, bool) Next(double? raiseSeconds, double longRapid = 0, bool canRaise = true, bool safety = true)
        {
            var parts = items.ToArray();
            parts[2] = parts[2] with { CanRaise = canRaise, TakesSafetyRaise = safety };
            var (order, jumps, _) = CuttingHeatOrder.Plan([2, 3],
                new CuttingHeatJob(new Vector(3, 0), parts, NoPrerequisites(4),
                    Raising(Heat((now + raised) / 2), raiseSeconds, longRapid), CancellationToken.None),
                new CuttingHeatReplan([0, 1], new Vector(0, 0), MovedBefore: false));
            return (order[0], jumps.Contains(order[0]));
        }

        Assert.Equal((2, true), Next(raise));
        // The 2 s stand-in never enters the clock, and a measured zero adds nothing to it.
        Assert.Equal((3, false), Next(null));
        Assert.Equal((3, false), Next(0));
        // A part that cannot take the raise is not read as if it had cooled through one.
        Assert.Equal((3, false), Next(raise, canRaise: false));
        // At 3.2 in only the move to 2 takes the safety raise (0 to 1 is 3 in). It then arrives cool
        // head-down too, so the plain order stands.
        Assert.Equal((2, false), Next(raise, longRapid: 3.2));
        // The rapid into a locked program carries no safety mark, so no raise cools it.
        Assert.Equal((3, false), Next(raise, longRapid: 3.2, canRaise: false, safety: false));
    }

    [Fact]
    public void RaiseTime_OfPartsAlreadyCutCountsWhenTheRestIsPlannedAgain()
    {
        // 0, 1 and 2 are cut. Counting the raise onto 2, the heat 0 left under 3 is older.
        var items = Around();
        const double raise = 8;
        var without = Reading(items, [(0, 0), (1, 0), (2, 0)], (3, 0));
        var with = Reading(items, [(0, 0), (1, 0), (2, raise)], (3, 0));
        Assert.True(with < without);
        int First(double? raiseSeconds, IReadOnlySet<int> jumps) => CuttingHeatOrder.Plan([3, 4],
            new CuttingHeatJob(items[2].Exit, items, NoPrerequisites(5),
                Raising(Heat((with + without) / 2), raiseSeconds), CancellationToken.None),
            new CuttingHeatReplan([0, 1, 2], new Vector(0, 0), MovedBefore: true, jumps)).Order[0];

        Assert.Equal(3, First(raise, new HashSet<int> { 2 }));
        Assert.Equal(4, First(raise, null));
        Assert.Equal(4, First(null, new HashSet<int> { 2 }));
    }

    [Fact]
    public void RaiseTime_IsNotCountedForAJumpThePlainOrderWouldDrop()
    {
        // Part 2's leg crosses part 0, cut before the replan, and it starts under the limit, so the
        // heat moves nothing: the plain order stands, with no jump whose raise could cool part 3.
        var items = Around();
        const double raise = 8;
        var at2 = Reading(items, [(0, 0), (1, 0)], (2, 0));
        var headDown = Reading(items, [(0, 0), (1, 0), (2, 0)], (3, 0));
        var headUp = Reading(items, [(0, 0), (1, 0), (2, raise)], (3, 0));
        var limit = (headDown + System.Math.Max(headUp, at2)) / 2;
        Assert.True(at2 < limit && headUp < limit && limit < headDown);

        var (order, jumps, moved) = CuttingHeatOrder.Plan([2, 3, 4],
            new CuttingHeatJob(new Vector(3, 0), items, NoPrerequisites(5), Raising(Heat(limit), raise),
                CancellationToken.None),
            new CuttingHeatReplan([0, 1], new Vector(0, 0), MovedBefore: false));

        Assert.True(moved);
        Assert.Equal([2, 4, 3], order);
        Assert.Contains(2, jumps);
    }

    [Fact]
    public void RaiseTime_LetsAPlannedLineStartAcrossCutParts()
    {
        var items = new[] { Item(0, 0, 0.3), Item(3, 0, 0.3), Item(-0.4, 0, 0.3), Item(3, 90, 0.3) };
        const double raise = 6;
        var limit = (Reading(items, [(0, 0), (1, 0)], (2, 0)) + Reading(items, [(0, 0), (1, 0)], (2, raise))) / 2;
        (int[] Order, int[] Jumps, bool) Plan(double? raiseSeconds) => CuttingHeatOrder.PlanPieces([[0], [1], [2], [3]],
            new CuttingHeatJob(new Vector(0, 0), items, null, Raising(Heat(limit), raiseSeconds), CancellationToken.None),
            planned: true);

        var (order, jumps, moved) = Plan(raise);
        Assert.Equal([0, 1, 2, 3], order);
        Assert.Equal([2], jumps);
        Assert.False(moved);
        Assert.Equal([0, 1, 3, 2], Plan(null).Order);
    }

    [Fact]
    public void RaiseTime_IsCountedOnceForALineReachedByAJump()
    {
        // The line of 2 and 5 is reached by a jump over 0; the move inside it is head-down.
        CuttingHeatItem[] items = [.. Around(), Item(-3, 1, 0.3)];
        const double raise = 4;
        var once = Reading(items, [(0, 0), (1, 0), (2, raise), (5, 0)], (3, 0));
        var twice = Reading(items, [(0, 0), (1, 0), (2, raise), (5, raise)], (3, 0));
        var none = Reading(items, [(0, 0), (1, 0), (2, 0), (5, 0)], (3, 0));
        Assert.True(twice < once && once < none);
        int FourthPiece(double limit) => CuttingHeatOrder.PlanPieces([[0], [1], [2, 5], [3], [4]],
            new CuttingHeatJob(new Vector(0, 0), items, null, Raising(Heat(limit), raise), CancellationToken.None),
            planned: true).Order[4];

        Assert.Equal(4, FourthPiece((once + twice) / 2));
        Assert.Equal(3, FourthPiece((once + none) / 2));
    }

    // A 12 x 8 block of parts cut row by row, back and forth, nudged off the grid so no two readings tie.
    private static CuttingHeatItem[] Block() => Enumerable.Range(0, 96)
        .Select(i => Item((i / 12 % 2 == 0 ? i % 12 : 11 - i % 12) + i * 7 % 13 * 0.01, i / 12 + i * 5 % 11 * 0.01)).ToArray();

    [Fact]
    public void NoRaiseTime_KeepsTheOrderAsItWas()
    {
        var items = Block();
        var heat = Raising(Heat(10), null, longRapid: 12);

        var single = CuttingHeatOrder.Plan(Enumerable.Range(0, 96).ToArray(),
            new CuttingHeatJob(new Vector(-1, 0), items, NoPrerequisites(96), heat, CancellationToken.None));
        var lines = Enumerable.Range(0, 8).Select(row => Enumerable.Range(row * 12, 12).ToArray()).ToArray();
        var planned = CuttingHeatOrder.PlanPieces(CuttingGridStride.Pieces(lines, CuttingGridStride.Default),
            new CuttingHeatJob(new Vector(-1, 0), items, null, heat, CancellationToken.None), planned: true);

        // Order | jumps, as planned before the raise time entered the clock.
        Assert.Equal("0 1 21 20 4 5 17 16 8 9 13 12 36 58 62 81 87 88 78 66 54 52 68 74 73 71 49 95 84 91 24 11 60 2 "
            + "27 39 6 35 23 86 89 94 92 10 48 83 7 59 3 41 29 43 72 56 90 85 22 47 79 14 34 93 75 69 51 61 18"
            + " 31 77 26 80 55 37 53 82 19 15 70 25 46 76 30 33 57 63 44 65 28 40 67 50 42 38 32 64 45 | 84 91"
            + " 24 11 60 2 27 6 35 23 86 89 94 10 48 83 7 3 72 56 90 85 22 47 79 14 93 61 18 31 77 26 80 37 53"
            + " 82 19 15 70 25 76 30 33 44 65 28 40 67 50 42 38 64 45",
            $"{string.Join(' ', single.Order)} | {string.Join(' ', single.Jumps)}");
        Assert.Equal("0 1 2 3 4 5 6 7 8 9 10 11 36 37 38 39 40 41 42 43 44 45 46 47 72 73 74 75 76 77 78 79 80 81 82 "
            + "83 84 85 86 87 88 89 90 91 92 93 94 95 23 22 21 20 19 18 17 16 15 14 13 12 59 58 57 56 55 54 53"
            + " 52 51 50 49 48 24 25 26 27 28 29 30 31 32 33 34 35 60 61 62 63 64 65 66 67 68 69 70 71 | 23 59"
            + " 24 60",
            $"{string.Join(' ', planned.Order)} | {string.Join(' ', planned.Jumps)}");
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
