using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Converters;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Math;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests;

public class ImportedLeadInsTests
{
    [Theory]
    [InlineData(Mode.Absolute)]
    [InlineData(Mode.Incremental)]
    public void ASpurredCutout_LosesItsLineAndKeepsEveryOtherPosition(Mode mode)
    {
        var program = Plate10(p =>
        {
            SpurredSquareHole(p, 2, 2);
            SpurredSquareHole(p, 6, 2);
            SpurredRoundHole(p, 5, 7);
        });
        var expected = Plate10(p =>
        {
            SquareHole(p, 2, 2);
            SquareHole(p, 6, 2);
            RoundHole(p, 5, 7);
        });
        program.Mode = mode;

        Assert.Equal(3, ImportedLeadIns.Count(program));
        Assert.Equal(3, ImportedLeadIns.Remove(program));

        Assert.Equal(mode, program.Mode);
        Assert.Equal(0, ImportedLeadIns.Count(program));
        AssertSameCuts(expected, program);
        // One rapid per contour: the lines were folded into the rapids, not replaced by more.
        Assert.Equal(expected.Codes.OfType<RapidMove>().Count(), program.Codes.OfType<RapidMove>().Count());
    }

    [Fact]
    public void ASpurredCutout_ThenPlansReady()
    {
        var nest = NestOf(Plate10(p => SpurredSquareHole(p, 4, 4)), out var plate, new Vector(5, 5));

        var before = CuttingPlanBatch.Capture([plate], ExplicitContourTests.Parameters(), false).Plan();
        Assert.False(before.CanApply);

        var removed = ImportedLeadIns.Remove(nest);

        Assert.Equal(1, removed.Contours);
        var after = CuttingPlanBatch.Capture([plate], ExplicitContourTests.Parameters(), false).Plan();
        Assert.True(after.CanApply, string.Join("\n", after.Describe("in")));
        Assert.False(after.RequiresWarningAcceptance);
    }

    [Fact]
    public void AnOutsideContour_LosesALineThatRunsIntoScrap()
    {
        var program = new Program();
        program.MoveTo(5, -1);
        program.LineTo(5, 0);
        program.LineTo(0, 0); program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(5, 0);
        program.LineTo(5, -1);
        SquareHole(program, 4, 4);
        var drawing = new Drawing("1001 A01 PT01", program);
        var nest = new Nest();
        nest.Drawings.Add(drawing);

        var removed = Assert.Single(ImportedLeadIns.Remove(nest).Drawings);

        Assert.Equal(0, removed.Cutouts);
        Assert.Equal(1, removed.OutsideContours);
        Assert.Equal(0, drawing.Program.BoundingBox().Y, 9);
    }

