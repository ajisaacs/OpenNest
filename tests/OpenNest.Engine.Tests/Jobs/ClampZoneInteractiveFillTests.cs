using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>
/// Slice 4 (C1): the interactive single-plate surface - PlateFillService strategies
/// (Fill/Strip/Vertical+Horizontal Remnant), PackArea and whole-plate Nest - never
/// proposes a part inside a clamp keep-out inflated by the plate's bottom-edge
/// spacing, while material outside the zones stays usable. Oracles are analytic:
/// strict positive-area overlap against independently inflated zone rectangles.
/// </summary>
public class ClampZoneInteractiveFillTests
{
    // Plate: 48 (X) by 24 (Y), uniform 0.25 edge spacing -> bottom clearance 0.25.
    // Two 1.5 x 0.625 clamps on the front edge at X 10 and X 20.
    private const double Edge = 0.25;
    private const double PartSpacing = 0.5;

    private static readonly Box ZoneA = new(10, 0, 1.5, 0.625);
    private static readonly Box ZoneB = new(20, 0, 1.5, 0.625);
    private static readonly Box BackZone = new(20, 24 - 0.625, 1.5, 0.625);

    private static Plate MakePlate(params ClampZone[] zones)
    {
        var plate = new Plate(new Size(24, 48));
        plate.EdgeSpacing = new Spacing(Edge, Edge);
        plate.PartSpacing = PartSpacing;
        foreach (var zone in zones)
            plate.ClampZones.Add(zone);
        return plate;
    }

