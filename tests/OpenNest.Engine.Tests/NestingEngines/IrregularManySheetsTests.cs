using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Irregular's passes for plans of several sheets: the thinnest sheets packed again as a job of
/// their own, and the variants decoded again on weights corrected by the plan before.
/// </summary>
public class IrregularManySheetsTests
{
    /// <summary>Plates whose last copies end on thin sheets: 15 sheets, or 14 with those repacked.</summary>
    private static NestJob ThinEnded(int? maxPlates = null, int? stock = null) => Job(
        new[]
        {
            Part("strip", Rectangle(9, 29), 23),
            Part("plate", Rectangle(14, 23), 29),
            Part("gusset", Triangle(20, 10), 23),
            Part("large-plate", Rectangle(19, 29), 67),
        },
        new[] { Stock("sheet", 48, 96, spacing: 0.25, quantity: stock) },
        maxPlates == null ? null : new NestJobOptions(maxPlates: maxPlates));

    /// <summary>Parts whose order by area leaves poor partners: 11 sheets, or 10 on corrected weights.</summary>
    private static NestJob PoorlyPartnered() => Job(
        new[]
        {
            Part("thin-ell", LShape(21, 26, 2), 13),
            Part("wide-ell", LShape(29, 20, 9), 6),
            Part("strip", Rectangle(25, 9), 35),
            Part("plate", Rectangle(24, 28), 30),
        },
        new[] { Stock("sheet", 48, 96, spacing: 0.25) });

    /// <summary>The engine with only the passes under test after the strategy variants.</summary>
    private static IrregularNestingEngine Engine(bool thin, bool correct) => new()
    {
        RebuildThinSheets = thin,
        CorrectValues = correct,
        RationedBlocks = false,
        LargeFirst = false,
        BandLikeParts = false,
    };

    [Fact]
    public void ThinSheetsPackedAgainSaveASheet()
    {
        var job = ThinEnded();

        var without = Engine(thin: false, correct: false).Solve(job);
        var result = Engine(thin: true, correct: false).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.True(result.Plates.Count < without.Plates.Count,
            $"{result.Plates.Count} vs {without.Plates.Count} sheets");
    }

    [Fact]
    public void CorrectedWeightsSaveASheet()
    {
        var job = PoorlyPartnered();

        var without = Engine(thin: false, correct: false).Solve(job);
        var result = Engine(thin: false, correct: true).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.True(result.Plates.Count < without.Plates.Count,
            $"{result.Plates.Count} vs {without.Plates.Count} sheets");
    }

    [Fact]
    public void RepackedSheetsStayWithinTheStockAndPlateLimits()
    {
        var job = ThinEnded(maxPlates: 15, stock: 15);

        var result = Engine(thin: true, correct: true).Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.True(result.Plates.Count < 15, $"{result.Plates.Count} sheets");
    }

    [Fact]
    public void BothPassesGiveTheSameLayoutEveryTimeAndReportItLast()
    {
        PlanAssert.ReportedAndEndWithTheResult(() => Engine(thin: true, correct: true), ThinEnded());
    }

    [Fact]
    public void ThinSetsTakeTheSheetsBelowAverageHalvingWithTheLastAlways()
    {
        var sheets = Sheets(90, 30, 80, 20, 40, 85, 35, 95, 45, 25, 10);

        var sets = IrregularNestingEngine.ThinSets(sheets).ToList();

        // Average 50.5: seven sheets are thin, thinnest first; the last is always in. Half of them
        // with the last make four sheets, and a quarter too few to pack again.
        Assert.Equal(new[] { new[] { 3, 9, 1, 6, 4, 8, 10 }, new[] { 3, 9, 1, 10 } }, sets);
    }

    [Fact]
    public void EvenlyFilledSheetsHaveNoThinSet() =>
        Assert.Empty(IrregularNestingEngine.ThinSets(Sheets(50, 50, 50, 50, 50)));

    [Fact]
    public void AsFewSheetsAsTheTailReplanTakesUpAreNoThinSet() =>
        Assert.Empty(IrregularNestingEngine.ThinSets(Sheets(90, 90, 20, 30, 10)));

    [Fact]
    public void ATypeOnThinSheetsGainsWeightAndOneOnDenseSheetsLosesIt()
    {
        var sheets = new[] { Sheet(80, 0, 0), Sheet(40, 1) };

        var weights = IrregularNestingEngine.CorrectedWeights(new[] { 1.0, 1.0, 1.3 }, sheets);

        Assert.True(weights[0] < 1, $"{weights[0]}");
        Assert.True(weights[1] > 1, $"{weights[1]}");
        Assert.Equal(1.3, weights[2]); // Not in the plan: nothing learned.
    }

    [Fact]
    public void CorrectedWeightsStayWithinTheirLimits()
    {
        var sheets = new[] { Sheet(99, 0), Sheet(0.01, 1) };
        var weights = new[] { 1.0, 1.0 };

        for (var round = 0; round < 50; round++)
            weights = IrregularNestingEngine.CorrectedWeights(weights, sheets);

        Assert.Equal(1 / IrregularNestingEngine.MaxCorrectedWeight, weights[0], 9);
        Assert.Equal(IrregularNestingEngine.MaxCorrectedWeight, weights[1], 9);
    }

    [Fact]
    public void CancellationDuringThePassesStopsTheSolve()
    {
        using var source = new CancellationTokenSource();
        var plans = 0;
        var listener = new Listener(p =>
        {
            if (p.Stage == NestJobStage.PlanImproved && p.Plan.Plates.Count < 15 && plans++ == 0)
                source.Cancel(); // Only a repacked plan has fewer.
        });

        Assert.ThrowsAny<OperationCanceledException>(() =>
            Engine(thin: true, correct: true).Solve(ThinEnded(), listener, source.Token));
        Assert.Equal(1, plans);
    }

    private static SheetFill[] Sheets(params double[] fills) =>
        fills.Select(f => Sheet(f, 0)).ToArray();

    /// <summary>A 10 x 10 sheet filled to <paramref name="fill"/> percent with one copy
    /// of each type given.</summary>
    private static SheetFill Sheet(double fill, params int[] types) => new(Stock("sheet", 10, 10),
        types.Select(t => new Placed(Pose(t), 0, 0)).ToList(), fill);

    private static Orientation Pose(int type) => new()
    {
        TypeIndex = type,
        Index = 0,
        Rotation = 0,
        Outline = new PathD(),
        Tolerance = 0,
        MinX = 0,
        MinY = 0,
        MaxX = 1,
        MaxY = 1,
    };

    private sealed class Listener(Action<NestJobProgress> report) : IProgress<NestJobProgress>
    {
        public void Report(NestJobProgress value) => report(value);
    }
}
