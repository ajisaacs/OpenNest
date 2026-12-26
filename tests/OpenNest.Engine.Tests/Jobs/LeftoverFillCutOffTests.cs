using OpenNest.CutOffs;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>Auto Nest's current-plates leftover fill on plates that carry cut-offs.</summary>
public class LeftoverFillCutOffTests
{
    private const double Spacing = 0.25;

    private static readonly double Clearance = System.Math.Max(Spacing, new CutOffSettings().PartClearance);

    private sealed record Layout(Plate Plate, Drawing Drawing, CutOff Skeleton, CutOff Inner, CutOff Separator);

    /// <summary>
    /// A plate with one 10 x 20 part at its origin and three vertical cut-offs: a skeleton line at
    /// X 5 that runs through the part, and two lines with nothing beyond them, an inner one at
    /// X 20 and the drop's separator at 60% of the length.
    /// </summary>
    private static Layout PlateWithDrop(Plate plate)
    {
        var drawing = new Drawing("SYN-PART", TestDrawingFactory.Rectangle());
        plate.PartSpacing = Spacing;
        plate.Parts.Add(new Part(drawing, new Vector(0, 0)));
        var sheet = plate.BoundingBox(includeParts: false);
        var skeleton = new CutOff(new Vector(sheet.Left + 5, sheet.Bottom), CutOffAxis.Vertical);
        var inner = new CutOff(new Vector(sheet.Left + 20, sheet.Bottom), CutOffAxis.Vertical);
        var separator = new CutOff(new Vector(sheet.Left + sheet.Length * 0.6, sheet.Bottom), CutOffAxis.Vertical);
        plate.CutOffs.Add(skeleton);
        plate.CutOffs.Add(inner);
        plate.CutOffs.Add(separator);
        plate.RegenerateCutOffs(new CutOffSettings());
        return new Layout(plate, drawing, skeleton, inner, separator);
    }

    private static Plate NewPlate() => new(new Size(48, 96));

    private static bool IsBand(Box box) => System.Math.Abs(System.Math.Min(box.Length, box.Width) - 2 * Clearance) < 1e-3;

    private static bool Crosses(Part part, double x) => part.BoundingBox.Left < x && part.BoundingBox.Right > x;

    [Fact]
    public void SeparatorKeepOuts_BandEachSeparatorAndKeepOnlyTheOutermostDrop()
    {
        var layout = PlateWithDrop(NewPlate());
        // The inner line and the separator run unbroken across the sheet; the skeleton line stops
        // at the part.
        Assert.Equal(2, CutOff.Separators(layout.Plate).Count);

        var keepOuts = PlateLeftoverFill.SeparatorKeepOuts(layout.Plate);

        Assert.Equal(2, keepOuts.Count(IsBand));
        var drop = Assert.Single(keepOuts, box => !IsBand(box));
        Assert.Equal(layout.Separator.Position.X - Clearance, drop.Left, 3);
        Assert.Equal(layout.Plate.BoundingBox(includeParts: false).Right, drop.Right, 9);
    }

    [Fact]
    public void SeparatorKeepOuts_NoDropWithPartsOnBothSides()
    {
        var plate = NewPlate();
        plate.Parts.Add(new Part(new Drawing("SYN-PART", TestDrawingFactory.Rectangle()), new Vector(0, 0)));
        Assert.Empty(PlateLeftoverFill.SeparatorKeepOuts(plate));

        var layout = PlateWithDrop(NewPlate());
        layout.Plate.Parts.Add(new Part(layout.Drawing, new Vector(layout.Separator.Position.X + 5, 30)));
        layout.Plate.RegenerateCutOffs(new CutOffSettings());

        Assert.All(PlateLeftoverFill.SeparatorKeepOuts(layout.Plate), box => Assert.True(IsBand(box)));
    }

