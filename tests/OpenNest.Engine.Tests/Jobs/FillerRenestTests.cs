using OpenNest.CutOffs;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>Strips of 10 x 20 cells: a solve lays the parts side by side.</summary>
public class FillerRenestTests
{
    private sealed class Requests : List<Dictionary<string, int>>
    {
        public NestPipelineResult Solve(IReadOnlyList<NestItem> items, NestPlateStock stock)
        {
            Add(items.ToDictionary(i => i.Drawing.Name, i => i.Quantity));
            return NestPipeline.Run(new NestPipelineRequest("Rectangles", items,
                new[] { stock }, new NestJobOptions(maxPlates: 1, salvageRate: 0)));
        }
    }

    private static Drawing Cell(string name) => new(name, TestDrawingFactory.Rectangle());

    /// <summary>A sheet of <paramref name="cells"/> cells with a cover standing in the middle of
    /// it, half a cell out of step, so the quick fill loses a cell a renest gets back.</summary>
    private static Plate Wasteful(Drawing cover, int cells, int copies = 1)
    {
        var plate = new Plate(new Size(20, 10 * cells)) { Quantity = copies };
        plate.Parts.Add(new Part(cover, new Vector(5, 0)));
        return plate;
    }

    private static List<FillerPart> Fillers(params (Drawing Drawing, int Ratio)[] fillers) =>
        fillers.Select(f => new FillerPart(new NestItem { Drawing = f.Drawing }, f.Ratio)).ToList();

    private static FillerFillResult Quick(IReadOnlyList<Plate> plates, List<FillerPart> fillers) =>
        FillerSearch.Run(plates, fillers, PlateFillService.DefaultStrategy, null, null,
            CancellationToken.None);

    private static FillerRenestResult Run(IReadOnlyList<Plate> plates, List<FillerPart> fillers,
        FillerRenest.Solver solve) =>
        FillerRenest.Run(plates, fillers, Quick(plates, fillers), solve,
            CancellationToken.None);

    private static int CountOn(RenestedPlate plate, Drawing drawing) =>
        plate.Parts.Count(part => ReferenceEquals(part.BaseDrawing, drawing));

    [Fact]
    public void ARenestFitsMoreAndKeepsThePlatesOwnParts()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var plates = new[] { Wasteful(cover, 5) };
        var before = plates[0].Parts.ToList();
        var fillers = Fillers((a, 1));
        Assert.Equal(3, Quick(plates, fillers).Sets);
        var requests = new Requests();

        var result = Run(plates, fillers, requests.Solve);

