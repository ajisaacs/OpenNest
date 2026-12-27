using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Engine;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests.Forms;

public class FillRemainingSpaceTests
{
    private sealed class Recorder : List<NestProgress>, IProgress<NestProgress>
    {
        public void Report(NestProgress value) => Add(value);
    }

    private static Drawing Rectangle(string name, double x, double y, int required = 0)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(x, 0);
        program.LineTo(x, y);
        program.LineTo(0, y);
        program.LineTo(0, 0);
        var drawing = new Drawing(name, program);
        drawing.Quantity.Required = required;
        return drawing;
    }

    /// <summary>A nest with a placed Cover and two unplaced 5 x 5 brackets, and one strip of
    /// 5 x 5 cells per entry of <paramref name="freeCells"/>, a Cover in the first.</summary>
    private static Nest Strips(params int[] freeCells)
    {
        var nest = new Nest("fill");
        var cover = Rectangle("Cover", 5, 5, required: freeCells.Length);
        nest.Drawings.Add(cover);
        nest.Drawings.Add(Rectangle("Bracket A", 5, 5));
        nest.Drawings.Add(Rectangle("Bracket B", 5, 5));
        foreach (var cells in freeCells)
        {
            var plate = new Plate(new Size(5, 5 * (cells + 1))) { Quantity = 1 };
            plate.Parts.Add(new Part(cover, new Vector(0, 0)));
            nest.Plates.Add(plate);
        }
        return nest;
    }

    private static Drawing Find(Nest nest, string name) =>
        nest.Drawings.Single(d => d.Name == name);

    private static FillRemainingSpace Pick(Nest nest, params (string Name, int Ratio)[] fillers)
    {
        var fill = new FillRemainingSpace(nest, nest.Plates[0]);
        foreach (var (name, ratio) in fillers)
        {
            var row = fill.Rows.Single(r => r.DrawingName == name);
            row.Picked = true;
            row.Ratio = ratio;
        }
        return fill;
    }

    private static NestUndoRecorder NewRecorder(Nest nest)
    {
        var recorder = new NestUndoRecorder(new Document { Nest = nest });
        recorder.Reset();
        return recorder;
    }

    private static FillerFillResult Run(FillRemainingSpace fill,
        IProgress<NestProgress>? progress = null) =>
        fill.Run(PlateFillService.DefaultStrategy, progress, CancellationToken.None);

    private static Plate Outlined(Drawing part)
    {
        var plate = new Plate(new Size(20, 20))
        {
            Outline = new SheetOutline(new List<Vector>
            {
                new(0, 0), new(20, 0), new(20, 10), new(10, 20), new(0, 20),
            }),
        };
        plate.Parts.Add(new Part(part, new Vector(0, 0)));
        return plate;
    }

    [Fact]
    public void Rows_hold_the_nests_parts_unticked_at_ratio_one()
    {
        var nest = Strips(3);
        nest.Drawings.Add(new Drawing("Bend line"));
        nest.Drawings.Add(new Drawing("Cut 1") { IsCutOff = true });

        var fill = new FillRemainingSpace(nest, nest.Plates[0]);

        Assert.Equal(new[] { "Bracket A", "Bracket B", "Cover" },
            fill.Rows.Select(r => r.DrawingName).Order());
        Assert.All(fill.Rows, row => Assert.True(!row.Picked && row.Ratio == 1));
        Assert.False(fill.HasFillers);
        var cover = fill.Rows.Single(r => r.DrawingName == "Cover");
        Assert.Equal((1, 1), (cover.Required, cover.Nested));
        Assert.Equal(
            new[]
            {
                "Bend line is not listed: it has no area.",
                "Cut 1 is not listed: it is a cut-off line.",
            },
            fill.SkippedDrawings.Order());
    }

    [Theory]
    [InlineData("1", true)]
    [InlineData(" 12 ", true)]
    [InlineData("999", true)]
    [InlineData("1000", false)]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1.5", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_ratio_is_a_whole_number_of_at_least_one(string? text, bool accepted)
    {
        Assert.Equal(accepted, FillerRow.TryParseRatio(text, out _));
    }

    [Fact]
    public void A_ratio_below_one_is_refused()
    {
        var row = new FillerRow(Rectangle("Bracket A", 5, 5));

        Assert.Throws<ArgumentOutOfRangeException>(() => row.Ratio = 0);
        Assert.Equal(1, row.Ratio);
    }

    [Fact]
    public void Two_fillers_are_described_as_sets_and_extras()
    {
        var fill = Pick(Strips(7), ("Bracket A", 1), ("Bracket B", 1));

        Assert.Matches("^3 sets: 3 Bracket A \\+ 3 Bracket B, 1 extra Bracket [AB]$",
            fill.Describe(Run(fill)));
    }

    [Fact]
    public void A_ratio_counts_into_each_set()
    {
        var fill = Pick(Strips(3), ("Bracket A", 1), ("Bracket B", 2));

        Assert.Equal("1 set: 1 Bracket A + 2 Bracket B", fill.Describe(Run(fill)));
    }

    [Fact]
    public void Less_than_a_set_is_described_by_its_parts()
    {
        var fill = Pick(Strips(1), ("Bracket A", 1), ("Bracket B", 1));

        Assert.Matches("^No whole set: 1 Bracket [AB]$", fill.Describe(Run(fill)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void One_filler_is_described_by_its_count_whatever_its_ratio(int ratio)
    {
        var fill = Pick(Strips(7), ("Bracket A", ratio));

        Assert.Equal("7 Bracket A", fill.Describe(Run(fill)));
    }

    [Fact]
    public void Counts_are_totals_over_a_repeated_plate()
    {
        var nest = Strips(4);
        nest.Plates[0].Quantity = 3;
        var fill = Pick(nest, ("Bracket A", 1), ("Bracket B", 1));

        Assert.Equal("6 sets: 6 Bracket A + 6 Bracket B", fill.Describe(Run(fill)));
    }

    [Fact]
    public void Every_plate_is_filled_unless_only_the_one_shown_is_asked_for()
    {
        var nest = Strips(2, 3);
        var fill = new FillRemainingSpace(nest, nest.Plates[1]);
        fill.Rows.Single(r => r.DrawingName == "Bracket A").Picked = true;

        Assert.Equal(nest.Plates, Run(fill).Layout.Plates.Select(p => p.Plate));

        fill.ThisPlateOnly = true;
        var progress = new Recorder();
        var result = Run(fill, progress);

        Assert.Same(nest.Plates[1], Assert.Single(result.Layout.Plates).Plate);
        Assert.Equal("3 Bracket A", fill.Describe(result));
        // The plate shown keeps its number in the nest.
        Assert.NotEmpty(progress);
        Assert.All(progress, p => Assert.Equal(2, p.PlateNumber));
        Assert.Equal(2, Assert.Single(fill.Propose(result).Sheets).ExistingPlateNumber);
    }

    private static string RoomText(FillRemainingSpace fill, string name) =>
        fill.RoomText(fill.Rows.Single(r => r.DrawingName == name));

    private static FillerRoomCount NextCount(FillRemainingSpace fill,
        params FillerRow[] running) =>
        fill.NextRoomCount(PlateFillService.DefaultStrategy, running);

    private static void CountEveryRoom(FillRemainingSpace fill)
    {
        while (NextCount(fill) is { } count)
            fill.SetRoom(count, count.Run(CancellationToken.None));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Room_for_is_what_filling_with_that_part_alone_places(int copies)
    {
        var nest = Strips(4, 7);
        nest.Plates[0].Quantity = copies;
        nest.Drawings.Add(Rectangle("Rail", 10, 5));
        nest.Drawings.Add(Rectangle("Panel", 9, 9));
        // The ratio shares space between parts, so it has no say in a part alone.
        var fill = Pick(nest, ("Rail", 2));
        Assert.Equal("...", RoomText(fill, "Rail"));

        CountEveryRoom(fill);

        Assert.Equal($"{4 * copies + 7}", RoomText(fill, "Bracket A"));
        Assert.Equal($"{2 * copies + 3}", RoomText(fill, "Rail"));
        Assert.Equal("0", RoomText(fill, "Panel"));
        Assert.Equal($"{RoomText(fill, "Rail")} Rail", fill.Describe(Run(fill)));
    }

    [Fact]
    public void Ticked_parts_are_counted_first_and_a_failed_count_is_not_repeated()
    {
        var fill = Pick(Strips(2), ("Bracket B", 1));

        var first = NextCount(fill);
        Assert.Equal("Bracket B", first.Row.DrawingName);
        fill.SetRoom(first, null);

        Assert.Equal("?", RoomText(fill, "Bracket B"));
        Assert.NotEqual("Bracket B",
            NextCount(fill).Row.DrawingName);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    [InlineData(8, 2)]
    [InlineData(16, 4)]
    [InlineData(64, 4)]
    public void Counts_leave_each_other_enough_threads(int processors, int atOnce) =>
        Assert.Equal(atOnce, FillRemainingSpace.CountsAtOnce(processors));

    [Fact]
    public void Counts_run_together_come_to_what_they_do_one_at_a_time()
    {
        var nest = Strips(4, 7);
        nest.Drawings.Add(Rectangle("Rail", 10, 5));
        nest.Drawings.Add(Rectangle("Clip", 2, 3));
        nest.Drawings.Add(Rectangle("Panel", 9, 9));
        var alone = new FillRemainingSpace(nest, nest.Plates[0]);
        CountEveryRoom(alone);
        var together = new FillRemainingSpace(nest, nest.Plates[0]);
        var counts = new List<FillerRoomCount>();
        while (NextCount(together, counts.Select(c => c.Row).ToArray()) is { } count)
            counts.Add(count);

        var copies = new int[counts.Count];
        Parallel.For(0, counts.Count, i => copies[i] = counts[i].Run(CancellationToken.None));
        for (var i = 0; i < counts.Count; i++)
            together.SetRoom(counts[i], copies[i]);

        Assert.Equal(together.Rows, counts.Select(c => c.Row));
        Assert.Equal(alone.Rows.Select(alone.RoomText), together.Rows.Select(together.RoomText));
    }

    [Fact]
    public void Room_for_follows_the_plates_chosen_and_keeps_both_counts()
    {
        var nest = Strips(2, 3);
        var fill = new FillRemainingSpace(nest, nest.Plates[1]);
        var late = NextCount(fill);
        fill.ThisPlateOnly = true;

        // A count begun for every plate is not shown for the one.
        fill.SetRoom(late, late.Run(CancellationToken.None));
        Assert.Equal("...", RoomText(fill, late.Row.DrawingName));
        CountEveryRoom(fill);
        Assert.Equal("3", RoomText(fill, "Bracket A"));

        fill.ThisPlateOnly = false;
        Assert.Equal("5", RoomText(fill, late.Row.DrawingName));
        CountEveryRoom(fill);
        Assert.Equal("5", RoomText(fill, "Bracket A"));

        fill.ThisPlateOnly = true;
        Assert.Equal("3", RoomText(fill, "Bracket A"));
    }

    [Fact]
    public void The_only_plate_to_fill_is_counted_once()
    {
        var nest = Strips(2);
        nest.Plates.Add(new Plate(new Size(20, 20)));
        var fill = new FillRemainingSpace(nest, nest.Plates[0]);
        CountEveryRoom(fill);

        fill.ThisPlateOnly = true;

        Assert.Null(NextCount(fill));
        Assert.Equal("2", RoomText(fill, "Bracket A"));
    }

    [Fact]
    public void Plates_that_cannot_be_filled_are_named_with_the_reason()
    {
        var nest = Strips(2);
        var cover = Find(nest, "Cover");
        nest.Plates.Add(Outlined(cover));
        var orphaned = new Plate(new Size(20, 20));
        orphaned.Parts.Add(new Part(cover, new Vector(0, 0)));
        orphaned.CutOffs.Add(new CutOff(new Vector(10, 0), CutOffAxis.Vertical));
        orphaned.RegenerateCutOffs(new CutOffSettings());
        orphaned.CutOffs.Clear();
        orphaned.Parts.Add(new Part(new Drawing("Cut 1") { IsCutOff = true }));
        nest.Plates.Add(orphaned);
        nest.Plates.Add(new Plate(new Size(20, 20)));

        var fill = new FillRemainingSpace(nest, nest.Plates[0]);

        Assert.Equal(
            new[]
            {
                "Plate 2 is not filled: it is an outlined sheet.",
                "Plate 3 is not filled: it holds cut-off lines "
                    + "that cannot be trimmed around new parts.",
            },
            fill.SkippedPlates);
        fill.ThisPlateOnly = true;
        Assert.Empty(fill.SkippedPlates);
    }

    [Fact]
    public void Only_a_plate_with_parts_on_a_rectangular_sheet_can_be_filled()
    {
        var nest = Strips();
        Assert.False(FillRemainingSpace.CanFill(null));
        nest.Plates.Add(new Plate(new Size(20, 20)));
        nest.Plates.Add(Outlined(Find(nest, "Cover")));
        Assert.False(FillRemainingSpace.CanFill(nest));

        var fill = new FillRemainingSpace(nest, nest.Plates[1]) { ThisPlateOnly = true };
        Assert.False(fill.CanFillThisPlate);
        Assert.False(fill.ThisPlateOnly);

        nest.Plates[0].Parts.Add(new Part(Find(nest, "Cover"), new Vector(0, 0)));
        Assert.True(FillRemainingSpace.CanFill(nest));
    }

    [Fact]
    public void An_unfinished_order_is_named_but_not_the_fillers_on_it()
    {
        var nest = Strips(3);
        var fill = Pick(nest, ("Bracket A", 1));
        Assert.Null(fill.UnfinishedOrderWarning());

        Find(nest, "Bracket A").Quantity.Required = 4;
        Assert.Null(fill.UnfinishedOrderWarning());

        Find(nest, "Cover").Quantity.Required = 10;
        Assert.Equal(
            "The order is not all placed yet:\n\nCover: 9 of 10 not placed\n\n"
                + "Filling now may use the space these parts need. Fill anyway?",
            fill.UnfinishedOrderWarning());
    }

    [Theory]
    [InlineData(10, "Part 10: 1 of 1 not placed")]
    [InlineData(12, "and 3 more drawings")]
    public void A_long_unfinished_order_is_cut_short(int unplaced, string lastLine)
    {
        var nest = Strips(3);
        for (var i = 1; i <= unplaced; i++)
        {
            var part = Rectangle($"Part {i}", 1, 1);
            part.Quantity.Required = 1;
            nest.Drawings.Add(part);
        }

        var lines = Pick(nest, ("Bracket A", 1)).UnfinishedOrderWarning().Split('\n');

        Assert.Equal(14, lines.Length);
        Assert.Equal(lastLine, lines[^3]);
    }

    [Fact]
    public void Nothing_fitting_names_the_parts_and_plates()
    {
        var nest = Strips(2, 2);
        nest.Plates.Add(Outlined(Find(nest, "Cover")));
        nest.Drawings.Add(Rectangle("Panel", 9, 9));
        nest.Drawings.Add(Rectangle("Door", 8, 8));
        var fill = Pick(nest, ("Panel", 1));

        Assert.Empty(Run(fill).Layout.Plates);
        Assert.Equal(
            "Nothing was placed. No room was found for Panel on plates 1 and 2 with the part "
                + "spacing and edge spacing set there.\n\n"
                + "Plate 3 is not filled: it is an outlined sheet.",
            fill.NothingFitsMessage());

        fill.Rows.Single(r => r.DrawingName == "Door").Picked = true;
        fill.ThisPlateOnly = true;
        Assert.Matches("for (Panel or Door|Door or Panel) on plate 1 with",
            fill.NothingFitsMessage());
    }

    [Fact]
    public void Keeping_is_one_step_that_undo_and_redo_carry_whole()
    {
        var nest = Strips(2, 4);
        Find(nest, "Bracket A").Quantity.Required = 1;
        Find(nest, "Bracket B").Quantity.Required = 50;
        var recorder = NewRecorder(nest);
        using var manager = new PlateManager(nest);
        manager.LoadAt(1);
        var fill = new FillRemainingSpace(nest, nest.Plates[1]);
        foreach (var row in fill.Rows.Where(r => r.DrawingName != "Cover"))
            row.Picked = true;
        fill.ThisPlateOnly = true;
        var proposal = fill.Propose(Run(fill));

        fill.Keep(proposal, manager, label => recorder.BeginChange(label));

        void AssertKept()
        {
            Assert.Equal(new[] { 1, 5 }, recorder.Document.Nest.Plates.Take(2).Select(p => p.Parts.Count));
            // Raised to what is nested when that passes it, never lowered.
            Assert.Equal((2, 2), Quantity("Bracket A"));
            Assert.Equal((50, 2), Quantity("Bracket B"));
            Assert.Equal((2, 2), Quantity("Cover"));
        }
        (int, int) Quantity(string name)
        {
            // Undo and redo swap in a nest of their own.
            var quantity = Find(recorder.Document.Nest, name).Quantity;
            return (quantity.Required, quantity.Nested);
        }
        AssertKept();
        Assert.Equal(1, manager.CurrentIndex);
        Assert.Equal("Fill Remaining Space", recorder.History.UndoLabel);

        recorder.Undo();
        Assert.All(recorder.Document.Nest.Plates.Take(2), plate => Assert.Single(plate.Parts));
        Assert.Equal((1, 0), Quantity("Bracket A"));
        Assert.Equal((50, 0), Quantity("Bracket B"));
        Assert.False(recorder.CanUndo);

        recorder.Redo();
        AssertKept();
    }

    /// <summary>A 5 x 25 sheet whose Cover stands half a cell in, so the quick fill loses a
    /// cell.</summary>
    private static Nest Wasteful()
    {
        var nest = Strips();
        var plate = new Plate(new Size(5, 25)) { Quantity = 1 };
        plate.Parts.Add(new Part(Find(nest, "Cover"), new Vector(2.5, 0)));
        nest.Plates.Add(plate);
        return nest;
    }

    private static FillerRenestResult Renest(FillRemainingSpace fill, FillerFillResult quick) =>
        fill.Renest(quick, (items, stock) => NestPipeline.Run(new NestPipelineRequest(
            "Rectangles", items, new[] { stock }, fill.RenestOptions)), CancellationToken.None);

    [Fact]
    public void Keeping_a_renest_is_one_step_that_undo_takes_back_whole()
    {
        var nest = Wasteful();
        Find(nest, "Cover").Quantity.Required = 1;
        var recorder = NewRecorder(nest);
        using var manager = new PlateManager(nest);
        var fill = Pick(nest, ("Bracket A", 1), ("Bracket B", 1));
        var quick = Run(fill);
        Assert.Matches("^1 set: 1 Bracket A \\+ 1 Bracket B, 1 extra", fill.Describe(quick));

        var renest = Renest(fill, quick);

        Assert.Equal("2 sets: 2 Bracket A + 2 Bracket B", fill.Describe(renest));
        Assert.Equal("Plate 1: the parts already there moved too, and are counted as placed above.",
            fill.RenestNotes(renest, quick)[1]);
        fill.Keep(fill.Propose(renest), manager, label => recorder.BeginChange(label));

        Assert.Equal(5, nest.Plates[0].Parts.Count);
        Assert.Equal(new[] { 1, 2, 2 }, new[] { "Cover", "Bracket A", "Bracket B" }
            .Select(name => Find(nest, name).Quantity.Required));

        recorder.Undo();
        var part = Assert.Single(recorder.Document.Nest.Plates[0].Parts);
        Assert.Equal(2.5, part.BoundingBox.Left, 6);
        Assert.False(recorder.CanUndo);
    }

    [Fact]
    public void No_better_layout_is_explained_by_what_happened()
    {
        var nest = Wasteful();
        var fill = Pick(nest, ("Bracket A", 1));
        var quick = Run(fill);
        const string Kept = "\n\nThe fill you just reviewed is still there to keep.";

        var failed = fill.Renest(quick, (_, _) => throw new ArgumentException("Bad part."),
            CancellationToken.None);
        Assert.Equal("Plate 1 could not be renested: Bad part." + Kept,
            fill.NoBetterMessage(failed));

        var stopped = fill.Renest(quick, (_, _) => null, new CancellationToken(true));
        Assert.Equal("Stopped before a layout with more parts was found." + Kept,
            fill.NoBetterMessage(stopped));

        Assert.Equal("No layout with more parts was found." + Kept,
            fill.NoBetterMessage(stopped with { Stopped = false }));
    }

    [Fact]
    public void A_plate_that_cannot_be_renested_is_named_with_the_reason()
    {
        var nest = Strips(2, 2);
        nest.Plates[0].Parts[0].HasManualLeadIns = true;
        var fill = new FillRemainingSpace(nest, nest.Plates[0]);

        Assert.True(fill.CanRenest);
        Assert.Equal("Plate 1 can't be renested: it holds parts with lead-ins.",
            Assert.Single(fill.PlatesNotRenested));

        fill.ThisPlateOnly = true;
        Assert.False(fill.CanRenest);
    }

    [Fact]
    public void Keeping_after_a_plate_changed_changes_nothing()
    {
        var nest = Strips(3);
        var fill = Pick(nest, ("Bracket A", 1));
        var proposal = fill.Propose(Run(fill));
        using var manager = new PlateManager(nest);
        nest.Plates[0].Parts.Add(new Part(Find(nest, "Cover"), new Vector(10, 0)));
        var recorder = NewRecorder(nest);

        Assert.Throws<InvalidOperationException>(
            () => fill.Keep(proposal, manager, label => recorder.BeginChange(label)));

        Assert.Equal(2, nest.Plates[0].Parts.Count);
        Assert.Equal(0, Find(nest, "Bracket A").Quantity.Required);
        Assert.False(recorder.CanUndo);
    }
}