    [Fact]
    public void LeftoverFill_UsesAPlateWithCutOffsButKeepsItsSeparators()
    {
        var layout = PlateWithDrop(NewPlate());
        var occupants = layout.Plate.Parts.ToList();

        var result = PlateLeftoverFill.Run(new[] { layout.Plate },
            new[] { new NestItem { Drawing = layout.Drawing, Quantity = 100 } }, PlateFillService.DefaultStrategy, null,
            CancellationToken.None);

        Assert.True(PlateLeftoverFill.CanFill(layout.Plate));
        Assert.Empty(result.Skipped);
        Assert.Empty(result.Violations);
        var fill = Assert.Single(result.Plates);
        // Nothing lands on the drop or crosses a separating line.
        Assert.All(fill.Parts, part =>
            Assert.True(part.BoundingBox.Right <= layout.Separator.Position.X - Spacing + 1e-6));
        Assert.DoesNotContain(fill.Parts, part => Crosses(part, layout.Inner.Position.X));
        // The strip between the inner line and the separator is skeleton scrap, and is used.
        Assert.Contains(fill.Parts, part => part.BoundingBox.Left > layout.Inner.Position.X);
        // The plate is unchanged until the commit.
        Assert.Equal(occupants, layout.Plate.Parts);
    }

    [Fact]
    public void LeftoverFill_SkipsAPlateWithCutOffPartsNoDefinitionRegenerates()
    {
        var layout = PlateWithDrop(NewPlate());
        layout.Plate.CutOffs.Clear();

        Assert.False(PlateLeftoverFill.CanFill(layout.Plate));
        var result = PlateLeftoverFill.Run(new[] { layout.Plate },
            new[] { new NestItem { Drawing = layout.Drawing, Quantity = 5 } }, PlateFillService.DefaultStrategy, null,
            CancellationToken.None);
        Assert.Same(layout.Plate, Assert.Single(result.Skipped));
        Assert.Empty(result.Plates);
    }

    [Fact]
    public async Task Commit_TrimsCutOffsAroundTheNewPartsAndKeepsTheSeparatorLast()
    {
        var nest = new Nest();
        var created = nest.CreatePlate();
        created.Size = new Size(48, 96);
        var layout = PlateWithDrop(created);
        var plate = layout.Plate;
        nest.Drawings.Add(layout.Drawing);
        using var manager = new PlateManager(nest);
        manager.EnsureSentinel();

        var proposal = await CurrentPlatesNest.RunAsync(nest, manager, NestPlateSource.Current,
            new[] { new NestItem { Drawing = layout.Drawing, Quantity = 100 } }, "stub",
            PlateFillService.DefaultStrategy, null, null,
            plan => Task.FromResult(plan(null!, null!, CancellationToken.None)),
            _ => throw new InvalidOperationException("No empty plate to solve."));
        Assert.True(proposal.IsValid, string.Join("; ", proposal.Violations));
        var added = Assert.Single(proposal.Leftover.Plates).Parts;
        var x = layout.Skeleton.Position.X;
        Assert.Contains(added, part => Crosses(part, x));

        CurrentPlatesNest.Commit(proposal, nest, manager, false, CancellationToken.None, out _);

        Assert.All(added, part => Assert.Contains(part, plate.Parts));
        // The skeleton line is trimmed around the new parts it ran through.
        foreach (var segment in plate.Parts.Where(p => ReferenceEquals(p.BaseDrawing, layout.Skeleton.Drawing)))
            Assert.DoesNotContain(added, part => Crosses(part, x)
                && part.BoundingBox.Bottom < segment.BoundingBox.Top && part.BoundingBox.Top > segment.BoundingBox.Bottom);
        // The separator still frees the drop and is cut after everything else.
        Assert.Contains(CutOff.Separators(plate).Keys, part => ReferenceEquals(part.BaseDrawing, layout.Separator.Drawing));
        Assert.Same(layout.Separator.Drawing, plate.Parts[^1].BaseDrawing);
    }
}
