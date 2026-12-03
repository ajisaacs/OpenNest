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

    [Fact]
    public void Stride_CutsEveryLineOncePassByPass()
    {
        var lines = Enumerable.Range(0, 7).Select(line => new[] { 2 * line, 2 * line + 1 }).ToArray();

        var pieces = CuttingGridStride.Pieces(lines, new GridStride(3, 1));

        Assert.Equal(lines.SelectMany(line => line).Order(), pieces.SelectMany(piece => piece).Order());
        // Every third line, passes alternating direction, each starting with the phase farthest from
        // the last line cut. Only a turn between passes (1 then 2) can land beside the line just cut;
        // there the heat start limit decides.
        Assert.Equal([0, 3, 6, 4, 1, 2, 5], pieces.Select(piece => piece[0] / 2));
    }

    [Fact]
    public void Stride_SplitsLinesIntoEveryOtherPart()
    {
        var lines = new[] { new[] { 0, 1, 2, 3 }, new[] { 4, 5, 6, 7 } };

        var pieces = CuttingGridStride.Pieces(lines, new GridStride(1, 2));

        Assert.Equal(4, pieces.Length);
        Assert.Equal([0, 2], pieces[0]);
        Assert.Contains(pieces, piece => piece.SequenceEqual([1, 3]));
        Assert.Equal(Enumerable.Range(0, 8), pieces.SelectMany(piece => piece).Order());
    }

    // The 15 x 15 grid plus two smaller parts whose centers drift off its first row, so the whole
    // plate does not bin into rows and columns, and a large part beside it.
    private static Plate MixedGrid()
    {
        var plate = Grid();
        var small = TestHelpers.MakeSquareDrawing(0.5);
        plate.Parts.Add(new Part(small, new Vector(20, 1.2)));
        plate.Parts.Add(new Part(small, new Vector(22, 1.3)));
        plate.Parts.Add(new Part(TestHelpers.MakeSquareDrawing(6), new Vector(18, 8)));
        return plate;
    }

    [Fact]
    public void Clusters_CutTheLatticeInLinesWhenTheWholePlateIsNoGrid()
    {
        var plate = MixedGrid();
        Assert.Null(CuttingGridOrder.Lines(plate.Parts.Select(p => p.BoundingBox).ToArray(), Vector.Zero,
            CancellationToken.None));
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.125;
        parameters.HeatStartLimit = 1;

        CuttingPlanResult Plan() =>
            CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(MixedGrid(), Vector.Zero, confirmedParameters: parameters));

        var single = Plan();
        CuttingPlanResult clustered;
        CuttingGridStride.Clusters = true;
        CuttingGridStride.Override = new GridStride(3, 1);
        try
        {
            clustered = Plan();
        }
        finally
        {
            CuttingGridStride.Clusters = false;
            CuttingGridStride.Override = null;
        }

        Assert.Equal(CuttingPlanStatus.Ready, clustered.Status);
        Assert.False(clustered.IsSafestRouteFallback);
        Assert.Equal(0, clustered.HeadRaises);
        Assert.Equal(plate.Parts.Count, clustered.ProposedOrder.Select(p => p.SourceOrdinal).Distinct().Count());
        // The lattice goes line by line: nearly every lattice part follows one in its own column.
        double InLine(CuttingPlanResult result)
        {
            var lattice = result.ProposedOrder.Select(p => p.SourceOrdinal).Where(ordinal => ordinal < 225).ToArray();
            return Enumerable.Range(1, lattice.Length - 1).Count(i => lattice[i] % 15 == lattice[i - 1] % 15
                || lattice[i] / 15 == lattice[i - 1] / 15) / (double)(lattice.Length - 1);
        }
        Assert.True(InLine(clustered) > 0.9, $"{InLine(clustered):P0} in line");
        Assert.NotEqual(single.ProposedOrder.Select(p => p.SourceOrdinal), clustered.ProposedOrder.Select(p => p.SourceOrdinal));
    }
}
