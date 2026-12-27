using OpenNest.CNC;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>Filler parts top up plates that already hold parts, in whole sets at a ratio.</summary>
public class FillerSearchTests
{
    /// <summary>More of each part than any plate here can take.</summary>
    private const int Plenty = 200;

    private sealed class Recorder<T>(Action<T>? then = null) : List<T>, IProgress<T>
    {
        public void Report(T value)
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

    private static Program Triangle(double x, double y)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(x, 0);
        program.LineTo(0, y);
        program.LineTo(0, 0);
        return program;
    }

    private static FillerPart Filler(string name, double x, double y, int ratio = 1) =>
        new(new NestItem { Drawing = new Drawing(name, Rectangle(x, y)) }, ratio);

    /// <summary>A strip of 5 x 5 cells with no spacing, a part already in the first.</summary>
    private static Plate Strip(int freeCells, int quantity = 1)
    {
        var plate = new Plate(new Size(5, 5 * (freeCells + 1))) { Quantity = quantity };
        plate.Parts.Add(new Part(new Drawing("placed", Rectangle(5, 5)), new Vector(0, 0)));
        return plate;
    }

    private static Plate PlateWithCorner(double width, double length, double x, double y)
    {
        var plate = new Plate(new Size(width, length));
        plate.Parts.Add(new Part(new Drawing("placed", Rectangle(x, y)), new Vector(0, 0)));
        return plate;
    }

    private static FillerPart Cell(string name, int ratio = 1) => Filler(name, 5, 5, ratio);

    /// <summary>A plate with spacings and room for several <see cref="Uneven"/> parts.</summary>
    private static Plate Roomy()
    {
        var plate = new Plate(new Size(30, 60))
        {
            PartSpacing = 0.25,
            EdgeSpacing = new Spacing(0.5, 0.5),
        };
        plate.Parts.Add(new Part(new Drawing("placed", Rectangle(14, 12)), new Vector(0.5, 0.5)));
        return plate;
    }

    private static FillerPart[] Uneven(int secondRatio) =>
        new[] { Filler("large", 11, 9), Filler("small", 6, 4, secondRatio) };

    private static FillerFillResult Search(IReadOnlyList<Plate> plates, FillerPart[] fillers,
        IProgress<LeftoverFillReport>? layouts = null, IProgress<NestProgress>? progress = null,
        CancellationToken token = default)
    {
        var result = FillerSearch.Run(plates, fillers, PlateFillService.DefaultStrategy, progress,
            layouts, token);
        Assert.Empty(result.Layout.Violations);
        AssertClear(result);
        return result;
    }

    private static LeftoverFillResult AskForPlenty(Plate plate, params FillerPart[] fillers) =>
        LeftoverFillSearch.Run(new[] { plate },
            fillers.Select(f => f.Item.WithQuantity(Plenty)).ToList(),
            PlateFillService.DefaultStrategy, null, null, default);

    /// <summary>The leftover searches run: each one names its second part order once.</summary>
    private static int FillsTried(IEnumerable<NestProgress> progress) =>
        progress.Count(p => p.Description?.StartsWith("Trying part order 2,") == true);

    private static int[] Counts(LeftoverFillResult layout, FillerPart[] fillers)
    {
        var placed = layout.Placed();
        return fillers.Select(f => placed.GetValueOrDefault(f.Item.Drawing)).ToArray();
    }

    private static int[] Extras(FillerFillResult result, FillerPart[] fillers)
    {
        var extras = result.Extras(fillers);
        return fillers.Select(f => extras[f.Item.Drawing]).ToArray();
    }

