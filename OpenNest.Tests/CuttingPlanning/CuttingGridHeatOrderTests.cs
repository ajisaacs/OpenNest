using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Thermal;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

public class CuttingGridHeatOrderTests
{
    private static CuttingHeat Heat(double limit) => CuttingHeat.For(limit,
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

    private static int[] LineOrder(int[] order, int length) => order.Select(part => part / length).Distinct().ToArray();

    [Fact]
    public void HighLimit_KeepsTheSerpentine()
    {
        var (lines, items) = Lines(6, 4);

        var (order, jumps, _) = CuttingHeatOrder.PlanLines(lines, new Vector(0, -1), items, Heat(1e6), CancellationToken.None);

        Assert.Equal(lines.SelectMany(line => line), order);
        Assert.Empty(jumps);
    }

    [Fact]
    public void Limit_SkipsTheLineBesideTheOneJustCut()
    {
        var (lines, items) = Lines(8, 20);

        var (order, jumps, _) = CuttingHeatOrder.PlanLines(lines, new Vector(0, -1), items, Heat(1), CancellationToken.None);

        Assert.Equal(items.Length, order.Distinct().Count());
        var lineOrder = LineOrder(order, 20);
        Assert.NotEqual(Enumerable.Range(0, 8), lineOrder);
        // The second line is not the neighbor of the first: its start is hot.
        Assert.True(System.Math.Abs(lineOrder[1] - lineOrder[0]) > 1);
        // Every line keeps its parts in order, cut from one end or the other.
        foreach (var line in lines)
        {
            var cut = order.Where(line.Contains).ToArray();
            Assert.True(cut.SequenceEqual(line) || cut.SequenceEqual(line.Reverse()));
        }
        Assert.All(jumps, jump => Assert.Contains(lines, line => line[0] == jump || line[^1] == jump));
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

    private static CuttingPlanResult Plan(double limit)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.125;
        parameters.HeatStartLimit = limit;
        return CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(Grid(), Vector.Zero, confirmedParameters: parameters));
    }

    [Fact]
    public void Limit_GridPlansReadyWithMarkedHeatRaises()
    {
        var serpentine = Plan(0);
        var heated = Plan(1);

        Assert.Equal(CuttingPlanStatus.Ready, heated.Status);
        Assert.False(heated.IsSafestRouteFallback);
        Assert.Equal(0, heated.HeadRaises);
        Assert.True(heated.HeatRaises > 0);
        Assert.Equal(heated.HeatRaises, heated.ProposedOrder.Count(p => HeadRaise.IsMarked(p.CopyProgram())));
        Assert.NotEqual(serpentine.ProposedOrder.Select(p => p.SourceOrdinal),
            heated.ProposedOrder.Select(p => p.SourceOrdinal));
    }
}