    [Fact]
    public void AContourWithNoLine_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            SquareHole(p, 2, 2);
            RoundHole(p, 5, 7);
        }));

    [Fact]
    public void ASlitIntoThePartFromItsOutside_IsLeftAlone()
    {
        // The same shape as a lead-in, but the line lies in the part's material.
        var program = new Program();
        program.MoveTo(5, 3);
        program.LineTo(5, 0);
        program.LineTo(0, 0); program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(5, 0);
        program.LineTo(5, 3);
        AssertUntouched(program);
    }

    [Fact]
    public void ASlitIntoThePartFromACutout_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            p.MoveTo(5, 2);
            p.LineTo(5, 4);
            p.LineTo(6, 4); p.LineTo(6, 6); p.LineTo(4, 6); p.LineTo(4, 4); p.LineTo(5, 4);
            p.LineTo(5, 2);
        }));

    [Theory]
    [InlineData("one-way lead-in")]
    [InlineData("arc lead-in")]
    [InlineData("two runs")]
    [InlineData("comment")]
    [InlineData("gap")]
    [InlineData("mark")]
    public void ASlitFromACutout_IsLeftAlone_WhenTheOutsideContourCannotBeRead(string outside)
    {
        // With no outside contour to be inside of, the cutout would pass for an outside
        // contour, and a line from it into the part's material for a lead-in in scrap.
        var program = new Program();
        switch (outside)
        {
            case "one-way lead-in":
                program.MoveTo(-1, -1);
                program.LineTo(0, 0);
                program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(0, 0);
                break;
            case "arc lead-in":
                program.MoveTo(-1, -1);
                program.ArcTo(0, 0, -1, 0, RotationType.CCW);
                program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(0, 0);
                break;
            case "two runs":
                program.MoveTo(0, 0);
                program.LineTo(0, 10); program.LineTo(10, 10);
                program.MoveTo(10, 9.9);
                program.LineTo(10, 0); program.LineTo(0, 0);
                break;
            case "comment":
                program.MoveTo(0, 0);
                program.LineTo(0, 10); program.LineTo(10, 10);
                program.Codes.Add(new Comment("note"));
                program.LineTo(10, 0); program.LineTo(0, 0);
                break;
            case "gap":
                program.MoveTo(0, 0);
                program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(0.00005, 0);
                break;
            default:
                program.MoveTo(0, 0);
                program.LineTo(0, 10); program.LineTo(10, 10); program.LineTo(10, 0); program.LineTo(0, 0);
                program.Codes.OfType<LinearMove>().Last().Layer = LayerType.Leadout;
                break;
        }
        program.MoveTo(5, 2);
        program.LineTo(5, 4);
        program.LineTo(6, 4); program.LineTo(6, 6); program.LineTo(4, 6); program.LineTo(4, 4); program.LineTo(5, 4);
        program.LineTo(5, 2);
        SpurredSquareHole(program, 7, 7);

        AssertUntouched(program);
    }

    [Fact]
    public void AnOpenCutElsewhere_DoesNotKeepACutoutsLine()
    {
        var program = Plate10(p =>
        {
            // A slit across the upper part, and a cutout clear of it.
            p.MoveTo(2, 8);
            p.LineTo(8, 8);
            SpurredSquareHole(p, 4, 3);
        });

        Assert.Equal(1, ImportedLeadIns.Remove(program));
    }

    [Fact]
    public void APositionThatIsNotANumber_LeavesTheProgramAlone() =>
        AssertUntouched(Plate10(p =>
        {
            SpurredSquareHole(p, 4, 4);
            p.MoveTo(8, 8);
            p.LineTo(double.NaN, 9);
        }));

    [Fact]
    public void ASlitOnItsOwn_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            p.MoveTo(3, 3);
            p.LineTo(7, 3);
            p.LineTo(3, 3);
        }));

    [Fact]
    public void AnOpenContour_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            p.MoveTo(5, 5);
            p.LineTo(5, 4);
            p.LineTo(6, 4); p.LineTo(6, 6); p.LineTo(4, 6); p.LineTo(4, 4.5);
            p.LineTo(5, 5);
        }));

    [Fact]
    public void ALeadOutThatDoesNotRetraceTheLeadIn_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            p.MoveTo(5, 5);
            p.LineTo(5, 4);
            p.LineTo(6, 4); p.LineTo(6, 6); p.LineTo(4, 6); p.LineTo(4, 4); p.LineTo(5, 4);
            p.LineTo(5.5, 5);
        }));

    [Fact]
    public void AnArcLeadIn_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            p.MoveTo(4.5, 4.5);
            p.ArcTo(5, 4, 5, 4.5, RotationType.CCW);
            p.LineTo(6, 4); p.LineTo(6, 6); p.LineTo(4, 6); p.LineTo(4, 4); p.LineTo(5, 4);
            p.ArcTo(4.5, 4.5, 5, 4.5, RotationType.CW);
        }));

    [Fact]
    public void ALineThatCrossesAnotherCut_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            // A small cutout sits across the line inside the large one.
            SquareHoleSized(p, 4.75, 4.5, 0.5);
            p.MoveTo(5, 6);
            p.LineTo(5, 3);
            p.LineTo(7, 3); p.LineTo(7, 7); p.LineTo(3, 7); p.LineTo(3, 3); p.LineTo(5, 3);
            p.LineTo(5, 6);
        }));

    [Fact]
    public void ALineAlongItsOwnContour_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            // The pierce point is on the cutout's edge, not inside it.
            p.MoveTo(4.5, 4);
            p.LineTo(5, 4);
            p.LineTo(6, 4); p.LineTo(6, 6); p.LineTo(4, 6); p.LineTo(4, 4); p.LineTo(5, 4);
            p.LineTo(4.5, 4);
        }));

    [Fact]
    public void AnEtchedLine_IsLeftAlone() =>
        AssertUntouched(Plate10(p =>
        {
            SpurredSquareHole(p, 4, 4);
            foreach (var move in p.Codes.OfType<LinearMove>().TakeLast(7))
                move.Layer = LayerType.Scribe;
        }));

    [Fact]
    public void AProgramWithSubPrograms_IsLeftAlone()
    {
        var hole = new Program();
        SpurredSquareHole(hole, 4, 4);
        var program = ExplicitContourTests.Square(false);
        program.AddSubProgram(hole);
        AssertUntouched(program);
    }

    [Fact]
    public void ACommentInsideTheContour_LeavesItAlone() =>
        AssertUntouched(Plate10(p =>
        {
            SpurredSquareHole(p, 4, 4);
            p.Codes.Insert(p.Codes.Count - 3, new Comment("note"));
        }));

    [Fact]
    public void RemovingFromANest_RebuildsOnlyTheChangedDrawingsPartsWhereTheyAre()
    {
        var nest = new Nest();
        var spurred = new Drawing("1001 A01 PT01", Plate10(p => SpurredSquareHole(p, 4, 4)));
        var clean = new Drawing("1001 A01 PT02", Plate10(p => SquareHole(p, 4, 4)));
        var unused = new Drawing("1001 A01 PT03", Plate10(p => SpurredRoundHole(p, 5, 5)));
        nest.Drawings.Add(spurred);
        nest.Drawings.Add(clean);
        nest.Drawings.Add(unused);
        var first = nest.CreatePlate();
        var second = nest.CreatePlate();
        var upright = new Part(spurred, new Vector(5, 5));
        var turned = new Part(spurred, new Vector(40, 5));
        turned.Rotate(Angle.HalfPI);
        var led = new Part(spurred, new Vector(5, 30));
        Assert.True(led.RestoreLeadInProgram((Program)led.Program.Clone(), locked: true));
        var other = new Part(clean, new Vector(60, 5));
        first.Parts.Add(upright);
        first.Parts.Add(other);
        second.Parts.Add(turned);
        second.Parts.Add(led);
        var otherProgram = other.Program;
        var poses = new[] { upright, turned, led }.Select(part => (part.Location, part.Rotation)).ToArray();
        var boxes = new[] { upright, turned, led }.Select(part => part.BoundingBox).ToArray();

        var found = ImportedLeadIns.Find(nest);
        Assert.Equal(1, ImportedLeadIns.Count(spurred.Program));
        var removed = ImportedLeadIns.Remove(nest);

        Assert.Equal(found.Drawings.Select(d => d.Describe()), removed.Drawings.Select(d => d.Describe()));
        Assert.Equal(2, removed.Drawings.Count);
        Assert.Equal(2, removed.Contours);
        Assert.Equal(3, removed.Parts);
        var report = removed.Drawings[0];
        Assert.Same(spurred, report.Drawing);
        Assert.Equal("1001 A01 PT01: 1 cutout (3 parts on plates 1, 2)", report.Describe());
        Assert.Equal("1001 A01 PT03: 1 cutout (not placed)", removed.Drawings[1].Describe());

        Assert.Equal(0, ImportedLeadIns.Count(spurred.Program));
        Assert.Equal(0, ImportedLeadIns.Count(unused.Program));
        Assert.Equal(poses, new[] { upright, turned, led }.Select(part => (part.Location, part.Rotation)).ToArray());
        foreach (var (part, box) in new[] { upright, turned, led }.Zip(boxes))
        {
            Assert.Equal(0, ImportedLeadIns.Count(part.Program));
            Assert.Equal(box.X, part.BoundingBox.X, 9);
            Assert.Equal(box.Y, part.BoundingBox.Y, 9);
            Assert.Equal(box.Length, part.BoundingBox.Length, 9);
            Assert.Equal(box.Width, part.BoundingBox.Width, 9);
        }
        Assert.False(led.HasManualLeadIns);
        Assert.False(led.LeadInsLocked);
        Assert.Same(otherProgram, other.Program);
        Assert.False(ImportedLeadIns.Find(nest).Any);
        Assert.False(ImportedLeadIns.Remove(nest).Any);
    }

    [Fact]
    public void RemovingFromANest_SupersedesThePlanAndPostStampsOfItsPlates()
    {
        var nest = new Nest();
        var spurred = new Drawing("1001 A01 PT01", Plate10(p => SpurredSquareHole(p, 4, 4)));
        var clean = new Drawing("1001 A01 PT02", Plate10(p => SquareHole(p, 4, 4)));
        nest.Drawings.Add(spurred);
        nest.Drawings.Add(clean);
        var changed = nest.CreatePlate();
        var kept = nest.CreatePlate();
        var part = new Part(spurred, new Vector(5, 5));
        changed.Parts.Add(part);
        kept.Parts.Add(new Part(clean, new Vector(5, 5)));
        foreach (var plate in new[] { changed, kept })
        {
            foreach (var placed in plate.Parts)
                Assert.True(placed.RestoreLeadInProgram((Program)placed.Program.Clone(), locked: false));
            plate.CuttingPlan = CuttingPlanStamp.Capture(plate, verified: true);
            plate.PostedLayout = CuttingPlanStamp.FingerprintOf(plate);
            Assert.True(plate.IsPosted);
        }

        ImportedLeadIns.Remove(nest);

        // Lead-ins back at the same pose give the same fingerprint: neither stamp may match it.
        Assert.True(part.RestoreLeadInProgram((Program)part.Program.Clone(), locked: false));
        Assert.False(changed.CuttingPlan.Matches(changed));
        Assert.False(changed.IsPosted);
        Assert.True(CuttingPlanStamp.IsSuperseded(changed.PostedLayout));
        Assert.True(kept.CuttingPlan.Matches(kept));
        Assert.True(kept.IsPosted);
    }

    [Fact]
    public void RemovingFromANest_ReplacesTheDrawingsProgramInsteadOfEditingIt()
    {
        var original = Plate10(p => SpurredSquareHole(p, 4, 4));
        var drawing = new Drawing("1001 A01 PT01", original);
        var area = drawing.Area;
        var nest = new Nest();
        nest.Drawings.Add(drawing);
        var codes = original.Codes.Count;

        ImportedLeadIns.Remove(nest);

        Assert.NotSame(original, drawing.Program);
        Assert.Equal(codes, original.Codes.Count);
        Assert.Equal(area, drawing.Area, 9);
    }

    private static void AssertUntouched(Program program)
    {
        var before = program.ToString();
        var codes = program.Codes.Count;

        Assert.Equal(0, ImportedLeadIns.Count(program));
        Assert.Equal(0, ImportedLeadIns.Remove(program));

        Assert.Equal(codes, program.Codes.Count);
        Assert.Equal(before, program.ToString());
        program.Mode = Mode.Incremental;
        Assert.Equal(0, ImportedLeadIns.Count(program));
    }

    /// <summary>The cut moves of both programs, in order, end to end at the same places.</summary>
    private static void AssertSameCuts(Program expected, Program actual)
    {
        static List<Entity> Cuts(Program program) =>
            ConvertProgram.ToGeometry(program).Where(entity => entity.Layer != SpecialLayers.Rapid).ToList();

        var want = Cuts(expected);
        var got = Cuts(actual);
        Assert.Equal(want.Count, got.Count);
        for (var index = 0; index < want.Count; index++)
        {
            Assert.Equal(want[index].GetType(), got[index].GetType());
            var a = want[index].BoundingBox;
            var b = got[index].BoundingBox;
            Assert.Equal(a.X, b.X, 9);
            Assert.Equal(a.Y, b.Y, 9);
            Assert.Equal(a.Length, b.Length, 9);
            Assert.Equal(a.Width, b.Width, 9);
        }
        Assert.True(expected.EndPoint().DistanceTo(actual.EndPoint()) < 1e-9);
    }

    private static Nest NestOf(Program program, out Plate plate, Vector location)
    {
        var nest = new Nest();
        var drawing = new Drawing("1001 A01 PT01", program);
        nest.Drawings.Add(drawing);
        plate = nest.CreatePlate();
        plate.Size = new Size(100, 100);
        plate.Parts.Add(new Part(drawing, location));
        return nest;
    }

    /// <summary>A 10 x 10 part, cut outside first, with whatever <paramref name="holes"/> adds.</summary>
    private static Program Plate10(Action<Program> holes)
    {
        var program = ExplicitContourTests.Square(false);
        holes(program);
        return program;
    }

    private static void SquareHole(Program program, double x, double y) => SquareHoleSized(program, x, y, 2);

    private static void SquareHoleSized(Program program, double x, double y, double side)
    {
        program.MoveTo(x + side / 2, y);
        program.LineTo(x + side, y);
        program.LineTo(x + side, y + side);
        program.LineTo(x, y + side);
        program.LineTo(x, y);
        program.LineTo(x + side / 2, y);
    }

    /// <summary>A 2 x 2 hole pierced at its center, with a line to the middle of its bottom edge and back.</summary>
    private static void SpurredSquareHole(Program program, double x, double y)
    {
        program.MoveTo(x + 1, y + 1);
        program.LineTo(x + 1, y);
        program.LineTo(x + 2, y);
        program.LineTo(x + 2, y + 2);
        program.LineTo(x, y + 2);
        program.LineTo(x, y);
        program.LineTo(x + 1, y);
        program.LineTo(x + 1, y + 1);
    }

    private static void RoundHole(Program program, double x, double y)
    {
        program.MoveTo(x + 1, y);
        program.ArcTo(x + 1, y, x, y, RotationType.CCW);
    }

    /// <summary>A round hole of radius 1 pierced at its center.</summary>
    private static void SpurredRoundHole(Program program, double x, double y)
    {
        program.MoveTo(x, y);
        program.LineTo(x + 1, y);
        program.ArcTo(x + 1, y, x, y, RotationType.CCW);
        program.LineTo(x, y);
    }
}