    /// <summary>Checks the spacings on the parts' boxes, exact for square-on rectangles.</summary>
    private static void AssertClear(FillerFillResult result)
    {
        const double slack = 1e-4;
        foreach (var fill in result.Layout.Plates)
        {
            var plate = fill.Plate;
            var parts = fill.Occupants.Concat(fill.Parts).ToList();
            for (var i = fill.Occupants.Count; i < parts.Count; i++)
            {
                var box = parts[i].BoundingBox;
                Assert.True(box.Left >= plate.EdgeSpacing.Left - slack);
                Assert.True(box.Bottom >= plate.EdgeSpacing.Bottom - slack);
                Assert.True(box.Right <= plate.Size.Length - plate.EdgeSpacing.Right + slack);
                Assert.True(box.Top <= plate.Size.Width - plate.EdgeSpacing.Top + slack);
                foreach (var other in parts.Take(i).Select(part => part.BoundingBox))
                {
                    var gapX = System.Math.Max(other.Left - box.Right, box.Left - other.Right);
                    var gapY = System.Math.Max(other.Bottom - box.Top, box.Bottom - other.Top);
                    Assert.True(System.Math.Max(gapX, gapY) >= plate.PartSpacing - slack);
                }
            }
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void TheRatioHoldsWherePlentyOfBothWouldNotKeepIt(int secondRatio)
    {
        var plate = Roomy();
        var fillers = Uneven(secondRatio);
        var plenty = Counts(AskForPlenty(plate, fillers), fillers);
        var plentySets = System.Math.Min(plenty[0], plenty[1] / secondRatio);
        Assert.True(plenty[0] > plentySets + 1 || plenty[1] > (plentySets + 1) * secondRatio,
            $"plenty kept the ratio: {plenty[0]} and {plenty[1]}");

        var result = Search(new[] { plate }, fillers);

        var counts = Counts(result.Layout, fillers);
        Assert.True(result.Sets > plentySets, $"{result.Sets} sets, {plentySets} with plenty");
        Assert.Equal(result.Sets, System.Math.Min(counts[0], counts[1] / secondRatio));
        Assert.InRange(counts[0], result.Sets, result.Sets + 1);
        Assert.InRange(counts[1], result.Sets * secondRatio, (result.Sets + 1) * secondRatio);
    }

    [Fact]
    public void AnExtraGoesInPastTheLastWholeSet()
    {
        var fillers = new[] { Cell("a"), Cell("b") };

        var result = Search(new[] { Strip(7) }, fillers);

        Assert.Equal(3, result.Sets);
        Assert.Equal(new[] { 0, 1 }, Extras(result, fillers).Order());
    }

    [Fact]
    public void PartsPastOneMoreSetAreNotAdded()
    {
        // 18 long: nine narrow parts alone, or two wide ones with up to four narrow ones.
        var plate = PlateWithCorner(5.9, 23, 5, 5);
        var fillers = new[] { Cell("wide"), Filler("narrow", 2, 5) };
        Assert.Equal(new[] { 0, 9 }, Counts(AskForPlenty(plate, fillers), fillers));

        var result = Search(new[] { plate }, fillers);

        Assert.Equal(2, result.Sets);
        Assert.Equal(new[] { 0, 1 }, Extras(result, fillers));
    }

    [Fact]
    public void OneFillerIsAskedForOnce()
    {
        var progress = new Recorder<NestProgress>();

        // Half the area is wasted, so the free area allows more than fit.
        var result = Search(new[] { PlateWithCorner(9, 45, 5, 5) }, new[] { Cell("a") },
            progress: progress);

        Assert.Equal(8, result.Sets);
        Assert.Single(progress);
    }

    [Fact]
    public void ARefusedRequestIsNotCutDownOneSetAtATime()
    {
        var progress = new Recorder<NestProgress>();

        var result = Search(new[] { PlateWithCorner(9, 85, 5, 5) },
            new[] { Cell("wide"), Filler("narrow", 4.6, 5) }, progress: progress);

        Assert.Equal(8, result.Sets);
        Assert.InRange(FillsTried(progress), 1, 5);
    }

    [Fact]
    public void RoomForLessThanOneSetStillTakesAnExtra()
    {
        var fillers = new[] { Cell("a"), Cell("b") };

        var result = Search(new[] { Strip(1) }, fillers);

        Assert.Equal(0, result.Sets);
        Assert.Equal(new[] { 0, 1 }, Extras(result, fillers).Order());
    }

    [Theory]
    [InlineData(1, 7, 0)]
    [InlineData(2, 3, 1)]
    public void OneFillerFillsAsFarAsADirectFill(int ratio, int sets, int extra)
    {
        var fillers = new[] { Cell("a", ratio) };
        Assert.Equal(new[] { 7 }, Counts(AskForPlenty(Strip(7), fillers), fillers));

        var result = Search(new[] { Strip(7) }, fillers);

        Assert.Equal(sets, result.Sets);
        Assert.Equal(new[] { extra }, Extras(result, fillers));
    }

    [Fact]
    public void OnlyNewCopiesOfAPlacedPartCount()
    {
        var plate = Strip(4);
        var placed = plate.Parts[0].BaseDrawing;
        var fillers = new[] { new FillerPart(new NestItem { Drawing = placed }, 1), Cell("b") };

        var result = Search(new[] { plate }, fillers);

        Assert.Equal(2, result.Sets);
        Assert.Equal(new[] { 2, 2 }, Counts(result.Layout, fillers));
    }

    [Theory]
    [InlineData(2, 3, 0)]
    [InlineData(3, 3, 3)]
    [InlineData(4, 6, 0)]
    public void ARepeatedPlateTakesAPartOnEveryCopy(int freeCells, int sets, int extra)
    {
        var fillers = new[] { Cell("a"), Cell("b") };

        var result = Search(new[] { Strip(freeCells, quantity: 3) }, fillers);

        Assert.Equal(sets, result.Sets);
        Assert.Equal(new[] { 0, extra }, Extras(result, fillers).Order());
    }

    [Fact]
    public void ARepeatedPlateIsNotAskedForTheSameLayoutAgain()
    {
        var progress = new Recorder<NestProgress>();

        var result = Search(new[] { Strip(4, quantity: 12) }, new[] { Cell("a"), Cell("b") },
            progress: progress);

        Assert.Equal(24, result.Sets);
        Assert.InRange(FillsTried(progress), 1, 3);
    }

    [Theory]
    [InlineData(23, 19, 10, 0, 4, 5, 7.5, 3.5, 2, 9.5, 5.5, 3, 15)]
    [InlineData(22, 16, 9, 0, 3, 3, 9, 5.5, 2, 7, 7, 2, 13)]
    [InlineData(12, 16, 7, 0.25, 3, 2, 9, 5.5, 2, 5, 5.5, 4, 3)]
    [InlineData(22, 14, 4, 0.25, 4, 2, 9.5, 3, 1, 7.5, 3.5, 3, 8)]
    public void ARepeatedPlateIsAskedForEveryCountThatChangesIt(double width, double length,
        int quantity, double spacing, double placedX, double placedY, double firstX, double firstY,
        int firstRatio, double secondX, double secondY, int secondRatio, int sets)
    {
        var plate = PlateWithCorner(width, length, placedX, placedY);
        plate.Quantity = quantity;
        plate.PartSpacing = spacing;
        var fillers = new[]
        {
            Filler("first", firstX, firstY, firstRatio),
            Filler("second", secondX, secondY, secondRatio),
        };

        Assert.Equal(sets, Search(new[] { plate }, fillers).Sets);
    }

    [Fact]
    public void ARepeatedPlateWithoutRoomForASetStillTakesAnExtra()
    {
        // The small part's area says one set, too few to put a part on every copy.
        var fillers = new[] { Filler("small", 1, 1), Filler("wide", 6, 6) };

        var result = Search(new[] { Strip(8, quantity: 10) }, fillers);

        Assert.Equal(0, result.Sets);
        Assert.Equal(new[] { 10, 0 }, Extras(result, fillers));
    }

    [Fact]
    public void PlacedPartsLeaveLessToAskFor()
    {
        var progress = new Recorder<NestProgress>();

        var result = Search(new[] { PlateWithCorner(5, 100, 90, 5) },
            new[] { Cell("a"), Cell("b") }, progress: progress);

        Assert.Equal(1, result.Sets);
        Assert.InRange(FillsTried(progress), 1, 2);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(10, 20)]
    public void AMissDoesNotHideALargerCountThatFits(int quantity, int sets)
    {
        var plate = PlateWithCorner(20, 14, 2, 2);
        plate.Quantity = quantity;
        var fillers = new[] { Filler("a", 10, 10), Filler("b", 4, 2) };

        Assert.Equal(sets, Search(new[] { plate }, fillers).Sets);
    }

    [Fact]
    public void ARepeatedPlateIsReachedPastTheSetsOneCopyHolds()
    {
        var single = PlateWithCorner(23, 24, 2, 5);
        var repeated = PlateWithCorner(16, 23, 2, 5);
        repeated.Quantity = 3;
        var fillers = new[] { Filler("a", 9, 9), Filler("b", 10, 6) };

        Assert.Equal(7, Search(new[] { single, repeated }, fillers).Sets);
    }

    [Fact]
    public void OccupiedPlatesShareTheSets()
    {
        var fillers = new[] { Cell("a"), Cell("b") };
        var plates = new[] { Strip(3), Strip(3) };
        Assert.Equal(1, Search(new[] { plates[0] }, fillers).Sets);

        var result = Search(plates, fillers);

        Assert.Equal(3, result.Sets);
        Assert.Equal(2, result.Layout.Plates.Count);
    }

    /// <summary>A plate that can take no part: its own overhangs the edge spacing, so any more
    /// puts the part area past the work area.</summary>
    private static Plate Overhung() => new(new Size(10, 10))
    {
        EdgeSpacing = new Spacing(1, 1),
        Parts = { new Part(new Drawing("placed", Rectangle(10, 6)), new Vector(0, 0)) },
    };

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 22)]
    public void APlateThatCanTakeNoPartDoesNotStopTheOthers(int fillerCount, int sets)
    {
        var open = new Plate(new Size(20, 30)) { EdgeSpacing = new Spacing(1, 1) };
        open.Parts.Add(new Part(new Drawing("placed", Rectangle(4, 4)), new Vector(1, 1)));
        var outlined = Strip(2);
        outlined.Outline = new SheetOutline(new[]
        {
            new Vector(0, 0), new Vector(15, 0), new Vector(0, 5),
        });
        var fillers = new[] { Filler("a", 4, 3), Filler("b", 3, 3) }.Take(fillerCount).ToArray();
        var progress = new Recorder<NestProgress>();

        var result = Search(new[] { outlined, Overhung(), open }, fillers, progress: progress);

        Assert.Equal(sets, result.Sets);
        Assert.Same(open, Assert.Single(result.Layout.Plates).Plate);
        Assert.Same(outlined, Assert.Single(result.Layout.Skipped));
        Assert.All(progress, p => Assert.Equal(3, p.PlateNumber));
        Assert.InRange(FillsTried(progress), 0, 5);
    }