    private static Program RectProgram(double lengthX, double widthY)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(lengthX, 0);
        program.LineTo(lengthX, widthY);
        program.LineTo(0, widthY);
        program.LineTo(0, 0);
        return program;
    }

    private static Drawing RectDrawing(double lengthX, double widthY) =>
        new($"rect-{lengthX}-{widthY}", RectProgram(lengthX, widthY));

    private static Box Inflated(Box zone, double clearance) =>
        new(zone.X - clearance, zone.Y - clearance, zone.Length + 2 * clearance, zone.Width + 2 * clearance);

    /// <summary>Strict positive-area overlap: touching edges (the admitted closure) are clear.</summary>
    private static bool Overlaps(Box a, Box b) =>
        a.Left < b.Right - 1e-6 && b.Left < a.Right - 1e-6 && a.Bottom < b.Top - 1e-6 && b.Bottom < a.Top - 1e-6;

    private static void AssertClearOfClamps(IEnumerable<Part> parts, params Box[] zones)
    {
        foreach (var part in parts)
            foreach (var zone in zones)
            {
                var keepOut = Inflated(zone, Edge);
                Assert.False(
                    Overlaps(part.BoundingBox, keepOut),
                    $"'{part.BaseDrawing.Name}' at ({part.Location.X:R},{part.Location.Y:R}) "
                        + $"box [{part.BoundingBox.Left:R}..{part.BoundingBox.Right:R} x "
                        + $"{part.BoundingBox.Bottom:R}..{part.BoundingBox.Top:R}] enters the clamp keep-out"
                );
            }
    }

    public static TheoryData<string> Strategies => new() { "Fill", "Strip", "Vertical Remnant", "Horizontal Remnant" };

    [Theory]
    [MemberData(nameof(Strategies))]
    public void FillItemNeverProposesPartInsideClampKeepOut(string strategy)
    {
        var occupant = new Part(RectDrawing(6, 6), new Vector(38, 14)); // occupied-plate fixture
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        plate.Parts.Add(occupant);

        var item = new NestItem { Drawing = RectDrawing(4, 4), Quantity = 3 };
        var parts = PlateFillService.FillItem(
            strategy, plate, item, plate.WorkArea(), null, CancellationToken.None);

        Assert.Equal(3, parts.Count);
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public void FillUsesMaterialBetweenAndBehindTheClamps(string strategy)
    {
        // The band covers both clamps only where y < 3: parts must land in the strip
        // above the clamps and in the slot between them - not merely fewer parts.
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var band = new Box(9, 0.25, 13, 2.75);

        var item = new NestItem { Drawing = RectDrawing(3, 1.8), Quantity = 2 };
        var parts = PlateFillService.FillItem(strategy, plate, item, band, null, CancellationToken.None);

        Assert.Equal(2, parts.Count);
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Fact]
    public void DesktopGroupFillThenSettleRemainsClearOfPlateOccupant()
    {
        var plate = new Plate(new Size(20, 20))
        {
            EdgeSpacing = new Spacing(0.25, 0.25),
            PartSpacing = 0.1,
        };
        plate.ClampZones.Add(new ClampZone("remote", new Box(15, 0, 1.5, 0.625)));
        var occupant = new Part(RectDrawing(4, 19.5), new Vector(0.25, 0.25));
        plate.Parts.Add(occupant);
        var group = new List<Part> { new(RectDrawing(3, 3)) };
        var result = PlateFillService.FillGroup("Fill", plate, group,
            plate.WorkArea(), null, CancellationToken.None);
        Assert.True(result.Count > 1);
        Assert.DoesNotContain(result, part => Overlaps(part.BoundingBox, occupant.BoundingBox));
        Compactor.Settle(result, plate, plate.WorkArea());
        Assert.DoesNotContain(result, part => Overlaps(part.BoundingBox, occupant.BoundingBox));
        AssertClearOfClamps(result, new Box(15, 0, 1.5, 0.625));
    }

    [Fact]
    public void FillGroupRetainsCompleteCopiesAheadOfAPartialTrailingCopy()
    {
        var drawing = RectDrawing(2, 2);
        var group = new List<Part>
        {
            new(drawing, new Vector(0, 0)), new(drawing, new Vector(3, 0)),
        };
        var plate = new Plate(new Size(20, 20)) { PartSpacing = 0 };
        var area = new Box(0, 0, 8, 2);
        var original = PlateFillService.FillGroup("Fill", plate, group, area,
            null, CancellationToken.None);
        Assert.True(original.Count > group.Count && original.Count % group.Count != 0,
            $"expected a full copy and partial tail, got {original.Count}");
        plate.ClampZones.Add(new ClampZone("remote", new Box(18, 0, 1, 0.5)));
        var clamped = PlateFillService.FillGroup("Fill", plate, group, area,
            null, CancellationToken.None);
        Assert.Equal(group.Count, clamped.Count);
    }

    [Fact]
    public void FillGroupRejectsTheWholeCopyWhenOnlyOneMemberTouchesAClamp()
    {
        var plate = new Plate(new Size(20, 20)) { PartSpacing = 0 };
        plate.ClampZones.Add(new ClampZone("front", new Box(5, 0, 1, 0.5)));
        var drawing = RectDrawing(2, 2);
        var group = new List<Part>
        {
            new(drawing, new Vector(2, 0)), new(drawing, new Vector(5, 0)),
        };
        var parts = PlateFillService.FillGroup("Fill", plate, group, new Box(2, 0, 5, 2),
            null, CancellationToken.None);
        Assert.Equal(0, parts.Count % group.Count);
        Assert.Empty(parts);
    }

    [Fact]
    public void FillGroupKeepsAnInsertInItsFrameHoleWhenAClampIsElsewhere()
    {
        var program = RectProgram(4, 4);
        program.MoveTo(1, 1);
        program.LineTo(1, 3);
        program.LineTo(3, 3);
        program.LineTo(3, 1);
        program.LineTo(1, 1);
        var frame = new Drawing("frame", program);
        var insert = RectDrawing(1, 1);
        var plate = new Plate(new Size(20, 20)) { PartSpacing = 0.25 };
        plate.ClampZones.Add(new ClampZone("remote", new Box(18, 0, 1, 0.5)));
        var group = new List<Part>
        {
            new(frame, new Vector(1, 3)), new(insert, new Vector(2.5, 4.5)),
        };
        var parts = PlateFillService.FillGroup("Fill", plate, group, new Box(1, 3, 4, 4),
            null, CancellationToken.None);
        Assert.Contains(parts, part => ReferenceEquals(part.BaseDrawing, frame));
        Assert.Contains(parts, part => ReferenceEquals(part.BaseDrawing, insert));
        Assert.Equal(0, parts.Count % 2);
    }

    /// <summary>An interlocked pair of crescents, their arcs exactly <c>0.25</c> apart at
    /// <paramref name="nudge"/> zero. Faceting those arcs at 0.001 reads about 0.2493.</summary>
    private static List<Part> InterlockedCrescents(double nudge = 0)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.ArcTo(new Vector(-7.3094835341, 0), new Vector(-3.6547417671, 2.625426178),
            RotationType.CCW);
        program.ArcTo(new Vector(0, 0), new Vector(-3.6547417671, 3.4121639199), RotationType.CW);
        var drawing = new Drawing("crescent", program);

        var flipped = new Part(drawing);
        flipped.Rotate(System.Math.PI);
        flipped.Offset(new Vector(17.790933720357735 + nudge, 41.393296427203666));
        return [new Part(drawing, new Vector(23.975496771940087, 35.352829360961906)), flipped];
    }

    [Fact]
    public void FillGroupKeepsAnArcPairInterlockedExactlyAtThePartSpacing()
    {
        var plate = new Plate(new Size(60, 120)) { PartSpacing = 0.25 };
        plate.ClampZones.Add(new ClampZone("front", new Box(19.25, 0, 1.5, 0.625)));

        var parts = PlateFillService.FillGroup("Fill", plate, InterlockedCrescents(),
            plate.WorkArea(), null, CancellationToken.None);

        Assert.True(parts.Count >= 100, $"expected a full sheet of pairs, got {parts.Count}");
    }

    [Fact]
    public void MaterialsTooCloseMeasuresArcsRatherThanTheirFacets()
    {
        var atSpacing = InterlockedCrescents();
        Assert.False(InteractiveClamps.MaterialsTooClose(atSpacing[0], atSpacing[1], 0.25));

        var tooClose = InterlockedCrescents(nudge: -0.01);
        Assert.True(InteractiveClamps.MaterialsTooClose(tooClose[0], tooClose[1], 0.25));
    }

    [Fact]
    public void PackAreaKeepsAllowedOverhangOnlyAtThePlateBoundary()
    {
        var plate = new Plate(new Size(12, 12))
        {
            EdgeSpacing = new Spacing(1, 1),
            PartSpacing = 0,
        };
        plate.ClampZones.Add(new ClampZone("front", new Box(5, 0, 1, 0.5)));
        var drawing = RectDrawing(10 + OpenNest.Engine.NestingEngines.Rectangles.SheetPacker.OverhangAllowance * 0.8, 4);
        var items = new List<NestItem> { new() { Drawing = drawing, Quantity = 2 } };
        var parts = PlateFillService.PackArea("Fill", plate, plate.WorkArea(), items,
            null, CancellationToken.None);
        Assert.Equal(2, parts.Count);
        Assert.All(parts, part => Assert.True(part.BoundingBox.Right > plate.WorkArea().Right));
        AssertClearOfClamps(parts, new Box(5, 0, 1, 0.5));
    }

    [Fact]
    public void FillAreaKeepsToleranceOverhangAtAnInnerEdgeHeldOffByPartSpacing()
    {
        // A fill's interlocked partner can end a few millionths past the selected box (the
        // fillers' geometry tolerance); with clamps on the sheet both partners were dropped.
        var plate = MakePlate(new ClampZone("front-1", ZoneA));
        var area = new Box(30, 5, 4, 10);
        var overhang = OpenNest.Math.Tolerance.Epsilon * 0.5;
        var drawing = RectDrawing(2, 2);
        var item = new NestItem { Drawing = drawing };
        var proposed = new List<Part>
        {
            new(drawing, new Vector(area.Left, area.Bottom)),
            new(drawing, new Vector(area.Right - 2 + overhang, area.Bottom + 3)),
        };

        var parts = PlateFillService.FillDroppingClampHits((_, _, _) => proposed.ToList(),
            plate, item, new List<NestItem> { item }, area, null, CancellationToken.None);

        Assert.Equal(2, parts.Count);
    }

    [Fact]
    public void PackAreaNeverPacksInsideClampKeepOut()
    {
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var items = new List<NestItem> { new() { Drawing = RectDrawing(4, 4), Quantity = 8 } };

        var parts = PlateFillService.PackArea(
            "Fill", plate, plate.WorkArea(), items, null, CancellationToken.None);

        Assert.True(parts.Count >= 5, $"expected the unclamped material to pack parts, got {parts.Count}");
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Fact]
    public void ProgressNeverPublishesUnverifiedClampPlacements()
    {
        var plate = MakePlate(new ClampZone("front-1", ZoneA));
        var updates = new List<NestProgress>();
        var progress = new InlineProgress(update => updates.Add(update));
        var item = new NestItem { Drawing = RectDrawing(4, 4), Quantity = 4 };
        var parts = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            progress, CancellationToken.None);
        Assert.NotEmpty(parts);
        Assert.NotEmpty(updates);
        Assert.All(updates, update => AssertClearOfClamps(update.BestParts, ZoneA));
    }

    [Fact]
    public void ClampsOnTwoEdgesFillTheUnclampedLayoutLessThePartsThatHitAClamp()
    {
        // ZoneB moved to the back edge, so no single edge can be moved past the clamps.
        var item = new NestItem { Drawing = RectDrawing(4, 4) };
        var unclamped = PlateFillService.FillItem("Fill", MakePlate(), item, MakePlate().WorkArea(),
            null, CancellationToken.None);
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("back-1", BackZone));
        Assert.Null(PlateFillService.ClampFreeArea(plate, plate.WorkArea()));

        var clamped = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            null, CancellationToken.None);

        var hits = unclamped.Count(part =>
            Overlaps(part.BoundingBox, Inflated(ZoneA, Edge)) || Overlaps(part.BoundingBox, Inflated(BackZone, Edge)));
        Assert.True(hits > 0, "fixture should put parts on the clamps");
        Assert.Equal(unclamped.Count - hits, clamped.Count);
        Assert.All(clamped, part => Assert.Contains(unclamped, other => other.Location == part.Location));
        AssertClearOfClamps(clamped, ZoneA, BackZone);
    }

    [Fact]
    public void ClampedFillShowsPreviewsThatCanBeAcceptedEarly()
    {
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var item = new NestItem { Drawing = RectDrawing(4, 4) };
        using var cts = new CancellationTokenSource();
        NestProgress first = null;

        var parts = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            new InlineProgress(update =>
            {
                first ??= update;
                cts.Cancel();
            }),
            cts.Token);

        Assert.NotNull(first);
        Assert.True(first.IsOverallBest);
        AssertClearOfClamps(first.BestParts, ZoneA, ZoneB);
        Assert.Equal(first.BestParts.Count, parts.Count);
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Fact]
    public void ClampedFillFillsPastTheClampStripFirst()
    {
        // The area past the clamps usually wins, so its layouts are previewed before the
        // whole area's.
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var item = new NestItem { Drawing = RectDrawing(4, 4) };
        var strip = PlateFillService.ClampFreeArea(plate, plate.WorkArea());
        var areas = new List<Box>();

        PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            new InlineProgress(update => areas.Add(update.ActiveWorkArea)),
            CancellationToken.None);

        Assert.Equal(strip.Bottom, areas[0].Bottom, 9);
        Assert.Contains(areas, area => System.Math.Abs(area.Bottom - plate.WorkArea().Bottom) < 1e-9);
        var firstWhole = areas.FindIndex(area => area.Bottom < strip.Bottom - 1e-9);
        Assert.All(areas.Take(firstWhole), area => Assert.Equal(strip.Bottom, area.Bottom, 9));
    }

    [Fact]
    public void ClampFreeAreaMovesTheClampedEdgePastTheKeepOuts()
    {
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var work = plate.WorkArea();

        var area = PlateFillService.ClampFreeArea(plate, work);

        Assert.NotNull(area);
        Assert.Equal(ZoneA.Top + Edge, area.Bottom, 9);
        Assert.Equal(work.Top, area.Top, 9);
        Assert.Equal(work.Left, area.Left, 9);
        Assert.Equal(work.Right, area.Right, 9);
        Assert.Null(PlateFillService.ClampFreeArea(plate, new Box(30, 5, 10, 10)));
    }

    [Fact]
    public void SmallPartsKeepTheMaterialBetweenTheClamps()
    {
        // Losing a whole edge strip costs a row of small parts; dropping the few on the
        // clamps costs less, so that layout wins.
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var item = new NestItem { Drawing = RectDrawing(1, 1) };

        var parts = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            null, CancellationToken.None);

        Assert.Contains(parts, part => part.BoundingBox.Bottom < ZoneA.Top + Edge);
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Fact]
    public void LargePartsMovePastTheClampStripInsteadOfLosingParts()
    {
        // Three 7-high rows still fit above the clamp strip, while the same rows on the
        // edge would lose the parts on both clamps.
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        var item = new NestItem { Drawing = RectDrawing(10, 7) };
        var strip = PlateFillService.ClampFreeArea(plate, plate.WorkArea());
        var unclampedInStrip = PlateFillService.FillItem("Fill", MakePlate(), item, strip,
            null, CancellationToken.None);

        var parts = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            null, CancellationToken.None);

        Assert.Equal(unclampedInStrip.Count, parts.Count);
        Assert.All(parts, part => Assert.True(part.BoundingBox.Bottom >= strip.Bottom - 1e-9));
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }

    [Fact]
    public void DroppedClampHitsLeaveNoGapThePartStillFits()
    {
        // A 120 x 60 sheet with four front clamps 20 apart. 15 x 7 parts hold the most with
        // the front row beside the clamps, so the parts that straddle a clamp are dropped, which
        // opens room for one between two clamps that the fill must take (57 parts without it).
        var plate = RailPlate(out var zones);
        var drawing = RectDrawing(15, 7);
        var item = new NestItem { Drawing = drawing };

        var parts = PlateFillService.FillItem("Fill", plate, item, plate.WorkArea(),
            null, CancellationToken.None);

        AssertClearOfClamps(parts, zones);
        var obstacles = zones.Select(zone => Inflated(zone, Edge))
            .Concat(parts.Select(part => part.BoundingBox.Offset(PartSpacing))).ToList();
        var gaps = new RemnantFinder(plate.WorkArea(), obstacles).FindRemnants();
        Assert.DoesNotContain(gaps, gap =>
            (gap.Length >= 15 - 1e-6 && gap.Width >= 7 - 1e-6)
            || (gap.Length >= 7 - 1e-6 && gap.Width >= 15 - 1e-6));
        Assert.Contains(parts, part => part.BoundingBox.Bottom < zones[0].Top + Edge);
        Assert.Equal(58, parts.Count);
    }

    [Fact]
    public void SinglePartGroupFillTakesTheGapBesideTheClamps()
    {
        // The desktop's Ctrl+F fill passes the copied part as a group of one; it must refill
        // the gap the dropped clamp hits leave, as the item fill does.
        var plate = RailPlate(out var zones);
        var group = new List<Part> { new(RectDrawing(15, 7)) };

        var parts = PlateFillService.FillGroup("Fill", plate, group, plate.WorkArea(),
            null, CancellationToken.None);

        AssertClearOfClamps(parts, zones);
        Assert.Equal(58, parts.Count);
    }

    [Fact]
    public void GroupFillTakesTheGapsItsDroppedCopiesLeave()
    {
        // A copy of the two-part group that straddles a clamp is dropped whole; the room that
        // leaves beside the clamps must take whole copies again.
        var plate = RailPlate(out var zones);
        var group = new List<Part>
        {
            new(RectDrawing(7, 7)),
            new(RectDrawing(7, 7), new Vector(7 + PartSpacing, 0)),
        };
        var footprint = group.Select(part => part.BoundingBox).ToList().GetBoundingBox();

        var parts = PlateFillService.FillGroup("Fill", plate, group, plate.WorkArea(),
            null, CancellationToken.None);

        // The service holds parts off a clamp by the validator's keep-out, which the fillers'
        // edge tolerance may reach into by less than the spacing slack.
        var keepOuts = zones.Select(zone => Inflated(zone, Edge - NestTolerances.SpacingSlack));
        Assert.DoesNotContain(parts, part =>
            keepOuts.Any(keepOut => Overlaps(part.BoundingBox, keepOut)));
        Assert.Equal(0, parts.Count % group.Count);
        var obstacles = zones.Select(zone => Inflated(zone, Edge))
            .Concat(parts.Select(part => part.BoundingBox.Offset(PartSpacing))).ToList();
        var gaps = new RemnantFinder(plate.WorkArea(), obstacles).FindRemnants();
        Assert.DoesNotContain(gaps, gap =>
            (gap.Length >= footprint.Length - 1e-6 && gap.Width >= footprint.Width - 1e-6)
            || (gap.Length >= footprint.Width - 1e-6 && gap.Width >= footprint.Length - 1e-6));
    }

    [Fact]
    public void TheClampedRowLinesUpBetweenTheClamps()
    {
        // 8-wide parts on the clamp-blind grid straddle the clamps, and the gaps dropping them
        // leaves fit at most one more. Refilled between the clamps, the front row holds two
        // parts in each 18-wide space and four past the last clamp.
        var plate = RailPlate(out var zones);
        var unclamped = RailPlate(out _);
        unclamped.ClampZones.Clear();
        var item = new NestItem { Drawing = RectDrawing(8, 6.1) };
        var demand = new List<NestItem> { item };

        var parts = PlateFillService.FillDroppingClampHits(
            (demanded, box, _) => PlateFillService.FillItem("Fill", unclamped, demanded, box,
                null, CancellationToken.None),
            plate, item, demand, plate.WorkArea(), null, CancellationToken.None);

        AssertClearOfClamps(parts, zones);
        var band = PlateFillService.ClampedEdgeBand(plate, plate.WorkArea());
        Assert.Equal(12, parts.Count(part => part.BoundingBox.Bottom < band.Top));
    }

    /// <summary>A 120 x 60 sheet with four 1.5 x 0.625 front clamps 20 apart.</summary>
    private static Plate RailPlate(out Box[] zones)
    {
        zones = new[] { 20.0, 40.0, 60.0, 80.0 }
            .Select(x => new Box(x, 0, 1.5, 0.625)).ToArray();
        var plate = new Plate(new Size(60, 120))
        {
            EdgeSpacing = new Spacing(Edge, Edge),
            PartSpacing = PartSpacing,
        };
        for (var i = 0; i < zones.Length; i++)
            plate.ClampZones.Add(new ClampZone($"front-{i}", zones[i]));
        return plate;
    }

    private sealed class InlineProgress(System.Action<NestProgress> report) : System.IProgress<NestProgress>
    {
        public void Report(NestProgress value) => report(value);
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public void WholePlateNestWithNoRequestedPartsDoesNotFillBecauseOfClamps(string strategy)
    {
        var plate = MakePlate(new ClampZone("front-1", ZoneA));
        var item = new NestItem { Drawing = RectDrawing(3, 3), Quantity = 0 };
        var parts = PlateFillService.Nest(strategy, plate, new List<NestItem> { item },
            null, CancellationToken.None);
        if (strategy != "Strip")
            Assert.Empty(parts);
    }

    [Theory]
    [MemberData(nameof(Strategies))]
    public void WholePlateNestAvoidsClampsOnAnOccupiedPlate(string strategy)
    {
        var occupant = new Part(RectDrawing(6, 6), new Vector(38, 14));
        var plate = MakePlate(new ClampZone("front-1", ZoneA), new ClampZone("front-2", ZoneB));
        plate.Parts.Add(occupant);

        var items = new List<NestItem> { new() { Drawing = RectDrawing(4, 4), Quantity = 10 } };
        var parts = PlateFillService.Nest(strategy, plate, items, null, CancellationToken.None);

        Assert.Equal(10, parts.Count);
        AssertClearOfClamps(parts, ZoneA, ZoneB);
    }
}
