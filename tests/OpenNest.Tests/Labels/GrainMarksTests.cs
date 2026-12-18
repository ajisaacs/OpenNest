using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Shapes;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests.Labels;

/// <summary>
/// <see cref="GrainMarks"/>: every piece the cut-offs free with no part material in it gets the
/// grain etched in its middle, along the grain, and only when the plate's settings ask for it.
/// </summary>
public class GrainMarksTests
{
    // A 48 x 96 sheet (Y x X) with one 10 x 10 part in the origin corner.
    private static Plate PlateWithPart(double grain = 0, bool on = true)
    {
        var plate = new Plate(48, 96) { GrainAngle = grain };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(0, 0)));
        plate.CuttingParameters = new CuttingParameters { EtchGrainMarks = on };
        return plate;
    }

    private static Box Bounds(GrainMark mark)
    {
        var points = mark.Strokes.SelectMany(s => s.Points()).ToList();
        var left = points.Min(p => p.X);
        var bottom = points.Min(p => p.Y);
        return new Box(left, bottom, points.Max(p => p.X) - left, points.Max(p => p.Y) - bottom);
    }

    private static (double X, double Y, double Length, double Width) Of(Box box) =>
        (box.X, box.Y, box.Length, box.Width);

    [Fact]
    public void NoCutOff_FreesNoDrop()
    {
        var plate = PlateWithPart();

        Assert.Empty(GrainMarks.For(plate));
        Assert.Null(GrainMarks.PostPart(plate));
    }

    [Fact]
    public void TailSeparator_MarksTheTailInItsMiddleAlongTheGrain()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.Equal((60.0, 0.0, 36.0, 48.0), Of(mark.Drop));
        Assert.True(mark.Fits);
        var bounds = Bounds(mark);
        Assert.True(bounds.Length > bounds.Width, "The arrow runs along X with the grain.");
        Assert.Equal(78, bounds.Center.X, 6);
        Assert.Equal(24, bounds.Center.Y, 6);
        Assert.True(new Box(60.5, 0.5, 35, 47).Contains(bounds), "The mark keeps clear of the drop's edges.");
    }

    [Fact]
    public void GrainFrontToBack_TurnsTheMark()
    {
        var plate = PlateWithPart(Angle.HalfPI);
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));

        var bounds = Bounds(Assert.Single(GrainMarks.For(plate)));

        Assert.True(bounds.Width > bounds.Length, "The arrow runs along Y with the grain.");
    }

    [Fact]
    public void StripLineThroughThePart_FreesOnlyTheTail()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(5, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.Equal((60.0, 0.0, 36.0, 48.0), Of(mark.Drop));
    }

    [Fact]
    public void BandAndCornerPiece_EachGetAMark()
    {
        // A kept band across the top, and the corner piece beside the parts below it, cut off by a
        // vertical separator that stops at the band.
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(0, 30), CutOffAxis.Horizontal));
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical) { EndLimit = 30 });

        var marks = GrainMarks.For(plate);

        Assert.Equal(new[] { (0.0, 30.0, 96.0, 18.0), (60.0, 0.0, 36.0, 30.0) }, marks.Select(m => Of(m.Drop)));
        Assert.All(marks, mark => Assert.True(mark.Fits));
    }

    [Fact]
    public void SeparatorStoppingShortOfTheEdge_FreesNothing()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical) { EndLimit = 40 });

        Assert.Empty(GrainMarks.For(plate));
    }

    [Fact]
    public void GapInTheSeparator_FreesNothing()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical) { Gaps = [new CutOffGap(20, 22)] });

        Assert.Empty(GrainMarks.For(plate));
    }

    [Fact]
    public void NarrowDrop_HasNoRoomForTheMark()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(95, 0), CutOffAxis.Vertical));

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.False(mark.Fits);
        Assert.NotNull(mark.Reason);
        Assert.Null(GrainMarks.PostPart(plate));
    }

    [Fact]
    public void SmallDrop_TakesASmallerMark()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        var full = Bounds(GrainMarks.For(plate)[0]).Length;
        // 3 wide: too narrow for the full-size arrow inside its margins, wide enough for a smaller one.
        plate.CutOffs.Clear();
        plate.CutOffs.Add(new CutOff(new Vector(93, 0), CutOffAxis.Vertical));

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.True(mark.Fits);
        Assert.True(Bounds(mark).Length < full);
    }

    [Fact]
    public void StripLinesStoppingAtTheSeparator_LeaveTheTailAFullSizeMark()
    {
        // The automatic cut-offs' shape: strip lines every 2 in that stop at the separator split
        // the grid across the tail without cutting it.
        var open = PlateWithPart(Angle.HalfPI);
        open.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        var striped = PlateWithPart(Angle.HalfPI);
        striped.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        for (var y = 2.0; y < 48; y += 2)
            striped.CutOffs.Add(new CutOff(new Vector(0, y), CutOffAxis.Horizontal) { EndLimit = 60 });

        var tail = GrainMarks.For(striped).Single(m => Of(m.Drop) == (60.0, 0.0, 36.0, 48.0));

        Assert.True(tail.Fits);
        Assert.Equal(Bounds(Assert.Single(GrainMarks.For(open))).Width, Bounds(tail).Width, 6);
    }

    [Fact]
    public void DecimalLines_StillJoinTheCellsOfADrop()
    {
        // 24.1 + (96.3 - 24.1) is not exactly 96.3 in floating point; the cells still join.
        var plate = new Plate(48, 120) { CuttingParameters = new CuttingParameters { EtchGrainMarks = true } };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(0, 0)));
        plate.CutOffs.Add(new CutOff(new Vector(24.1, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(96.3, 0), CutOffAxis.Vertical) { EndLimit = 10 });

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.True(mark.Fits);
        Assert.Equal(72.05, Bounds(mark).Center.X, 6);
    }

    [Fact]
    public void LineStoppingInsideADrop_KeepsTheMarkOffIt()
    {
        // The tail's right half is cut from its left half only below Y 24, so the tail stays one
        // drop; the mark keeps clear of that cut.
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(78, 0), CutOffAxis.Vertical) { EndLimit = 24 });
        plate.CutOffs.Add(new CutOff(new Vector(0, 24), CutOffAxis.Horizontal) { EndLimit = 5 });

        var mark = Assert.Single(GrainMarks.For(plate));

        Assert.Equal((60.0, 0.0, 36.0, 48.0), Of(mark.Drop));
        Assert.True(mark.Fits);
        var bounds = Bounds(mark);
        Assert.False(bounds.Left < 78.5 && bounds.Right > 77.5 && bounds.Bottom < 24.5,
            "The mark lies over the cut at X 78.");
    }

    [Fact]
    public void PostPart_MarksItsLongRapidsForTheSafetyRaise()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));

        var codes = GrainMarks.PostPart(plate).Program.Codes;
        // The rapid out from the plate origin to the tail is longer than the default 12 in.
        var first = codes.FindIndex(code => code is RapidMove);
        Assert.True(HeadRaise.IsSafetyMarker(codes[first - 1]));
        // The short rapids between strokes are not.
        Assert.Equal(1, codes.Count(HeadRaise.IsMarker));

        plate.CuttingParameters.LongRapidRaiseDistance = 0;
        Assert.DoesNotContain(GrainMarks.PostPart(plate).Program.Codes, HeadRaise.IsMarker);
    }

    [Fact]
    public void PostVerification_ChecksTheGrainMarksRapidsAgainstTheClamps()
    {
        var nest = new Nest("N26-0001");
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        // On the rapid from the plate origin out to the tail's mark, clear of the part.
        plate.ClampZones.Add(new ClampZone("C1", new Box(49, 15, 3, 3)));
        nest.Plates.Add(plate);

        bool CrossesBeforeAnyPart(PostVerificationReport report) => report.Findings.Any(finding =>
            finding.Kind == PostVerificationKind.RapidCrossing && finding.PartNumber == null);
        PostVerificationReport ForPost(bool writesEtch) => PostVerificationAnalyzer.AnalyzeForPost(nest,
            new CIFiberPostProcessor(new CIFiberPostConfig { SkipScribe = !writesEtch }));

        Assert.True(CrossesBeforeAnyPart(PostVerificationAnalyzer.Analyze(nest)));
        Assert.True(CrossesBeforeAnyPart(ForPost(writesEtch: true)));
        // A post that writes no etch marks makes no rapid to them.
        Assert.False(CrossesBeforeAnyPart(ForPost(writesEtch: false)));
        plate.CuttingParameters.EtchGrainMarks = false;
        Assert.False(CrossesBeforeAnyPart(PostVerificationAnalyzer.Analyze(nest)));
    }

    [Fact]
    public void ClampOverTheMiddle_LeavesNoClearSpot()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        plate.ClampZones.Add(new ClampZone("C1", new Box(77, 23, 2, 2)));

        Assert.False(Assert.Single(GrainMarks.For(plate)).Fits);
    }

    [Fact]
    public void MillimeterPlate_ScalesTheMark()
    {
        var inch = PlateWithPart();
        inch.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        var metric = new Plate(48 * 25.4, 96 * 25.4) { Units = Units.Millimeters };
        metric.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 254, Width = 254 }.GetDrawing(),
            new Vector(0, 0)));
        metric.CutOffs.Add(new CutOff(new Vector(60 * 25.4, 0), CutOffAxis.Vertical));

        var inchLength = Bounds(GrainMarks.For(inch)[0]).Length;
        var metricLength = Bounds(GrainMarks.For(metric)[0]).Length;

        Assert.Equal(inchLength * 25.4, metricLength, 6);
    }

    [Fact]
    public void Off_PostsNothing()
    {
        var plate = PlateWithPart(on: false);
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));

        Assert.Single(GrainMarks.For(plate));
        Assert.Null(GrainMarks.PostPart(plate));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PlanCutting_ReportsTheMarksAndApplyTurnsThemOn(bool on)
    {
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(1, 1)));
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        var parameters = ExplicitContourTests.Parameters();
        parameters.EtchGrainMarks = on;

        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false).Plan();
        var summary = proposal.Describe("in");

        Assert.Equal(on, summary.Contains("  Grain marks: 1 drop gets the grain etched before anything is cut."));
        Assert.Equal(on, summary.Any(line => line.Contains("Grain marks")));
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        Assert.Equal(on, GrainMarks.PostPart(plate) != null);
    }

    [Fact]
    public void PostPart_EtchesEveryMarkAsScribeMovesOffThePlate()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(0, 30), CutOffAxis.Horizontal));
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical) { EndLimit = 30 });

        var part = GrainMarks.PostPart(plate);

        Assert.NotNull(part);
        Assert.Equal(GrainMarks.Name, part.BaseDrawing.Name);
        Assert.Equal(Vector.Zero, part.Location);
        Assert.DoesNotContain(part, plate.Parts);
        var lines = part.Program.Codes.OfType<LinearMove>().ToList();
        Assert.NotEmpty(lines);
        Assert.Equal(part.Program.Codes.OfType<Motion>().Count(m => m is not RapidMove), lines.Count);
        Assert.All(lines, move => Assert.Equal(LayerType.Scribe, move.Layer));
        // Each mark lies on its own drop.
        var drops = GrainMarks.For(plate).Select(m => m.Drop).ToList();
        Assert.All(part.Program.Codes.OfType<Motion>(), move =>
            Assert.Contains(drops, drop => drop.Contains(move.EndPoint)));
    }
}
