using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Thermal;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

// CuttingGridHeatOrder.Setting is static: tests that set it share one collection, so they never overlap.
[Collection(nameof(CuttingGridHeatOrder))]
public class CuttingGridHeatOrderTests
{
    private static CuttingHeat Heat() => CuttingHeat.For(0.03,
        ThermalParameters.For("Mild Steel", null, 0.125, Units.Inches), CutParameters.Default);

    // Lines of parts one inch apart, the lines along Y, in serpentine order and direction.
    private static (int[][] Lines, CuttingHeatItem[] Items) Lines(int count, int length)
    {
        var items = new List<CuttingHeatItem>();
        var lines = new int[count][];
        for (var line = 0; line < count; line++)
        {
            lines[line] = new int[length];
            for (var i = 0; i < length; i++)
            {
                var y = line % 2 == 0 ? i : length - 1 - i;
                var center = new Vector(line, y);
                lines[line][i] = items.Count;
                items.Add(new(center, center, new Box(line - 0.4, y - 0.4, 0.8, 0.8), 3, 1));
            }
        }
        return (lines, items.ToArray());
    }

    [Fact]
    public void Alternate_CutsEveryOtherLineThenTheRestBack()
    {
        var (lines, items) = Lines(5, 3);

        var (order, jumps) = CuttingGridHeatOrder.Plan(lines, new Vector(0, -1), items, Heat(),
            new GridHeatSetting(GridHeatMode.Alternate), CancellationToken.None);

        var lineOrder = order.Select(part => part / 3).Distinct().ToArray();
        Assert.Equal([0, 2, 4, 3, 1], lineOrder);
        Assert.Equal(15, order.Distinct().Count());
        // Line 3 sits beside line 4, the last cut; line 1 is reached across line 2.
        Assert.Single(jumps);
        Assert.Contains(jumps[0], lines[1]);
    }

    [Fact]
    public void NoLimit_KeepsTheSerpentine()
    {
        var (lines, items) = Lines(6, 4);

        var (order, jumps) = CuttingGridHeatOrder.Plan(lines, new Vector(0, -1), items, Heat(),
            new GridHeatSetting(GridHeatMode.Limit, double.PositiveInfinity), CancellationToken.None);

        Assert.Equal(lines.SelectMany(line => line), order);
        Assert.Empty(jumps);
    }

    private static Plate Grid()
    {
        var drawing = TestHelpers.MakeSquareDrawing(0.75);
        var plate = new Plate(30, 30);
        for (var row = 0; row < 15; row++)
            for (var column = 0; column < 15; column++)
                plate.Parts.Add(new Part(drawing, new Vector(1 + column, 1 + row)));
        return plate;
    }

    private static CuttingPlanResult Plan(double weight)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.125;
        parameters.HeatWeight = weight;
        return CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(Grid(), Vector.Zero, confirmedParameters: parameters));
    }

    private static string[] Order(CuttingPlanResult result) =>
        result.ProposedOrder.Select(p => $"{p.SourceOrdinal}:{ExplicitContourTests.Fingerprint(p.CopyProgram())}").ToArray();

    [Fact]
    public void WithoutSetting_GridKeepsTheSerpentineWhateverTheWeight()
    {
        Assert.Null(CuttingGridHeatOrder.Setting);

        Assert.Equal(Order(Plan(0)), Order(Plan(0.5)));
    }

    [Fact]
    public void Alternate_PlansReadyWithMarkedHeatRaises()
    {
        var serpentine = Plan(0);
        CuttingGridHeatOrder.Setting = new GridHeatSetting(GridHeatMode.Alternate);
        try
        {
            var heated = Plan(0.03);

            Assert.Equal(CuttingPlanStatus.Ready, heated.Status);
            Assert.False(heated.IsSafestRouteFallback);
            Assert.Equal(0, heated.HeadRaises);
            Assert.True(heated.HeatRaises > 0);
            Assert.Equal(heated.HeatRaises, heated.ProposedOrder.Count(p => HeadRaise.IsMarked(p.CopyProgram())));
            Assert.NotEqual(serpentine.ProposedOrder.Select(p => p.SourceOrdinal),
                heated.ProposedOrder.Select(p => p.SourceOrdinal));
        }
        finally
        {
            CuttingGridHeatOrder.Setting = null;
        }
    }
}