    [Fact]
    public void APlateThatCanTakeOnlyAFewPartsDoesNotStopTheOthers()
    {
        var open = new Plate(new Size(24, 36)) { EdgeSpacing = new Spacing(1, 1) };
        open.Parts.Add(new Part(new Drawing("placed", Rectangle(4, 4)), new Vector(1, 1)));
        // The overhung plate has part area left for one small part.
        var fillers = new[] { Filler("a", 4, 3), Filler("small", 2, 2) };
        var alone = Search(new[] { open }, fillers).Sets;
        var layouts = new Recorder<LeftoverFillReport>();

        var result = Search(new[] { Overhung(), open }, fillers, layouts);

        Assert.True(alone > 0);
        Assert.Equal(alone, result.Sets);
        Assert.Same(result.Layout, layouts[^1].Layout);
        Assert.Distinct(layouts.Select(report => report.Layout));
    }

    [Fact]
    public void ARefusedRequestEndsWhenNoPlateIsToBlame()
    {
        // Filled as far as it goes the plate keeps the rules; a smaller request does not.
        var plate = PlateWithCorner(20, 19, 8, 5);
        plate.EdgeSpacing = new Spacing(0.5, 0.5);
        plate.Parts[0].Location = new Vector(0.5, 0.5);
        var fillers = new[]
        {
            new FillerPart(new NestItem { Drawing = new Drawing("t", Triangle(2.5, 3.5)) }, 1),
            Filler("large", 8.5, 7.5),
        };

        var result = FillerSearch.Run(new[] { plate }, fillers, PlateFillService.DefaultStrategy,
            null, null, default);

        Assert.Empty(result.Layout.Violations);
        Assert.True(result.Sets > 0);
    }

