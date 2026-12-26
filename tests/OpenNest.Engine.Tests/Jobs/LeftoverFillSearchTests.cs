using OpenNest.CNC;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>Auto Nest beside parts already on a plate tries other part orders for a better layout.</summary>
public class LeftoverFillSearchTests
{
    private sealed class Reports(Action<LeftoverFillReport>? then = null) : List<LeftoverFillReport>, IProgress<LeftoverFillReport>
    {
        public void Report(LeftoverFillReport value)
        {
            Add(value);
            then?.Invoke(value);
        }
    }

    private static Program Rectangle(double x, double y)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(x, 0);
        program.LineTo(x, y);
        program.LineTo(0, y);
        program.LineTo(0, 0);
        return program;
    }

    private static NestItem Item(string name, double x, double y, int quantity, int priority = 10) =>
        new() { Drawing = new Drawing(name, Rectangle(x, y)), Quantity = quantity, Priority = priority };

    private static Plate PlateWith(Size size, double x, double y)
    {
        var plate = new Plate(size);
        plate.Parts.Add(new Part(new Drawing("placed", Rectangle(x, y)), new Vector(0, 0)));
        return plate;
    }

    /// <summary>Largest first leaves one of the ten parts out; another order places them all.</summary>
    private static (Plate Plate, NestItem[] Items) OrderMatters() => (PlateWith(new Size(30, 40), 10, 10), new[]
    {
        Item("a", 9, 11, 5),
        Item("b", 9, 8, 4),
        Item("c", 4, 13, 1),
    });

    private static LeftoverFillResult Search(Plate plate, NestItem[] items, Reports? reports = null,
        CancellationToken token = default) =>
        LeftoverFillSearch.Run(new[] { plate }, items, PlateFillService.DefaultStrategy, null, reports, token);

    private static int Count(LeftoverFillResult layout) => layout.Plates.Sum(p => p.Parts.Count);

    [Fact]
    public void AnotherOrderPlacesPartsThePlainFillLeavesOut()
    {
        var (plate, items) = OrderMatters();
        var plain = PlateLeftoverFill.Run(new[] { plate }, items, PlateFillService.DefaultStrategy, null, default);
        Assert.Equal(9, Count(plain));

        var reports = new Reports();
        var best = Search(plate, items, reports);

        Assert.Equal(10, Count(best));
        Assert.Empty(best.Violations);
        Assert.Single(plate.Parts);
        Assert.Same(best, reports.Last(r => r.Best).Layout);
        Assert.Equal(9, Count(reports[0].Layout));
        // Something to choose from: layouts that start with different parts.
        Assert.Equal(3, reports.Select(r => r.Layout.Plates[0].Parts[0].BaseDrawing).Distinct().Count());
    }

    [Fact]
    public void AHigherPriorityPartIsNeverGivenUpForMoreMaterial()
    {
        // Free room 10 x 10: one 6 x 6, or four 5 x 5 with nearly three times its area.
        var plate = PlateWith(new Size(10, 30), 20, 10);
        var first = Item("first", 6, 6, 1);
        var filler = Item("filler", 5, 5, 4, priority: 9);

        var reports = new Reports();
        var best = Search(plate, new[] { first, filler }, reports);

        Assert.Contains(reports, r => Count(r.Layout) == 4);
        Assert.Same(first.Drawing, Assert.Single(best.Plates[0].Parts).BaseDrawing);

        first.Priority = 9;
        Assert.Equal(4, Count(Search(plate, new[] { first, filler })));
    }

    [Fact]
    public void StoppingEndsTheSearch()
    {
        var (plate, items) = OrderMatters();
        using var stop = new CancellationTokenSource();
        var reports = new Reports(_ => stop.Cancel());

        Assert.ThrowsAny<OperationCanceledException>(() => Search(plate, items, reports, stop.Token));
        Assert.Single(reports);
    }

    [Fact]
    public void ASingleDrawingHasOneLayout()
    {
        var reports = new Reports();

        var best = Search(PlateWith(new Size(30, 40), 10, 10), new[] { Item("a", 9, 11, 2) }, reports);

        Assert.Equal(2, Count(best));
        Assert.Same(best, Assert.Single(reports).Layout);
    }
}
