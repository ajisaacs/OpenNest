using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Bands of parts with arcs at the end of the sheet. Such a part's bounds are grown by its
/// flattening tolerance, which Fill's patterns know nothing of: a pattern Fill ends exactly at the
/// room's end stood that much past it once its grown bounds were lined up with the room's start.
/// </summary>
public class IrregularBandedFitTests
{
    private const double Radius = 5;
    private const double Spacing = 0.25;

    /// <summary>A sheet one disc high whose length ends a thousandth past a row of that many.</summary>
    private static NestPlateStock RowOf(int discs, double before = 0)
    {
        var row = discs * 2 * Radius + (discs - 1) * (Spacing + 0.0001);
        return Stock("sheet", 2 * Radius + 0.3, before + row + 0.001, spacing: Spacing);
    }

    /// <summary>The length three plates take ahead of a row of discs.</summary>
    private const double Plates = 3 * 6 + 3 * (Spacing + 0.0001) + 0.001;

    [Fact]
    public void AWholeBandThatEndsAtTheSheetEndStaysOnTheSheet()
    {
        var fill = Band(RowOf(10), ("disc", Shapes.Disc(Radius), 10));

        AssertOnSheet(fill);
        Assert.True(fill.Parts.Count >= 9, $"{fill.Parts.Count} discs");
    }

    [Theory]
    [InlineData(6)] // The whole row of discs ends at the sheet's end.
    [InlineData(7)] // The sheet ends inside the row, after the sixth disc.
    public void ABandBehindAnotherStaysOnTheSheet(int discs)
    {
        var fill = Band(RowOf(6, before: Plates), ("disc", Shapes.Disc(Radius), discs),
            ("plate", Shapes.Rectangle(6, 10), 3));

        AssertOnSheet(fill);
        Assert.True(fill.Parts.Count >= 8, $"{fill.Parts.Count} parts");
    }

    [Fact]
    public void ABandAFewMillionthsLongerThanTheSheetKeepsItsParts()
    {
        // As exported parts often are, and within what the layout check allows.
        var length = 10 * 10 + 9 * (Spacing + 0.0001) - 0.000004;

        var fill = Band(Stock("sheet", 10.3, length, spacing: Spacing),
            ("plate", Shapes.Rectangle(10, 10), 10));

        AssertOnSheet(fill);
        Assert.Equal(10, fill.Parts.Count);
    }

    private static SheetFill Band(NestPlateStock stock,
        params (string Id, CNC.Program Program, int Copies)[] parts)
    {
        var job = Job(parts.Select(p => Part(p.Id, p.Program, p.Copies)).ToArray(), new[] { stock });
        var types = PartCatalog.Build(job);
        var pairs = new Dictionary<int, IReadOnlyList<PairPose>>();
        var work = new WorkCounter();
        var cache = new NoFitCache(Spacing);
        using var blocks = new BlockCatalog(Spacing, types, pairs, work, budget: 1_500_000);
        FrontierPacker Gaps() => new(types, cache, pairs, stock, PackAxis.X, 1.0, work);
        static int MoreArea(SheetFill a, SheetFill b) => b.PartArea.CompareTo(a.PartArea);

        var banded = new BandedFill(types, blocks, stock, clamps: null, Gaps, MoreArea, work,
            budget: 1_500_000);
        var fill = banded.Fill(parts.Select(p => p.Copies).ToArray(), CancellationToken.None);

        Assert.NotNull(fill);
        return fill;
    }

    /// <summary>Every part's own outline, without the tolerance its bounds are grown by, lies on
    /// the work area as the layout check judges it.</summary>
    private static void AssertOnSheet(SheetFill fill)
    {
        var work = fill.Stock.WorkArea;
        Assert.All(fill.Parts, p =>
        {
            var pad = p.Orientation.Padding;
            Assert.InRange(p.Left + pad, work.Left - NestTolerances.WorkAreaSlack, work.Right);
            Assert.InRange(p.Right - pad, work.Left, work.Right + NestTolerances.WorkAreaSlack);
            Assert.InRange(p.Top - pad, work.Bottom, work.Top + NestTolerances.WorkAreaSlack);
        });
    }
}
