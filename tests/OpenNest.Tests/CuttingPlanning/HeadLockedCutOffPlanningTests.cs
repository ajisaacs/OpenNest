using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CutOffs;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// Plan Cutting may cut a head-locked cut-off's far-edge segment from either end, and Apply keeps
/// the chosen direction on the definition. Without the head lock the direction stays fixed.
/// </summary>
public class HeadLockedCutOffPlanningTests
{
    [Fact]
    public void Plan_StartsAHeadLockedSegmentAtTheFarEdgeWhenTheToolIsThere_AndApplyKeepsIt()
    {
        var (plate, cutOff) = SingleLine(headLock: 1.5);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, startPoint: new Vector(40, 60), confirmedParameters: Parameters));

        Assert.True(result.Status == CuttingPlanStatus.Ready && result.IndependentlyReplayed, Describe(result));
        var proposal = Assert.Single(result.ProposedOrder);
        Assert.True(proposal.ReversesCutOff);
        Assert.True(CutOff.StartsAtFarEdge(proposal.CopyProgram()));

        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        Assert.True(cutOff.FarEdgeFirst);
        var segment = Assert.Single(plate.Parts);
        Assert.True(CutOff.StartsAtFarEdge(segment.Program));
        Assert.True(CutOff.StartsAtFarEdge(cutOff.Drawing.Program));

        // Regeneration keeps the direction, and replanning from the origin turns it back.
        plate.RegenerateCutOffs(new CutOffSettings());
        Assert.True(CutOff.StartsAtFarEdge(Assert.Single(plate.Parts).Program));
        var back = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: Parameters));
        Assert.True(back.Status == CuttingPlanStatus.Ready, Describe(back));
        Assert.True(Assert.Single(back.ProposedOrder).ReversesCutOff);
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([back]).Status);
        Assert.False(cutOff.FarEdgeFirst);
        Assert.False(CutOff.StartsAtFarEdge(Assert.Single(plate.Parts).Program));
    }

    [Fact]
    public void Plan_KeepsTheDirectionWhenTheToolIsAtTheOrigin()
    {
        var (plate, cutOff) = SingleLine(headLock: 1.5);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: Parameters));

        Assert.True(result.Status == CuttingPlanStatus.Ready, Describe(result));
        Assert.False(Assert.Single(result.ProposedOrder).ReversesCutOff);
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        Assert.False(cutOff.FarEdgeFirst);
    }

    [Fact]
    public void Plan_NeverReversesACutOffWithoutTheHeadLock()
    {
        var (plate, _) = SingleLine(headLock: 0);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, startPoint: new Vector(40, 60), confirmedParameters: Parameters));

        Assert.True(result.Status == CuttingPlanStatus.Ready, Describe(result));
        var proposal = Assert.Single(result.ProposedOrder);
        Assert.False(proposal.ReversesCutOff);
        Assert.Equal(new Vector(40, 0), proposal.CopyProgram().Codes.OfType<RapidMove>().First().EndPoint);
    }

    // A line through a part is cut in segments placed before the part; only the segment reaching
    // the far edge is head-locked, so only it may be started from that edge.
    [Fact]
    public void Plan_SegmentsBeforeAPart_OnlyTheFarEdgeSegmentMayStartAtTheFarEdge()
    {
        var (plate, cutOff) = SingleLine(headLock: 1.5);
        plate.Parts.Add(TestHelpers.MakePartAt(35, 30, 10));
        plate.RegenerateCutOffs(new CutOffSettings());
        var segments = CutOffSegments.Of(plate, cutOff);
        Assert.Equal(2, segments.Count);
        // Segments due in the same gap chain in plate order: the far one first, from the start point.
        plate.Parts.Reorder([segments[1].Part, segments[0].Part, plate.Parts.Single(p => !p.BaseDrawing.IsCutOff)]);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, startPoint: new Vector(40, 62),
            confirmedParameters: Parameters));

        Assert.True(result.Status == CuttingPlanStatus.Ready && result.IndependentlyReplayed, Describe(result));
        var order = result.ProposedOrder.Select(p => p.SourcePart).ToList();
        var part = plate.Parts.Single(p => !p.BaseDrawing.IsCutOff);
        Assert.All(segments, segment => Assert.True(order.IndexOf(segment.Part) < order.IndexOf(part)));
        var far = result.ProposedOrder.Single(p => ReferenceEquals(p.SourcePart, segments[1].Part));
        Assert.True(far.ReversesCutOff);
        Assert.False(result.ProposedOrder.Single(p => ReferenceEquals(p.SourcePart, segments[0].Part)).ReversesCutOff);

        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        Assert.True(cutOff.FarEdgeFirst);
        Assert.True(CutOff.StartsAtFarEdge(segments[1].Part.Program));
        Assert.False(HeadHeightLock.IsMarked(segments[0].Part.Program));
    }

    [Fact]
    public void Apply_ChangedDirectionAfterPlanning_IsStale()
    {
        var (plate, cutOff) = SingleLine(headLock: 1.5);
        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, startPoint: new Vector(40, 60), confirmedParameters: Parameters));
        Assert.True(result.Status == CuttingPlanStatus.Ready, Describe(result));

        cutOff.FarEdgeFirst = true;

        Assert.Equal(CuttingCommitStatus.Stale, CuttingPlanService.Apply([result]).Status);
        Assert.False(CutOff.StartsAtFarEdge(Assert.Single(plate.Parts).Program));
    }

    // A production nest: four flange rings in two staggered columns, the right column one part spacing short
    // of a head-locked scrap cut-off that separates the sheet. Only the top right ring, cut last,
    // reaches the cut-off, and only its far-edge end: its origin-side start lies below the other
    // right-column ring. The ring before the cut-off must face that far end; facing the origin-side
    // start left it at its bottom, and the rapid back up to the far edge ran over the ring just cut.
    [Fact]
    public void Plan_PartBeforeAHeadLockedSeparator_FacesTheFarEdgeEndItIsCutFrom()
    {
        var plate = FlangeRingsBesideASeparator();

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: FlangeParameters(),
            preservePartOrder: true));

        Assert.True(result.Status == CuttingPlanStatus.Ready && result.IndependentlyReplayed, Describe(result));
        var last = result.ProposedOrder[^1];
        Assert.True(last.IsCutOff && last.ReversesCutOff);
        Assert.Same(plate.Parts[3], result.ProposedOrder[^2].SourcePart);
    }

    // The same plate with a free order. Costed from the separator's origin-side start, the tour
    // ended on the bottom rings, whose rapid to either start crosses rings already cut; the search
    // ran out and kept the current order. Costed from its far-edge end too, which the head lock
    // lets it be cut from, the tour finishes on the top right ring and the new order plans Ready.
    [Fact]
    public void Plan_FreeOrder_EndsBesideTheEndAHeadLockedSeparatorIsCutFrom()
    {
        var plate = FlangeRingsBesideASeparator();

        var plan = Assert.Single(CuttingPlanBatch.Capture([plate], FlangeParameters(), preservePartOrder: false)
            .Plan().Plates);

        Assert.True(plan.IsRouteReady, Describe(plan.Result));
        Assert.False(plan.KeptCurrentOrder);
        var last = plan.Result.ProposedOrder[^1];
        Assert.True(last.IsCutOff && last.ReversesCutOff);
        Assert.Same(plate.Parts[3], plan.Result.ProposedOrder[^2].SourcePart);

        // The full search alone, without the batch's short first pass, finds it too.
        var full = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: FlangeParameters(),
            expansionBudget: CuttingPlanBatch.PlateBudget(plate.Parts.Count)));
        Assert.True(full.Status == CuttingPlanStatus.Ready && full.IndependentlyReplayed, Describe(full));
        Assert.True(full.ProposedOrder[^1].ReversesCutOff);
    }

    private static Plate FlangeRingsBesideASeparator()
    {
        var plate = new Plate(new Size(48, 96))
        {
            PartSpacing = 0.25,
            EdgeSpacing = new Spacing(0.25, 0.25),
            SupportBed = new OpenNest.Support.SupportGrid(2, 2, registrationTolerance: 0.125, stabilityMargin: 0.25),
        };
        var small = Flange("flange-a", -0.1169055982, 5.40625, 1.34375);
        var large = Flange("flange-b", -0.5231555982, 5, 1.75);
        plate.Parts.Add(new Part(small, new Vector(7.218867531118205, 13.131029095041303)));
        plate.Parts.Add(new Part(small, new Vector(15.315900000000006, 24.262600000000003)));
        plate.Parts.Add(new Part(large, new Vector(7.218867531118205, 35.394200000000005)));
        plate.Parts.Add(new Part(large, new Vector(15.315900000000006, 46.525800000000004)));
        var settings = new CutOffSettings { Overtravel = 0.75, MinSegmentLength = 1, LockHeadHeight = true, HeadLockOvercut = 0.25 };
        var staged = AutomaticCutOffBatch.Stage([plate], new AutomaticCutOffOptions
        {
            Spacing = 35,
            MinimumStripLength = 17.5,
            MinimumTailLength = 12,
            KeepHorizontalRemnant = true,
        }, settings);
        var cutOff = Assert.Single(Assert.Single(staged.Plans).Definitions);
        Assert.Equal(CutOffAxis.Vertical, cutOff.Axis);
        return plate;
    }

    // Six bolt holes on a 6.125 circle, the bore, then the 13.5 OD: the drawing as saved.
    private static Drawing Flange(string name, double toBore, double boreRadius, double toOutside) =>
        new(name, new OpenNest.IO.ProgramReader(new System.IO.MemoryStream(System.Text.Encoding.UTF8.GetBytes(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"""
            G91
            G00X0Y0
            G03X0Y0I-0.21875J0
            G00X5.3044055982Y-3.0625
            G03X0Y0I-0.21875J0
            G00X-5.3044055982Y-9.1875
            G03X0Y0I-0.21875J0
            G00X-5.3044055982Y3.0625
            G03X0Y0I-0.21875J0
            G00X0Y6.125
            G03X0Y0I-0.21875J0
            G00X10.6088111964Y-6.125
            G03X0Y0I-0.21875J0
            G00X{toBore}Y3.0625
            G03X0Y0I-{boreRadius}J0
            G00X{toOutside}Y0
            G02X0Y0I-6.75J0
            """)))).Read());

    // The CI Fiber 4020's 3/16 stainless settings the nest was planned with.
    private static OpenNest.CNC.CuttingStrategy.CuttingParameters FlangeParameters() => new()
    {
        Kerf = 0.01,
        ExternalLeadIn = new OpenNest.CNC.CuttingStrategy.LineLeadIn { Length = 0.15, ApproachAngle = 60 },
        ExternalLeadOut = new OpenNest.CNC.CuttingStrategy.LineLeadOut { Length = 0.1, ApproachAngle = 60 },
        InternalLeadIn = new OpenNest.CNC.CuttingStrategy.LineLeadIn { Length = 0.15, ApproachAngle = 60 },
        InternalLeadOut = new OpenNest.CNC.CuttingStrategy.NoLeadOut(),
        PierceClearance = 0.0625,
        PierceDiameter = 0.03,
        SupportTabs = true,
        TabSizeMaxWidth = 12,
        SliceTippingSlugs = true,
    };

    private static readonly OpenNest.CNC.CuttingStrategy.CuttingParameters Parameters = ExplicitContourTests.Parameters();

    private static (Plate Plate, CutOff CutOff) SingleLine(double headLock)
    {
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(60, 120);
        var cutOff = new CutOff(new Vector(40, 0), CutOffAxis.Vertical) { HeadLockOvercut = headLock };
        plate.CutOffs.Add(cutOff);
        plate.RegenerateCutOffs(new CutOffSettings());
        return (plate, cutOff);
    }

    private static string Describe(CuttingPlanResult r) =>
        $"{r.Status}, expanded {r.Expansions}: " + string.Join("; ", r.Findings.Select(f => f.Message));
}