        Assert.Equal(4, result.Sets);
        Assert.Equal(4, result.Placed[a]);
        var renested = Assert.Single(result.Plates);
        Assert.Equal((1, 4), (CountOn(renested, cover), CountOn(renested, a)));
        Assert.Empty(result.Fill.Plates);
        Assert.Equal(before, plates[0].Parts);
        // Six cells do not fit five by area, so no solve is spent on them.
        Assert.Equal(new Dictionary<string, int> { ["Cover"] = 1, ["A"] = 4 },
            Assert.Single(requests));
    }

    [Fact]
    public void AnExtraCountsTowardTheNextSet()
    {
        var (cover, a, b) = (Cell("Cover"), Cell("A"), Cell("B"));
        var plates = new[] { Wasteful(cover, 5) };
        var requests = new Requests();

        var result = Run(plates, Fillers((a, 1), (b, 1)), requests.Solve);

        // The quick fill holds 1 set and an extra: only the other part is missing.
        Assert.Equal(2, result.Sets);
        Assert.Equal((2, 2), (result.Placed[a], result.Placed[b]));
        Assert.Equal(5, Assert.Single(requests).Values.Sum());
    }

    [Fact]
    public void OnlyThePlateThatFitsMoreIsRenestedAndAFailedOneIsNotAskedAgain()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        // Room for the area of one more, but not for the part.
        var full = new Plate(new Size(20.9, 39.9)) { Quantity = 1 };
        full.Parts.Add(new Part(cover, new Vector(0, 0)));
        var plates = new[] { full, Wasteful(cover, 5), Wasteful(cover, 5) };
        var fillers = Fillers((a, 1));
        var quick = Quick(plates, fillers);
        var asked = new List<Plate>();
        var requests = new Requests();

        var result = FillerRenest.Run(plates, fillers, quick, (items, stock) =>
        {
            asked.Add(plates.First(p => p.Size.Length == stock.Size.Length));
            return requests.Solve(items, stock);
        }, CancellationToken.None);

        Assert.Equal(quick.Sets + 2, result.Sets);
        Assert.Equal(plates.Skip(1), result.Plates.Select(p => p.Plate));
        Assert.Single(asked, plate => ReferenceEquals(plate, full));
        Assert.Equal(quick.Layout.Plates.Where(p => ReferenceEquals(p.Plate, full)),
            result.Fill.Plates);
    }

    [Fact]
    public void ARepeatedPlateCountsEveryCopyAndKeepsItsQuantity()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var nest = new Nest();
        nest.Drawings.Add(cover);
        nest.Drawings.Add(a);
        var plate = Wasteful(cover, 5, copies: 3);
        nest.Plates.Add(plate);

        var result = Run(nest.Plates.ToList(), Fillers((a, 1)), new Requests().Solve);
        var proposal = CurrentPlatesNest.ProposeRenest(nest, result);
        using var manager = new PlateManager(nest);
        var applied = CurrentPlatesNest.Commit(proposal, nest, manager, allowInvalid: false,
            CancellationToken.None, out _);

        Assert.Equal(12, result.Sets);
        Assert.Equal((3, 1), (Assert.Single(proposal.Sheets).Quantity,
            proposal.Sheets[0].ExistingPlateNumber));
        Assert.Same(plate, Assert.Single(applied));
        Assert.Equal((3, 5), (plate.Quantity, plate.Parts.Count));
        Assert.Equal((3, 12), (cover.Quantity.Nested, a.Quantity.Nested));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangingThePlateSinceRefusesTheCommit(bool addPart)
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var nest = new Nest();
        var plate = Wasteful(cover, 5);
        nest.Plates.Add(plate);
        var proposal = CurrentPlatesNest.ProposeRenest(nest,
            Run(nest.Plates.ToList(), Fillers((a, 1)), new Requests().Solve));
        using var manager = new PlateManager(nest);
        if (addPart)
            plate.Parts.Add(new Part(a, new Vector(30, 0)));
        else
            plate.PartSpacing = 0.25;
        var before = plate.Parts.ToList();

        Assert.Throws<InvalidOperationException>(() => CurrentPlatesNest.Commit(proposal, nest,
            manager, allowInvalid: false, CancellationToken.None, out _));

        Assert.Equal(before, plate.Parts);
    }

    [Fact]
    public void ALayoutThatLeavesAPartOutIsNotUsed()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var plates = new[] { Wasteful(cover, 5) };
        var fillers = Fillers((a, 1));

        var result = Run(plates, fillers, (items, stock) => new Requests().Solve(
            items.Append(new NestItem { Drawing = Cell("Too many"), Quantity = 1 }).ToList(),
            stock));

        Assert.Empty(result.Plates);
        Assert.Equal(3, result.Sets);
        Assert.Single(result.Fill.Plates);
    }

    [Theory]
    [InlineData(1, 4)]
    [InlineData(3, 1)]
    [InlineData(5, 0)]
    public void ASingleFillersRatioOnlyChangesHowItIsCounted(int ratio, int sets)
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));

        var result = Run(new[] { Wasteful(cover, 5) }, Fillers((a, ratio)),
            new Requests().Solve);

        Assert.Equal((4, sets), (result.Placed[a], result.Sets));
        Assert.False(result.Stopped);
    }

    [Fact]
    public void APlateTheEngineCannotNestKeepsItsFillAndTheOthersGoOn()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var open = OpenOutline();
        var plates = new[] { Wasteful(open, 5), Wasteful(cover, 5) };

        var result = Run(plates, Fillers((a, 1)), new Requests().Solve);

        Assert.Equal(7, result.Sets);
        Assert.Same(plates[1], Assert.Single(result.Plates).Plate);
        Assert.Same(plates[0], Assert.Single(result.Fill.Plates).Plate);
        var (plate, error) = Assert.Single(result.Errors);
        Assert.Same(plates[0], plate);
        Assert.Contains("closed", error);
    }

    /// <summary>The 10 x 20 cell with a gap in its outline.</summary>
    private static Drawing OpenOutline()
    {
        var program = new OpenNest.CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 20);
        program.LineTo(0, 20);
        program.LineTo(0, 0.25);
        return new Drawing("Open", program);
    }

    [Fact]
    public void StoppingKeepsTheBestFoundSoFar()
    {
        var (cover, a) = (Cell("Cover"), Cell("A"));
        var plates = new[] { Wasteful(cover, 5), Wasteful(cover, 5) };
        var fillers = Fillers((a, 1));
        using var stop = new CancellationTokenSource();
        var solves = 0;

        var result = FillerRenest.Run(plates, fillers, Quick(plates, fillers), (items, stock) =>
        {
            if (++solves == 2)
            {
                stop.Cancel();
                stop.Token.ThrowIfCancellationRequested();
            }
            return new Requests().Solve(items, stock);
        }, stop.Token);

        Assert.Equal(7, result.Sets);
        Assert.True(result.Stopped);
        Assert.Same(plates[0], Assert.Single(result.Plates).Plate);
        Assert.Same(plates[1], Assert.Single(result.Fill.Plates).Plate);
    }

    [Fact]
    public void PlatesWithWorkARenestWouldLoseAreLeftAlone()
    {
        var cover = Cell("Cover");
        Assert.Null(FillerRenest.WhyNot(Wasteful(cover, 5)));

        var cut = Wasteful(cover, 5);
        cut.CutOffs.Add(new CutOff(new Vector(30, 0), CutOffAxis.Vertical));
        Assert.Equal("has cut-offs", FillerRenest.WhyNot(cut));

        var shown = Wasteful(cover, 5);
        shown.SetDisplayOnly(shown.Parts[0], true);
        Assert.Equal("holds display-only parts", FillerRenest.WhyNot(shown));

        var led = Wasteful(cover, 5);
        led.Parts[0].HasManualLeadIns = true;
        Assert.Equal("holds parts with lead-ins", FillerRenest.WhyNot(led));

        var pinless = Wasteful(cover, 5);
        pinless.Parts[0].DrawingPinsOff = true;
        Assert.Equal("holds parts that ignore their drawing's pinned contours",
            FillerRenest.WhyNot(pinless));

        var a = Cell("A");
        var solves = 0;
        var result = Run(new[] { led }, Fillers((a, 1)), (_, _) =>
        {
            solves++;
            throw new InvalidOperationException();
        });
        Assert.Equal((0, 3), (solves, result.Sets));
        Assert.Single(result.Fill.Plates);
    }
}
