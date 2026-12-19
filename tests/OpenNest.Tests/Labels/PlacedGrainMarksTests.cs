using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;
using OpenNest.Shapes;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests.Labels;

/// <summary>
/// Grain marks placed by hand (<see cref="Plate.GrainMarkSpots"/>): each is the grain symbol at
/// full size, centered where it was placed and running along the plate's grain at any angle,
/// etched before anything is cut whether or not the plate's settings ask for drop marks.
/// </summary>
public class PlacedGrainMarksTests
{
    // A 48 x 96 sheet (Y x X) with half an inch of edge spacing and one 10 x 10 part in the
    // origin corner; the drop-mark setting off unless asked for.
    private static Plate PlateWithPart(double grain = 0, bool dropMarks = false)
    {
        var plate = new Plate(48, 96) { GrainAngle = grain, EdgeSpacing = new Spacing(0.5, 0.5) };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(0, 0)));
        plate.CuttingParameters = new CuttingParameters { EtchGrainMarks = dropMarks };
        return plate;
    }

    private static List<Vector> Points(IEnumerable<Stroke> strokes) => strokes.SelectMany(s => s.Points()).ToList();

    [Fact]
    public void PlacedMark_IsTheGrainSymbolCenteredOnItsSpot()
    {
        var plate = PlateWithPart();
        plate.GrainMarkSpots.Add(new Vector(40, 20));

        var strokes = GrainMarks.Strokes(plate);

        var points = Assert.Single(strokes).Points().ToList();
        Assert.Equal(4, points.Count);
        // A 3 in line along X through the spot, with a barb back from each end on opposite sides,
        // 0.25 in tall in all.
        Assert.Equal(new Vector(38.5, 20), points[1]);
        Assert.Equal(new Vector(41.5, 20), points[2]);
        Assert.True(points[0].X > points[1].X && points[3].X < points[2].X, "Each barb runs back along the line.");
        Assert.True((points[0].Y - 20) * (points[3].Y - 20) < 0, "The barbs are on opposite sides.");
        Assert.Equal(0.25, points.Max(q => q.Y) - points.Min(q => q.Y), 9);
    }

    [Fact]
    public void PlacedMark_IsEtchedWithTheDropMarkSettingOff()
    {
        var plate = PlateWithPart();
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        Assert.Null(GrainMarks.PostPart(plate));

        plate.GrainMarkSpots.Add(new Vector(40, 20));

        var part = GrainMarks.PostPart(plate);
        Assert.NotNull(part);
        var lines = part.Program.Codes.OfType<LinearMove>().ToList();
        Assert.Equal(3, lines.Count);
        Assert.All(lines, move => Assert.Equal(LayerType.Scribe, move.Layer));
        // Only the placed mark: the drop is not marked with the setting off.
        Assert.All(part.Program.Codes.OfType<Motion>(), move =>
            Assert.True(move.EndPoint.DistanceTo(new Vector(40, 20)) < 2, $"{move.EndPoint}"));
    }

    [Fact]
    public void WithTheSettingOn_DropMarksComeFirstThenPlacedOnes()
    {
        var plate = PlateWithPart(dropMarks: true);
        plate.CutOffs.Add(new CutOff(new Vector(60, 0), CutOffAxis.Vertical));
        plate.GrainMarkSpots.Add(new Vector(40, 20));

        var strokes = GrainMarks.Strokes(plate);

        Assert.Equal(2, strokes.Count);
        Assert.Equal(GrainMarks.For(plate).Single().Strokes.Single().Points(), strokes[0].Points());
        Assert.Equal(GrainMarks.PlacedMark(plate, new Vector(40, 20)).Single().Points(), strokes[1].Points());
    }

    [Theory]
    [InlineData(System.Math.PI / 2)]
    [InlineData(System.Math.PI / 6)]
    public void PlacedMark_RunsAlongTheGrainAtAnyAngle(double grain)
    {
        var plate = PlateWithPart(grain);
        var center = new Vector(40, 20);

        var points = Points(GrainMarks.PlacedMark(plate, center));

        var along = points[2] - points[1];
        var length = points[1].DistanceTo(points[2]);
        Assert.Equal(3, length, 9);
        Assert.Equal(PortableMath.Sin(grain), along.Y / length, 9);
        Assert.Equal(PortableMath.Cos(grain), along.X / length, 9);
        Assert.Equal(center, (points[1] + points[2]) / 2);
    }

    [Fact]
    public void MillimeterPlate_ScalesThePlacedMark()
    {
        var plate = new Plate(48 * 25.4, 96 * 25.4) { Units = Units.Millimeters };

        var points = Points(GrainMarks.PlacedMark(plate, new Vector(500, 500)));

        Assert.Equal(3 * 25.4, points[1].DistanceTo(points[2]), 9);
    }

    [Fact]
    public void SpotOffTheSheet_IsNotEtched()
    {
        var plate = PlateWithPart();
        plate.GrainMarkSpots.Add(new Vector(120, 20));

        Assert.Empty(GrainMarks.PlacedSpots(plate));
        Assert.Empty(GrainMarks.Strokes(plate));
        Assert.Null(GrainMarks.PostPart(plate));
    }

    [Fact]
    public void MarkReachingPastTheSheetEdge_IsNotEtched()
    {
        var plate = PlateWithPart();
        // The center is on the 96 in sheet, but the mark reaches 1.5 in either way along X.
        plate.GrainMarkSpots.Add(new Vector(95.5, 20));

        Assert.False(GrainMarks.PlacedMarkFits(plate, new Vector(95.5, 20)));
        Assert.True(GrainMarks.PlacedMarkFits(plate, new Vector(94.5, 20)));
        Assert.Null(GrainMarks.PostPart(plate));
    }

    [Fact]
    public void OutlinedSheet_TakesOnlyMarksWhollyOnItsMaterial()
    {
        // An L-shaped 48 x 96 sheet: the corner beyond X 60 and above Y 24 is missing, and a
        // 4 x 4 obstacle sits at (20, 20).
        var plate = PlateWithPart();
        plate.Outline = new SheetOutline(
            [new Vector(0, 0), new Vector(96, 0), new Vector(96, 24), new Vector(60, 24), new Vector(60, 48), new Vector(0, 48)],
            [[new Vector(20, 20), new Vector(24, 20), new Vector(24, 24), new Vector(20, 24)]]);

        Assert.True(GrainMarks.PlacedMarkFits(plate, new Vector(80, 10)));
        // Within the bounding box but in the missing corner, or reaching over its edge.
        Assert.False(GrainMarks.PlacedMarkFits(plate, new Vector(80, 30)));
        Assert.False(GrainMarks.PlacedMarkFits(plate, new Vector(61, 30)));
        // Over the obstacle.
        Assert.False(GrainMarks.PlacedMarkFits(plate, new Vector(19.5, 22)));
    }

    [Fact]
    public void PostVerification_FlagsAPlacedMarkEtchedOverAClamp()
    {
        var nest = new Nest("N26-0001");
        var plate = PlateWithPart();
        // On the etch stroke, clear of the rapid out to its start.
        plate.ClampZones.Add(new Clamps.ClampZone("C1", new Box(40.5, 19.8, 0.5, 0.4)));
        nest.Plates.Add(plate);
        bool EtchesOverTheClamp() => PostVerificationAnalyzer.Analyze(nest).Findings.Any(finding =>
            finding.Kind == PostVerificationKind.Overlap && finding.ClampId == "C1" && finding.PartNumber == null);

        Assert.False(EtchesOverTheClamp());
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        Assert.True(EtchesOverTheClamp());
    }

    [Fact]
    public void PostVerification_WarnsOfAPlacedMarkEtchedOverAPart()
    {
        var nest = new Nest("N26-0001");
        var plate = PlateWithPart();
        nest.Plates.Add(plate);
        IEnumerable<PostVerificationFinding> OverThePart() => PostVerificationAnalyzer.Analyze(nest).Findings
            .Where(finding => finding.Kind == PostVerificationKind.Overlap && finding.PartNumber == 1
                && finding.Message.Contains("Grain mark 1 placed by hand is etched over this part"));

        // Clear of the 10 x 10 part in the corner.
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        Assert.Empty(OverThePart());
        // Half over it.
        plate.GrainMarkSpots[0] = new Vector(10, 5);
        Assert.Single(OverThePart());
    }

    [Fact]
    public void PlacingAMark_AfterPosting_MeansPostingAgainButLeavesThePlanCurrent()
    {
        var plate = PlateWithPart();
        plate.CuttingPlan = CuttingPlanStamp.Capture(plate, verified: true);
        plate.PostedLayout = CuttingPlanStamp.PostedFingerprintOf(plate);
        // Without placed marks the posted stamp is the layout fingerprint, as before they existed.
        Assert.Equal(CuttingPlanStamp.FingerprintOf(plate), plate.PostedLayout);

        plate.GrainMarkSpots.Add(new Vector(40, 20));

        Assert.False(plate.IsPosted);
        Assert.True(plate.CuttingPlan.Matches(plate));
    }

    [Fact]
    public void ClearNest_ClearsThePlacedMarks()
    {
        var nest = new Nest("N26-0001");
        var plate = new Plate(48, 96);
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        nest.Plates.Add(plate);
        var plates = new PlateManager(nest);

        Assert.True(plates.CanClearAll);
        plates.ClearAll();

        Assert.Empty(nest.Plates[0].GrainMarkSpots);
    }

    [Fact]
    public void PlacedMarkAt_FindsTheMarkUnderThePoint()
    {
        var plate = PlateWithPart(System.Math.PI / 2);
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        plate.GrainMarkSpots.Add(new Vector(60, 20));

        // The grain runs along Y, so the mark reaches 1.5 in up and down from its center.
        Assert.Equal(0, GrainMarks.PlacedMarkAt(plate, new Vector(40, 21.4), 0.01));
        Assert.Equal(1, GrainMarks.PlacedMarkAt(plate, new Vector(60.1, 19), 0.01));
        Assert.Equal(-1, GrainMarks.PlacedMarkAt(plate, new Vector(41, 20), 0.01));
        Assert.Equal(-1, GrainMarks.PlacedMarkAt(plate, new Vector(40, 21.6), 0.01));
    }

    [Fact]
    public void PostPart_RaisesForTheLongRapidToAPlacedMark()
    {
        var plate = PlateWithPart();
        plate.GrainMarkSpots.Add(new Vector(80, 40));

        var codes = GrainMarks.PostPart(plate).Program.Codes;

        var first = codes.FindIndex(code => code is RapidMove);
        Assert.True(HeadRaise.IsSafetyMarker(codes[first - 1]));
    }

    [Fact]
    public void QuarterTurn_KeepsThePlacedMarkOnItsMaterial()
    {
        var plate = PlateWithPart();
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        var before = Points(GrainMarks.Strokes(plate));

        plate.Rotate90(RotationType.CCW);

        // A turn about the origin, then back onto the sheet: (x, y) -> (48 - y, x).
        var spot = Assert.Single(plate.GrainMarkSpots);
        Assert.Equal(28, spot.X, 9);
        Assert.Equal(40, spot.Y, 9);
        // The grain turned with the sheet, so the mark still runs with it.
        var after = Points(GrainMarks.Strokes(plate));
        Assert.Equal(3, after[1].DistanceTo(after[2]), 9);
        Assert.Equal(0, after[2].X - after[1].X, 9);
        Assert.NotEqual(before[1].X, after[1].X);
    }

    [Fact]
    public void CopyLayout_KeepsThePlacedMarks()
    {
        var plate = PlateWithPart();
        plate.GrainMarkSpots.Add(new Vector(40, 20));

        var copy = plate.CopyLayout();

        Assert.Equal(plate.GrainMarkSpots, copy.GrainMarkSpots);
        Assert.NotSame(plate.GrainMarkSpots, copy.GrainMarkSpots);
    }

    [Fact]
    public void PostVerification_ChecksThePlacedMarksRapidsAgainstTheClamps()
    {
        var nest = new Nest("N26-0001");
        var plate = PlateWithPart();
        // On the rapid from the plate origin out to the placed mark.
        plate.ClampZones.Add(new Clamps.ClampZone("C1", new Box(19, 9, 2, 2)));
        nest.Plates.Add(plate);
        bool CrossesBeforeAnyPart() => PostVerificationAnalyzer.Analyze(nest).Findings.Any(finding =>
            finding.Kind == PostVerificationKind.RapidCrossing && finding.PartNumber == null);

        Assert.False(CrossesBeforeAnyPart());
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        Assert.True(CrossesBeforeAnyPart());
    }

    [Fact]
    public void PlanCutting_ShowsAndCountsThePlacedMarks()
    {
        var plate = new Plate(48, 96) { EdgeSpacing = new Spacing(0.5, 0.5) };
        plate.Parts.Add(new Part(new RectangleShape { Name = "SQ", Length = 10, Width = 10 }.GetDrawing(),
            new Vector(1, 1)));
        plate.GrainMarkSpots.Add(new Vector(40, 20));
        var parameters = ExplicitContourTests.Parameters();

        var proposal = CuttingPlanBatch.Capture([plate], parameters, preservePartOrder: false).Plan();

        Assert.Contains("  Grain marks placed by hand: 1 etched before anything is cut.", proposal.Describe("in"));
        var preview = proposal.BuildPreview(0);
        Assert.Equal(plate.GrainMarkSpots, preview.GrainMarkSpots);
        Assert.Equal(Points(GrainMarks.Strokes(plate)), Points(GrainMarks.Strokes(preview)));
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply().Status);
        Assert.Single(plate.GrainMarkSpots);
    }
}