    [Fact]
    public void APlateWithPartAreaLeftForOneCopyIsUsed()
    {
        Assert.Equal(1, Search(new[] { Overhung() }, new[] { Filler("small", 2, 2) }).Sets);
    }

    [Fact]
    public void APlateThatCanTakeOnlyAFewPartsDoesNotCostAFillPerSet()
    {
        var open = PlateWithCorner(24, 36, 4, 4);
        open.PartSpacing = 0.25;
        open.EdgeSpacing = new Spacing(1, 1);
        var fillers = new[] { Filler("a", 4, 3), Filler("small", 2, 2) };
        var progress = new Recorder<NestProgress>();
        var alone = Search(new[] { open }, fillers).Sets;

        var result = Search(new[] { Overhung(), open }, fillers, progress: progress);

        Assert.Equal(alone, result.Sets);
        Assert.InRange(FillsTried(progress), 1, 9);
    }

    /// <summary>A plate whose own part overhangs the edge spacing, with part area left for 56
    /// square inches though more is free.</summary>
    private static Plate Tight()
    {
        var plate = PlateWithCorner(20, 20, 20, 10);
        plate.EdgeSpacing = new Spacing(2, 2);
        return plate;
    }

    [Theory]
    [InlineData(1, 14, 0)]
    [InlineData(3, 4, 2)]
    [InlineData(50, 0, 14)]
    public void TheRatioOfASingleFillerOnlyCountsTheSets(int ratio, int sets, int extra)
    {
        var fillers = new[] { Filler("a", 2, 2, ratio) };

        var result = Search(new[] { Tight() }, fillers);

        Assert.Equal(sets, result.Sets);
        Assert.Equal(new[] { extra }, Extras(result, fillers));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void APlateAlreadyPastItsPartAreaIsFilledAsFarAsADirectFill(int ratio)
    {
        // The placed part covers more than the work area, so the part area is not checked.
        var plate = PlateWithCorner(13, 11, 11, 8);
        plate.EdgeSpacing = new Spacing(2, 2);
        var fillers = new[] { Filler("a", 2.5, 1.5, ratio) };
        Assert.Equal(new[] { 5 }, Counts(AskForPlenty(plate, fillers), fillers));

        Assert.Equal(new[] { 5 }, Counts(Search(new[] { plate }, fillers).Layout, fillers));
    }

    [Fact]
    public void APlateThatCanTakeOnlyAFewPartsDoesNotStopAnExtra()
    {
        var fillers = new[] { Cell("a", 3), Cell("b", 3) };

        var result = Search(new[] { Tight(), Strip(1) }, fillers);

        Assert.Equal(0, result.Sets);
        Assert.Equal(new[] { 0, 1 }, Extras(result, fillers).Order());
    }

    [Fact]
    public void APlateThatCanTakeOnlyAFewPartsIsKeptWhenItHoldsMore()
    {
        // Part area for three on the overhung plate, room for two on the other.
        var overhung = PlateWithCorner(10, 10, 10, 5);
        overhung.EdgeSpacing = new Spacing(1, 1);
        var plates = new[] { overhung, PlateWithCorner(5, 7, 5, 5) };

        var layouts = new Recorder<LeftoverFillReport>();

        var result = Search(plates, new[] { Filler("a", 2, 2) }, layouts);

        Assert.Equal(3, result.Sets);
        Assert.Same(result.Layout, layouts[^1].Layout);
        Assert.Same(overhung, Assert.Single(result.Layout.Plates).Plate);
    }

    [Fact]
    public void ARefusedRequestIsNotRepeatedOnARepeatedPlate()
    {
        // Eight fit by position, but the overhang leaves part area for three.
        var plate = PlateWithCorner(10, 10, 10, 5);
        plate.EdgeSpacing = new Spacing(1, 1);
        plate.Quantity = 12;
        var progress = new Recorder<NestProgress>();

        var layouts = new Recorder<LeftoverFillReport>();

        var result = Search(new[] { plate }, new[] { Filler("a", 2, 2) }, layouts, progress);

        Assert.Equal(36, result.Sets);
        Assert.Same(result.Layout, Assert.Single(layouts).Layout);
        Assert.Equal(2, progress.Count);
    }

    [Fact]
    public void APlateWhereOneFillerOnlyTouchesItsNeighborIsUsed()
    {
        // The layout check once refused a single triangle here, where it only touches the part
        // beside it, but took two.
        var plate = PlateWithCorner(14, 22, 8.5, 2.5);
        var item = new NestItem { Drawing = new Drawing("triangle", Triangle(3, 5)) };
        LeftoverFillResult Ask(int copies) => PlateLeftoverFill.Run(new[] { plate },
            new[] { item.WithQuantity(copies) }, PlateFillService.DefaultStrategy, null, default);
        foreach (var copies in new[] { 1, 2 })
        {
            var layout = Ask(copies);
            Assert.Empty(layout.Violations);
            Assert.Equal(copies, layout.Placed()[item.Drawing]);
        }

        var result = FillerSearch.Run(new[] { plate }, new[] { new FillerPart(item, 1) },
            PlateFillService.DefaultStrategy, null, null, default);

        Assert.Empty(result.Layout.Violations);
        Assert.True(result.Sets >= 2);
    }

    [Fact]
    public void APlateThatTakesOnlyOneOfTheFillersIsUsed()
    {
        var fillers = new[] { Filler("long", 10, 5), Cell("short") };

        var result = Search(new[] { Strip(1), Strip(2) }, fillers);

        Assert.Equal(1, result.Sets);
        Assert.Equal(2, result.Layout.Plates.Count);
    }

    [Fact]
    public void ARepeatedPlateThatCanTakeNoPartDoesNotLoosenTheRatio()
    {
        var full = Strip(0, quantity: 50);
        var strip = PlateWithCorner(5.9, 23, 5, 5);
        var fillers = new[] { Cell("wide"), Filler("narrow", 2, 5) };
        var progress = new Recorder<NestProgress>();

        var result = Search(new[] { full, strip }, fillers, progress: progress);

        Assert.Equal(2, result.Sets);
        Assert.Equal(new[] { 0, 1 }, Extras(result, fillers));
        Assert.InRange(FillsTried(progress), 1, 5);
    }

    /// <summary>Plates that stop the search as soon as the first one is read.</summary>
    private sealed class StoppingPlates(Plate[] plates, CancellationTokenSource stop)
        : IReadOnlyList<Plate>
    {
        public int Read { get; private set; }

        public int Count => plates.Length;

        public Plate this[int index] => plates[index];

        public IEnumerator<Plate> GetEnumerator()
        {
            foreach (var plate in plates)
            {
                Read++;
                stop.Cancel();
                yield return plate;
            }
        }

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() =>
            GetEnumerator();
    }

    [Fact]
    public void StoppingIsHeardWhilePlatesAreTriedOut()
    {
        using var stop = new CancellationTokenSource();
        var plates = new StoppingPlates(new[] { Strip(2), Strip(2) }, stop);

        Assert.ThrowsAny<OperationCanceledException>(
            () => Search(plates, new[] { Cell("a") }, token: stop.Token));

        Assert.Equal(1, plates.Read);
    }

    [Fact]
    public void MessagesKeepTheNestsPlateNumbers()
    {
        var progress = new Recorder<NestProgress>();

        Search(new[] { new Plate(new Size(5, 5)), Strip(2) }, new[] { Cell("a"), Cell("b") },
            progress: progress);

        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal(2, p.PlateNumber));
    }

