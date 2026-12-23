using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.Tests.Diagnostics;

/// <summary>A cut-off that runs through part material warns; one trimmed around the parts never does.</summary>
public class CutOffCrossingReviewTests
{
    private static Program Rectangle(double width, double height, Program into = null, double inset = 0)
    {
        var program = into ?? new Program();
        program.MoveTo(new Vector(inset, inset));
        program.LineTo(new Vector(width - inset, inset));
        program.LineTo(new Vector(width - inset, height - inset));
        program.LineTo(new Vector(inset, height - inset));
        program.LineTo(new Vector(inset, inset));
        return program;
    }

    private static Part Square(double x, double y) => new(new Drawing("square", Rectangle(10, 10)), new Vector(x, y));

    // The frame's inner opening runs from 2 to 18 on both axes.
    private static Part Frame(double x, double y) =>
        new(new Drawing("frame", Rectangle(20, 20, Rectangle(20, 20, inset: 2))), new Vector(x, y));

    private static Part Disc(double x, double y, double radius)
    {
        var program = new Program();
        program.MoveTo(new Vector(radius, 0));
        program.ArcTo(new Vector(radius, 0), new Vector(0, 0), RotationType.CCW);
        return new Part(new Drawing("disc", program), new Vector(x, y));
    }

    private static Plate PlateWith(double cutOffX, double clearance, params Part[] parts)
    {
        var plate = new Plate(48, 96);
        plate.Parts.AddRange(parts);
        plate.CutOffs.Add(new CutOff(new Vector(cutOffX, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings { PartClearance = clearance });
        return plate;
    }

    private static List<PostVerificationFinding> Crossings(Plate plate)
    {
        var nest = new Nest();
        nest.Plates.Add(plate);
        var report = PostVerificationAnalyzer.Analyze(nest);
        Assert.DoesNotContain(report.Findings, finding => finding.Kind == PostVerificationKind.Incomplete);
        var found = report.Findings.Where(finding => finding.Kind == PostVerificationKind.CutOffCrossing).ToList();
        Assert.Equal(found.Count > 0, report.ToDisplayText().Contains("Cut-offs through parts"));
        return found;
    }

    [Fact]
    public void APartAddedAcrossACutOffWarnsUntilTheCutOffIsTrimmedAgain()
    {
        var plate = PlateWith(40, 0.02);
        plate.Parts.Add(Square(35, 5));

        var finding = Assert.Single(Crossings(plate));
        Assert.Equal((1, 1, 2), (finding.PlateNumber, finding.PartNumber, finding.OtherPartNumber));
        Assert.Equal(40, finding.Location!.Value.X, 3);
        Assert.Equal(10, finding.Location!.Value.Y, 3);

        plate.RegenerateCutOffs(plate.CutOffSettings);
        Assert.Empty(Crossings(plate));
    }

    [Fact]
    public void ADisplayOnlyPartIsMaterialToo()
    {
        var plate = PlateWith(40, 0.02);
        plate.Parts.Add(Square(35, 5));
        plate.SetDisplayOnly(plate.Parts[^1], true);

        Assert.Single(Crossings(plate));
        plate.RegenerateCutOffs(plate.CutOffSettings);
        Assert.Empty(Crossings(plate));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.02)]
    [InlineData(0.25)]
    public void ATrimmedCutOffIsClear(double clearance)
    {
        // Through a square, a frame and a disc, and along, just off and just touching their edges.
        foreach (var x in new[] { 40, 35, 35.3, 45, 34.99, 45.01, 44.9999 })
            Assert.Empty(Crossings(PlateWith(x, clearance, Square(35, 1), Frame(30, 13), Disc(40, 40, 5))));
    }

    [Fact]
    public void ACutOffAlongAnEdgeOrInsideACutoutIsClear_AndOneJustInsideTheEdgeWarns()
    {
        var along = PlateWith(40, 0.02);
        along.Parts.Add(Square(40, 5));
        Assert.Empty(Crossings(along));

        var inside = PlateWith(40, 0.02);
        inside.Parts.Add(Square(39.99, 5));
        Assert.Single(Crossings(inside));

        var opening = new Plate(48, 96);
        opening.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical) { StartLimit = 10, EndLimit = 20 });
        opening.RegenerateCutOffs(new CutOffSettings());
        opening.Parts.Add(Frame(30, 5));
        Assert.Empty(Crossings(opening));
    }

    [Fact]
    public void ACanceledCheckStops()
    {
        var plate = PlateWith(40, 0.02);
        var nest = new Nest();
        nest.Plates.Add(plate);
        Assert.Throws<OperationCanceledException>(() =>
            PostVerificationAnalyzer.Analyze(nest, new CancellationToken(canceled: true)));
    }
}
