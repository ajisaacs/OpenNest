using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Diagnostics;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.CincinnatiCIFiber;

namespace OpenNest.Tests.Diagnostics;

/// <summary>
/// The CI Fiber post leaves etch marks out by default, so the head travels straight from the cut before
/// a mark to the cut after it. Pre-post verification checks that joined rapid, not the two it replaces.
/// </summary>
public class SkippedMarkRapidTests
{
    // Every nest cuts a 4 x 4 square at (5, 5) first, ending on its lower-left corner.
    private static readonly Vector First = new(5, 5);

    [Fact]
    public void JoinedRapidOverACutPart_IsReported()
    {
        // The mark below the first square takes the placed route around it; straight on runs through it.
        var nest = NestOf(Square(), Part(new(15, 7), Mark(new(-5, -4), new(-2, -4)), Cut()));

        Assert.Empty(PostVerificationAnalyzer.Analyze(nest).Findings);
        Assert.Empty(Verify(nest, skipMarks: false).Findings);
        var finding = Assert.Single(Verify(nest).Findings);

        Assert.Equal(PostVerificationKind.RapidCrossing, finding.Kind);
        Assert.Equal((2, 1), (finding.PartNumber, finding.OtherPartNumber));
        Assert.Equal((First, new Vector(14.5, 7)), (finding.RapidStart, finding.RapidEnd));
        Assert.Contains("etch marks", finding.Message);
        Assert.Contains("G0X14.5Y7", CIFiberReplay.Post(nest));
    }

    [Fact]
    public void JoinedRapid_IsFollowedAcrossPartsThatOnlyHaveMarks()
    {
        var nest = NestOf(Square(), Part(new(10, 3), Mark(new(0, 0), new(3, 0))), Part(new(15, 7), Cut()));

        var finding = Assert.Single(Verify(nest).Findings);

        Assert.Equal(PostVerificationKind.RapidCrossing, finding.Kind);
        Assert.Equal(3, finding.PartNumber);
        Assert.Equal((First, new Vector(14.5, 7)), (finding.RapidStart, finding.RapidEnd));
    }

    [Fact]
    public void RaiseMarkedOnASkippedMark_CoversTheJoinedRapid()
    {
        var nest = NestOf(Square(), Part(new(15, 7), [new Comment(HeadRaise.Marker)], Mark(new(-5, -4), new(-2, -4)), Cut()));

        Assert.Empty(Verify(nest).Findings);
    }

    [Fact]
    public void CrossingOnlyOnTheWayToASkippedMark_IsNotReported()
    {
        var nest = NestOf(Square(), Part(new(15, 1), Mark(new(-3, 11), new(-2, 11)), Cut()));

        Assert.Equal(PostVerificationKind.RapidCrossing, Assert.Single(Verify(nest, skipMarks: false).Findings).Kind);
        Assert.Empty(Verify(nest).Findings);
    }

    [Fact]
    public void LabelsInsideTheirParts_AddNoWarnings()
    {
        // Right to left, so no rapid runs along the edge just cut.
        var parts = Enumerable.Range(0, 4)
            .Select(i => Part(new(23 - 6 * i, 5), Mark(new(1, 2), new(3, 2)), Mark(new(1, 3), new(3, 3)), Cut()));
        var nest = Planned(NestOf([.. parts]));

        Assert.Empty(Verify(nest).Findings);
    }

    [Fact]
    public void JoinedRapidOverTheSafetyRaiseDistance_IsReported()
    {
        var nest = Planned(LongJoin());

        Assert.Empty(Verify(nest, skipMarks: false).Findings);
        var report = Verify(nest);
        var finding = Assert.Single(report.Findings);

        Assert.Equal(PostVerificationKind.LongRapid, finding.Kind);
        Assert.Equal(2, finding.PartNumber);
        Assert.Equal((First, new Vector(19.5, 1)), (finding.RapidStart, finding.RapidEnd));
        Assert.False(report.CanPost(false));
        Assert.Contains("Long rapids: 1 warning(s)", report.ToDisplayText());
    }

    [Fact]
    public void LongJoinedRapid_IsNotReported_WhereThePlanRaisesNoLongRapids()
    {
        // Never planned, so nothing else on the plate is raised for its length either.
        Assert.Empty(Verify(LongJoin()).Findings);
        Assert.Empty(Verify(Planned(LongJoin(), raiseDistance: 0)).Findings);
        Assert.Empty(Verify(Planned(LongJoin([new Comment(HeadRaise.SafetyMarker)]))).Findings);
    }

    [Fact]
    public void JoinedRapidNoLongerThanAPlacedHeadDownOne_IsNotReported()
    {
        // The rapid to the mark was already over the distance and unmarked, as into a locked program.
        var nest = Planned(NestOf(Square(), Part(new(20, 1), Mark(new(-2, 0), new(-1, 0)), Cut())));

        Assert.Empty(Verify(nest).Findings);
    }

    private static Nest LongJoin(params ICode[] beforeMark) =>
        NestOf(Square(), Part(new(20, 1), beforeMark, Mark(new(-8, 1), new(-7, 1)), Cut()));

    private static PostVerificationReport Verify(Nest nest, bool skipMarks = true) =>
        PostVerificationAnalyzer.AnalyzeForPost(nest,
            new CIFiberPostProcessor(new CIFiberPostConfig { SkipScribe = skipMarks }));

    private static Nest Planned(Nest nest, double raiseDistance = 12)
    {
        var plate = nest.Plates[0];
        plate.CuttingParameters = new CuttingParameters { LongRapidRaiseDistance = raiseDistance };
        plate.CuttingPlan = CuttingPlanStamp.Capture(plate, verified: true);
        return nest;
    }

    private static Nest NestOf(params Part[] parts)
    {
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        var plate = new Plate(60, 120);
        foreach (var part in parts)
            plate.Parts.Add(part);
        nest.Plates.Add(plate);
        return nest;
    }

    private static Part Square() => Part(First, Cut());

    private static Part Part(Vector location, params ICode[][] codes)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.AddRange(codes.SelectMany(group => group));
        return new Part(new Drawing("SYN-ETCH", program), location);
    }

    private static ICode[] Mark(Vector from, Vector to) =>
        [new RapidMove(from), new LinearMove(to) { Layer = LayerType.Scribe }];

    private static ICode[] Cut() =>
    [
        new RapidMove(new Vector(-0.5, 0)),
        new LinearMove(Vector.Zero) { Layer = LayerType.Leadin },
        .. new[] { new Vector(0, 4), new Vector(4, 4), new Vector(4, 0), Vector.Zero }
            .Select(corner => new LinearMove(corner) { Layer = LayerType.Cut }),
    ];
}