    [Fact]
    public void NoRoomPlacesNothing()
    {
        var fillers = new[] { Filler("a", 6, 6), Filler("b", 7, 7) };
        var layouts = new Recorder<LeftoverFillReport>();

        var empty = new Plate(new Size(5, 5));
        foreach (var plates in new[] { new[] { Strip(2) }, new[] { empty }, [] })
        {
            var result = Search(plates, fillers, layouts);
            Assert.Equal(0, result.Sets);
            Assert.Empty(result.Layout.Plates);
            Assert.Equal(new[] { 0, 0 }, Extras(result, fillers));
        }
        Assert.Empty(layouts);
    }

    [Fact]
    public void AFillerWithoutAnAreaPlacesNothing()
    {
        var fillers = new[] { new FillerPart(new NestItem { Drawing = new Drawing("line") }, 1) };

        Assert.Same(FillerFillResult.Empty, Search(new[] { Strip(2) }, fillers));
    }

    [Fact]
    public void EachReportedLayoutBeatsTheOneBefore()
    {
        var fillers = Uneven(1);
        var layouts = new Recorder<LeftoverFillReport>();

        var result = Search(new[] { Roomy() }, fillers, layouts);

        Assert.Same(result.Layout, layouts[^1].Layout);
        Assert.All(layouts, report => Assert.True(report.Best));
        var ranks = layouts.Select(report => Counts(report.Layout, fillers))
            .Select(counts => (counts.Min(), counts[0] * 99 + counts[1] * 24)).ToList();
        Assert.Equal(ranks.Distinct().Order(), ranks);

        // Both part orders fill the strip alike: the first one stays.
        var alike = new Recorder<LeftoverFillReport>();
        Search(new[] { Strip(4) }, new[] { Cell("a"), Cell("b") }, alike);
        Assert.Single(alike);
    }

