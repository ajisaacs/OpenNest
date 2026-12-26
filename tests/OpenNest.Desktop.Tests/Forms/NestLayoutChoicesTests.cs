using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Forms;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Forms;

public class NestLayoutChoicesTests
{
    private static readonly Drawing Bracket = new("bracket", Rectangle());

    // 10 long (X) by 20 wide (Y).
    private static Program Rectangle()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 20);
        program.LineTo(0, 20);
        program.LineTo(0, 0);
        return program;
    }

    // 96 long (X) by 48 wide (Y).
    private static NestPlateStock Stock(int quadrant = 1) =>
        new("sheet", new Size(48, 96), quantity: null, partSpacing: 0.25, quadrant: quadrant);

    private static ProposedPlate Sheet(NestPlateStock stock, params (double X, double Y)[] at)
    {
        var parts = at.Select(p =>
        {
            var part = new Part(Bracket) { Location = new Vector(p.X, p.Y) };
            part.UpdateBounds();
            return part;
        }).ToList();
        return new ProposedPlate(0, stock, parts);
    }

    private static NestLayoutChoice Layout(params ProposedPlate[] sheets) => new(sheets);

    [Fact]
    public void VerticalStrips_LeaveTheDistanceToTheRightEdge()
    {
        // Two columns to the full height: 76 free along the length, nothing above.
        var remnant = SheetRemnant.Of(Sheet(Stock(), (0, 0), (0, 28), (10, 0), (10, 28)));

        Assert.Equal(SheetEdge.Right, remnant!.Value.Edge);
        Assert.Equal(76, remnant.Value.Distance, 6);
        Assert.Equal("76 to right edge", remnant.Value.ToString());
    }

    [Fact]
    public void HorizontalStrips_LeaveTheDistanceToTheTop()
    {
        // One row along the whole length: 28 free above it.
        var remnant = SheetRemnant.Of(Sheet(Stock(), (0, 0), (40, 0), (86, 0)));

        Assert.Equal(SheetEdge.Top, remnant!.Value.Edge);
        Assert.Equal(28, remnant.Value.Distance, 6);
        Assert.Equal("28 to top", remnant.Value.ToString());
    }

    [Fact]
    public void TheFreeStripIsMeasuredAwayFromTheSheetOrigin()
    {
        // Quadrant 3: the sheet spans -96..0 by -48..0 and parts pack from its top-right corner.
        var remnant = SheetRemnant.Of(Sheet(Stock(3), (-10, -20), (-10, -48), (-20, -48), (-20, -20)));

        Assert.Equal(SheetEdge.Left, remnant!.Value.Edge);
        Assert.Equal(76, remnant.Value.Distance, 6);
    }

    /// <summary>A leftover layout placing <paramref name="names"/> in a column beside one part.</summary>
    private static NestLayoutChoice Leftover(double x, params string[] names)
    {
        var plate = new Plate(new Size(48, 96));
        var occupant = new Part(Bracket, new Vector(0, 0));
        var parts = names.Select((name, i) => new Part(new Drawing(name, Rectangle()), new Vector(x, i * 20))).ToList();
        var result = new LeftoverFillResult(new[] { new LeftoverPlateFill(plate, new[] { occupant }, parts) },
            Array.Empty<string>(), Array.Empty<Plate>());
        return new NestLayoutChoice(result, result.Sheets(_ => 3));
    }

    [Fact]
    public void LeftoverLayoutsStartingWithDifferentPartsAreAlternatives()
    {
        var choices = new NestLayoutChoices();
        var best = Leftover(10, "a", "b");
        var other = Leftover(12, "b", "a");
        choices.Add(best, best: true);
        choices.Add(Leftover(11, "a", "b"), best: false);
        choices.Add(other, best: false);

        Assert.Equal(new[] { best, other }, choices.Top);
        Assert.All(choices.Top, c => Assert.True(c.CanUse));
        Assert.False(Layout(Sheet(Stock(), (0, 0))).CanUse);
    }

    [Fact]
    public void ALeftoverLayoutCountsOnlyNewPartsButAllMaterial()
    {
        var layout = Leftover(10, "a", "b");

        Assert.Equal(2, layout.PartCount);
        Assert.Equal(600.0 / (48 * 96), layout.Utilization, 9);
        Assert.Equal(3, Assert.Single(layout.Sheets).ExistingPlateNumber);
    }

    [Fact]
    public void AnEmptySheet_HasNoFreeStrip() => Assert.Null(SheetRemnant.Of(Sheet(Stock())));

    [Fact]
    public void TheSummaryNamesTheLastSheetsFreeStrip()
    {
        var stock = Stock();
        var layout = Layout(Sheet(stock, (0, 0), (86, 28)), Sheet(stock, (0, 0), (0, 28)));

        Assert.Equal(2, layout.SheetCount);
        Assert.Equal(4, layout.PartCount);
        Assert.EndsWith("86 to right edge on sheet 2", layout.Summary);
        Assert.StartsWith("2 sheets · 4 parts", layout.Summary);
    }

    [Fact]
    public void TheSummaryGivesTheTotalSheetArea_AndHowItComparesWithTheBest()
    {
        // 48 x 96 is 4608 sq in, 32 sq ft; a 60 x 120 sheet is 50 sq ft.
        var stock = Stock();
        var large = new NestPlateStock("large", new Size(60, 120), quantity: null, partSpacing: 0.25);
        var best = Layout(Sheet(stock, (0, 0)), Sheet(stock, (0, 0), (0, 28)));
        var larger = Layout(Sheet(stock, (0, 0)), Sheet(large, (0, 0), (0, 28)));
        var smaller = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0)));
        var alike = Layout(Sheet(stock, (10, 0)), Sheet(stock, (0, 0), (0, 28)));

        Assert.Equal("64 sq ft", best.SheetAreaText(Units.Inches));
        Assert.Equal("82 sq ft", larger.SheetAreaText(Units.Inches));
        Assert.Contains("% used · 64 sq ft · ", best.SummaryAgainst(Units.Inches, best));
        Assert.Contains("· 82 sq ft (+28.1% vs best) ·", larger.SummaryAgainst(Units.Inches, best));
        Assert.Contains("· 32 sq ft (−50.0% vs best) ·", smaller.SummaryAgainst(Units.Inches, best));
        Assert.Contains("· 64 sq ft (same as best) ·", alike.SummaryAgainst(Units.Inches, best));
        Assert.EndsWith("on sheet 2", larger.SummaryAgainst(Units.Inches, best));
    }

    [Fact]
    public void ALayoutPlacingFewerParts_SaysSoBesideItsSheetArea()
    {
        var stock = Stock();
        var best = Layout(Sheet(stock, (0, 0)), Sheet(stock, (0, 0), (0, 28)));
        var fewer = Layout(Sheet(stock, (0, 0), (0, 28)));

        Assert.Contains("· 32 sq ft (−50.0% vs best, 1 fewer part) ·", fewer.SummaryAgainst(Units.Inches, best));
    }

    [Fact]
    public void ADifferenceTooSmallToRound_IsStillShownWhenTheAreasPrintApart()
    {
        // 3,200 against 3,200.67 sq ft: 0.02% apart.
        static NestLayoutChoice Of(double width) =>
            Layout(Sheet(new NestPlateStock("big", new Size(width, 960), quantity: null, partSpacing: 0.25), (0, 0)));
        var best = Of(480);
        var wider = Of(480.1);
        var tiny = Of(480.001);

        Assert.Equal("+<0.1%", wider.AreaVersus(best));
        Assert.Contains("· 3,200.7 sq ft (+<0.1% vs best) ·", wider.SummaryAgainst(Units.Inches, best));
        // 3,200.0067 sq ft prints as 3,200, as the best's does.
        Assert.Contains("· 3,200 sq ft (same as best) ·", tiny.SummaryAgainst(Units.Inches, best));
    }

    [Fact]
    public void AMetricNestGivesItsSheetAreaInSquareMeters()
    {
        // 1500 x 3000 mm is 4.5 m².
        var stock = new NestPlateStock("metric", new Size(1500, 3000), quantity: null, partSpacing: 5);
        var layout = Layout(Sheet(stock, (0, 0)), Sheet(stock, (0, 0)));

        Assert.Equal("9 m²", layout.SheetAreaText(Units.Millimeters));
        Assert.Contains("· 9 m² ·", layout.SummaryAgainst(Units.Millimeters));
    }

    [Fact]
    public void ANewBestReplacesItsFamilyAndKeepsTheOtherDirection()
    {
        var stock = Stock();
        var choices = new NestLayoutChoices();
        var vertical = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0)));
        var horizontal = Layout(Sheet(stock, (0, 0), (40, 0), (86, 0)));
        var tighter = Layout(Sheet(stock, (0, 0), (0, 28), (10.5, 0)));

        Assert.True(choices.Add(vertical, best: true));
        Assert.True(choices.Add(horizontal, best: false));
        Assert.Equal(new[] { vertical, horizontal }, choices.Top);

        // Same sheet count and direction as the old best: it takes its place.
        Assert.True(choices.Add(tighter, best: true));
        Assert.Equal(new[] { tighter, horizontal }, choices.Top);
        Assert.Same(tighter, choices.Best);
    }

    [Fact]
    public void AnAlternativeNeverDisplacesTheBestOfItsFamily_AndOnlyABetterOneDisplacesAnother()
    {
        var stock = Stock();
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0)));
        var sameFamily = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0), (10, 28)));
        var row = Layout(Sheet(stock, (0, 0), (86, 0)));
        var fullerRow = Layout(Sheet(stock, (0, 0), (40, 0), (86, 0)));

        choices.Add(best, best: true);
        Assert.False(choices.Add(sameFamily, best: false));
        Assert.True(choices.Add(row, best: false));
        Assert.False(choices.Add(Layout(Sheet(stock, (0, 0), (86, 0))), best: false));
        Assert.True(choices.Add(fullerRow, best: false));

        Assert.Equal(new[] { best, fullerRow }, choices.Top);
    }

    private static NestPlateStock Stock(string id, double width, double length) =>
        new(id, new Size(width, length), quantity: null, partSpacing: 0.25, quadrant: 1);

    [Fact]
    public void ADifferentArrangementOnAnotherSheetSize_IsAFamilyOfItsOwn()
    {
        var stock = Stock();
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0)));
        // Three high: only the wider sheet holds it.
        var onWider = Layout(Sheet(Stock("wide", 60, 120), (0, 0), (0, 20), (0, 40)));

        choices.Add(best, best: true);
        Assert.True(choices.Add(onWider, best: false));
        // The size is what counts, not the stock row it came from.
        Assert.False(choices.Add(Layout(Sheet(Stock("drop", 48, 96), (0, 0), (0, 28), (10.5, 0))), best: false));

        Assert.Equal(new[] { best, onWider }, choices.Top);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheBestLayoutOnALargerSheet_IsNotAnAlternative(bool largerFirst)
    {
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(Stock(), (0, 0), (0, 28), (10, 0)));
        var onLonger = Layout(Sheet(Stock("long", 48, 120), (0, 0), (0, 28), (10, 0)));

        // Engines report the larger copies of a plan before the plan itself.
        if (largerFirst)
            choices.Add(onLonger, best: false);
        choices.Add(best, best: true);
        if (!largerFirst)
            Assert.False(choices.Add(onLonger, best: false));

        Assert.Equal(new[] { best }, choices.Top);
    }

    [Fact]
    public void ALayoutKnownOnASmallerSheet_IsNotOfferedOnALargerOne_AndTheNextOfItsFamilyIs()
    {
        var longer = Stock("long", 48, 120);
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(Stock(), (0, 0), (0, 28), (10, 0)));
        var onLonger = Layout(Sheet(longer, (0, 0), (0, 20), (11, 0)));
        var needsLonger = Layout(Sheet(longer, (0, 0), (0, 28), (88, 0)));

        choices.Add(best, best: true);
        choices.Add(needsLonger, best: false);
        choices.Add(onLonger, best: false);
        Assert.Equal(new[] { best, onLonger }, choices.Top);

        // The same arrangement also fits the best's size. It loses to the best there, but the
        // longer sheet is no longer a reason to offer it.
        Assert.True(choices.Add(Layout(Sheet(Stock(), (0, 0), (0, 20), (11, 0))), best: false));
        Assert.Equal(new[] { best, needsLonger }, choices.Top);
    }

    [Fact]
    public void ABestOnTheLargerSheet_HidesItsCopyOnTheSmallerOne()
    {
        // Salvage credit or sheet costs can make the larger sheet the engine's pick.
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(Stock("long", 48, 120), (0, 0), (0, 28), (10, 0)));

        choices.Add(Layout(Sheet(Stock(), (0, 0), (0, 28), (10, 0))), best: false);
        choices.Add(best, best: true);

        Assert.Equal(new[] { best }, choices.Top);
    }

    [Fact]
    public void ALastSheetOfAnotherSize_IsStillTheSameArrangement()
    {
        var stock = Stock();
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(stock, (0, 0), (0, 28)) with { Quantity = 2 });
        var lastOnLonger = Layout(Sheet(stock, (0, 0), (0, 28)), Sheet(Stock("long", 48, 120), (0, 0), (0, 28)));

        choices.Add(best, best: true);

        Assert.False(choices.Add(lastOnLonger, best: false));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void InEveryQuadrant_ACopyOnALargerSheetIsNotAnAlternative(int quadrant)
    {
        // Packed from the sheet's lower-left corner, which is not the origin outside quadrant 1.
        ProposedPlate Packed(double width, double length)
        {
            var x = quadrant is 2 or 3 ? -length : 0;
            var y = quadrant is 3 or 4 ? -width : 0;
            var stock = new NestPlateStock($"{width}x{length}", new Size(width, length), quantity: null,
                partSpacing: 0.25, quadrant: quadrant);
            return Sheet(stock, (x, y), (x, y + 28), (x + 10, y));
        }
        var choices = new NestLayoutChoices();
        var best = Layout(Packed(48, 96));

        choices.Add(best, best: true);

        Assert.False(choices.Add(Layout(Packed(48, 120)), best: false));
        Assert.False(choices.Add(Layout(Packed(60, 120)), best: false));
        Assert.Equal(new[] { best }, choices.Top);
    }

    [Fact]
    public void TheOrderOfPartsAndSheets_DoesNotMakeAnotherArrangement()
    {
        var stock = Stock();
        var longer = Stock("long", 48, 120);
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(stock, (0, 0), (0, 28)) with { Quantity = 2 }, Sheet(stock, (0, 0), (40, 0), (86, 0)));
        var reordered = Layout(Sheet(stock, (0, 28), (0, 0)), Sheet(stock, (86, 0), (0, 0), (40, 0)),
            Sheet(longer, (0, 0), (0, 28)));

        choices.Add(best, best: true);

        Assert.False(choices.Add(reordered, best: false));
    }

    [Fact]
    public void TheListIsCappedBestFirstThenByPartsPlaced()
    {
        var stock = Stock();
        var choices = new NestLayoutChoices(capacity: 2);
        var best = Layout(Sheet(stock, (0, 0), (0, 28)));
        var twoSheets = Layout(Sheet(stock, (0, 0)), Sheet(stock, (0, 0)));
        var row = Layout(Sheet(stock, (0, 0), (40, 0), (86, 0)));

        choices.Add(best, best: true);
        choices.Add(twoSheets, best: false);
        choices.Add(row, best: false);

        Assert.Equal(new[] { best, row }, choices.Top);
    }

    [Fact]
    public void BestsGrowingASheetAtATime_OfferOnlyTheLatest()
    {
        // Lattice and the other fixed-strategy engines report their committed sheets after each commit.
        var stock = Stock();
        var first = Sheet(stock, (0, 0), (0, 28), (10, 0));
        var second = Sheet(stock, (0, 0), (40, 0));
        var third = Sheet(stock, (0, 0));
        var choices = new NestLayoutChoices();
        var whole = Layout(first, second, third);

        choices.Add(Layout(first), best: true);
        choices.Add(Layout(first, second), best: true);
        choices.Add(whole, best: true);

        Assert.Equal(new[] { whole }, choices.Top);
        // The engine's own result, the same sheets again, leaves it the one layout.
        var result = Layout(first, second, third);
        choices.Add(result, best: true);
        Assert.Equal(new[] { result }, choices.Top);
    }

    [Fact]
    public void ALayoutCutShortOfTheBest_IsNotAnAlternative()
    {
        var stock = Stock();
        var first = Sheet(stock, (0, 0), (0, 28), (10, 0));
        var second = Sheet(stock, (0, 0), (40, 0));
        var choices = new NestLayoutChoices();
        var best = Layout(first, second);

        choices.Add(best, best: true);

        Assert.False(choices.Add(Layout(second), best: false));
        Assert.Equal(new[] { best }, choices.Top);
    }

    [Fact]
    public void AnotherLayoutOnFewerSheets_IsStillAnAlternative()
    {
        // Its one sheet is none of the best's, so it is not the best cut short.
        var stock = Stock();
        var choices = new NestLayoutChoices();
        var best = Layout(Sheet(stock, (0, 0), (0, 28), (10, 0)), Sheet(stock, (0, 0), (40, 0)));
        var other = Layout(Sheet(stock, (0, 0), (40, 0), (86, 0)));

        choices.Add(best, best: true);
        choices.Add(other, best: false);

        Assert.Equal(new[] { best, other }, choices.Top);
    }

    [Fact]
    public void LayoutReports_CarryEveryPlanAndMarkTheBest()
    {
        var reports = new List<NestLayoutReport>();
        var described = new List<OpenNest.Engine.NestProgress>();
        var progress = JobEngineNest.CreateLayoutProgress("Irregular", new Inline<OpenNest.Engine.NestProgress>(described.Add),
            new Inline<NestLayoutReport>(reports.Add));
        var sheets = new[] { Sheet(Stock(), (0, 0)) };
        NestPipelineResult Accept(CancellationToken _) => null!;

        progress.Report(new NestJobProgress(NestJobStage.PlanImproved, "s", 0, 0, 0) { PlanSheets = sheets, AcceptPlan = Accept });
        progress.Report(new NestJobProgress(NestJobStage.PlanAlternative, "s", 0, 0, 0) { PlanSheets = sheets, AcceptPlan = Accept });

        Assert.Empty(described);
        Assert.Equal(new[] { true, false }, reports.Select(r => r.Best));
        Assert.All(reports, r => Assert.Same(sheets, r.Layout.Sheets));
        Assert.All(reports, r => Assert.NotNull(r.Layout.Accept));
    }

    [Fact]
    public void AnAlternativePlan_IsNeverDescribedAsAStage()
    {
        var described = new List<OpenNest.Engine.NestProgress>();

        JobEngineNest.CreateProgress("Irregular", new Inline<OpenNest.Engine.NestProgress>(described.Add))
            .Report(new NestJobProgress(NestJobStage.PlanAlternative, "s", 0, 0, 0) { PlanSheets = [] });

        Assert.Empty(described);
    }

    private sealed class Inline<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
