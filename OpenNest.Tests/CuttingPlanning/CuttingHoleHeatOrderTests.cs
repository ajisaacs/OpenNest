using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Thermal;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>The heat start limit's order of a part's holes (<see cref="CuttingHoleOrder.PlanHeat"/>).</summary>
public class CuttingHoleHeatOrderTests
{
    private const int Columns = 20;
    private const int Rows = 12;

    private static CuttingHeat Heat(double limit) => CuttingHeat.For(limit,
        ThermalParameters.For("Mild Steel", null, 0.06, Units.Inches), CutParameters.Default);

    // A 22 x 14 in panel with a lattice of 0.25 in holes one inch apart, row by row.
    private static Program Panel()
    {
        var program = LeadPathValidationTests.Rectangle(0, 0, Columns + 2, Rows + 2);
        for (var row = 0; row < Rows; row++)
            for (var column = 0; column < Columns; column++)
            {
                var center = new Vector(1.5 + column, 1.5 + row);
                program.MoveTo(center.X + 0.125, center.Y);
                program.ArcTo(center.X + 0.125, center.Y, center.X, center.Y, RotationType.CCW);
            }
        return program;
    }

    private static (PreparedContours Prepared, int[] Route, Vector[] Centers) Route()
    {
        var prepared = PreparedContours.Capture(Panel(), HoleLookAheadTests.Parameters());
        var holes = Enumerable.Range(0, prepared.PerimeterOrdinal).ToArray();
        var centers = CuttingHoleOrder.Centers(prepared, new Vector(-1, -1), CancellationToken.None);
        var route = CuttingHoleOrder.Plan(holes, centers, new Vector(-1, -1), new Vector(0, 0)).ToArray();
        return (prepared, route, centers);
    }

    [Fact]
    public void NoLimit_KeepsTheRoute()
    {
        var (prepared, route, centers) = Route();

        var (order, jumps, raisePerimeter) = CuttingHoleOrder.PlanHeat(prepared, route, centers, new Vector(-1, -1),
            Vector.Zero, null, CancellationToken.None);

        Assert.Same(route, order);
        Assert.Empty(jumps);
        Assert.False(raisePerimeter);
    }

    [Fact]
    public void Limit_CutsTheLatticeInStridedRows()
    {
        var (prepared, route, centers) = Route();

        var (order, jumps, _) = CuttingHoleOrder.PlanHeat(prepared, route, centers, new Vector(-1, -1),
            Vector.Zero, Heat(20), CancellationToken.None);

        Assert.Equal(route.Order(), order.Order());
        int Row(int hole) => (int)System.Math.Round(centers[hole].Y - 1.5);
        var rows = order.Select(Row).Where((row, index) => index == 0 || row != Row(order[index - 1])).ToArray();
        // Each row is cut whole, and the second is not beside the first.
        Assert.Equal(Rows, rows.Length);
        Assert.Equal(Enumerable.Range(0, Rows), rows.Order());
        Assert.True(System.Math.Abs(rows[1] - rows[0]) > 1);
        Assert.NotEmpty(jumps);
        Assert.All(jumps, jump => Assert.Contains(jump, order));
    }

    [Fact]
    public void RaisedChoice_IsEmittedHeadUp()
    {
        var prepared = PreparedContours.Capture(Panel(), HoleLookAheadTests.Parameters());
        var choices = Enumerable.Range(0, prepared.Count)
            .Select(contour => prepared.ClosestEntry(contour, Vector.Zero)).ToArray();

        Assert.False(HeadRaise.IsMarked(prepared.Emit(choices)));
        choices[5] = choices[5] with { RaisesArrival = true };
        Assert.True(HeadRaise.IsMarked(prepared.Emit(choices)));
    }

    private static CuttingPlanResult Plan(double limit)
    {
        var plate = new Plate(40, 30);
        plate.Parts.Add(new Part(new Drawing("panel", Panel()), new Vector(2, 2)));
        var parameters = ExplicitContourTests.Parameters();
        parameters.MaterialName = "Mild Steel";
        parameters.Thickness = 0.06;
        parameters.HeatStartLimit = limit;
        return CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, Vector.Zero, confirmedParameters: parameters));
    }

    [Fact]
    public void Limit_PlansThePanelReadyWithMarkedHeatRaises()
    {
        var plain = Plan(0);
        var heated = Plan(20);

        Assert.Equal(CuttingPlanStatus.Ready, plain.Status);
        Assert.Equal(0, plain.HeatRaises);
        Assert.False(HeadRaise.IsMarked(plain.ProposedOrder[0].CopyProgram()));
        Assert.Equal(CuttingPlanStatus.Ready, heated.Status);
        Assert.False(heated.IsSafestRouteFallback);
        Assert.Equal(0, heated.HeadRaises);
        Assert.True(heated.HeatRaises > 0);
        Assert.True(HeadRaise.IsMarked(heated.ProposedOrder[0].CopyProgram()));
        Assert.NotEqual(plain.ProposedOrder[0].ContourChoices.Select(c => c.ContourOrdinal),
            heated.ProposedOrder[0].ContourChoices.Select(c => c.ContourOrdinal));
        Assert.Contains(heated.Findings, f => f.Message.Contains("holes already cut"));
    }
}