    [Fact]
    public void FillersThatMakeNoSenseAreRefused()
    {
        var plates = new[] { Strip(2) };
        var a = Cell("a");

        Assert.Throws<ArgumentNullException>(() => Search(null!, new[] { a }));
        Assert.Throws<ArgumentNullException>(() => Search(plates, null!));
        Assert.Throws<ArgumentException>(() => Search(plates, Array.Empty<FillerPart>()));
        Assert.Throws<ArgumentException>(() => Search(plates, new[] { a, null! }));
        var noDrawing = new FillerPart(new NestItem(), 1);
        Assert.Throws<ArgumentException>(() => Search(plates, new[] { noDrawing }));
        var noRatio = a with { Ratio = 0 };
        Assert.Throws<ArgumentOutOfRangeException>(() => Search(plates, new[] { noRatio }));
        Assert.Throws<ArgumentException>(() => Search(plates, new[] { a, a with { Ratio = 2 } }));
    }

    [Fact]
    public void StoppingEndsTheSearch()
    {
        var fillers = new[] { Cell("a"), Cell("b") };
        using var stop = new CancellationTokenSource();
        var layouts = new Recorder<LeftoverFillReport>(_ => stop.Cancel());

        Assert.ThrowsAny<OperationCanceledException>(
            () => Search(new[] { Strip(7) }, fillers, layouts, token: stop.Token));
        Assert.Single(layouts);
        Assert.ThrowsAny<OperationCanceledException>(
            () => Search(Array.Empty<Plate>(), fillers, token: stop.Token));
    }

    [Fact]
    public void ThePlatesAndItemsAreNotChanged()
    {
        var plate = Roomy();
        var occupant = plate.Parts[0];
        plate.Quantity = 2;
        var fillers = Uneven(1);
        fillers[0].Item.Quantity = 5;

        Assert.True(Search(new[] { plate }, fillers).Sets > 0);

        Assert.Same(occupant, Assert.Single(plate.Parts));
        Assert.Equal(new Vector(0.5, 0.5), occupant.Location);
        Assert.Equal(0.25, plate.PartSpacing);
        Assert.Equal(0.5, plate.EdgeSpacing.Left);
        Assert.Equal(2, plate.Quantity);
        Assert.Equal(new[] { 5, 0 }, fillers.Select(f => f.Item.Quantity));
    }
}
