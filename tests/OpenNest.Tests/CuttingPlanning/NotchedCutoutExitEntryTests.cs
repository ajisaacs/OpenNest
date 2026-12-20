using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

// A cutout's lead-out ends in its slug, and the rapid out is made head up only when it leaves the
// cutout once. Here a 2.5 x 6.5 cutout has a 1 x 0.5 notch up from its top edge, and a small hole
// sits just above the notch, a little right of its middle. The catalog's tiers rank the cutout's
// rounded top-right corner first, whose way out to the hole runs up past the notch's corner. Plan
// Cutting first tries the entry where the straight line from the cutout toward the hole leaves it,
// on the notch's top edge: the lead-out ends just below it and the rapid out runs nearly straight
// up, meeting the cutout once.
public class NotchedCutoutExitEntryTests
{
    private static readonly Vector Start = new(-2, -2);
    private static readonly Vector HoleBelow = new(3.25, 2.25);
    private static readonly Vector HoleAbove = new(3.5, 10.5);
    // Where the line from the cutout's center (3.25, 6.5) to the hole's pierce, its center, leaves it.
    private static readonly Vector NotchTop = new(3.46875, 10);
    private const double HoleRadius = 0.15;

    private static Program NotchedCutoutBetweenHoles()
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(0, 0);
        program.LineTo(7, 0);
        program.LineTo(7, 12);
        program.LineTo(0, 12);
        program.LineTo(0, 0);

        // 2.5 x 6.5 cutout with 0.125 corners and a 1 x 0.5 notch up from the middle of its top edge.
        program.MoveTo(2.125, 9.5);
        program.ArcTo(2, 9.375, 2.125, 9.375, RotationType.CCW);
        program.LineTo(2, 3.125);
        program.ArcTo(2.125, 3, 2.125, 3.125, RotationType.CCW);
        program.LineTo(4.375, 3);
        program.ArcTo(4.5, 3.125, 4.375, 3.125, RotationType.CCW);
        program.LineTo(4.5, 9.375);
        program.ArcTo(4.375, 9.5, 4.375, 9.375, RotationType.CCW);
        program.LineTo(3.75, 9.5);
        program.LineTo(3.75, 10);
        program.LineTo(2.75, 10);
        program.LineTo(2.75, 9.5);
        program.LineTo(2.125, 9.5);

        foreach (var center in new[] { HoleBelow, HoleAbove })
        {
            program.MoveTo(center.X + HoleRadius, center.Y);
            program.ArcTo(center.X + HoleRadius, center.Y, center.X, center.Y, RotationType.CCW);
        }
        return program;
    }

    private static LeadOut LeadOut(string kind) => kind switch
    {
        "arc" => new ArcLeadOut { Radius = 0.125 },
        "line" => new LineLeadOut { Length = 0.125, ApproachAngle = 90 },
        _ => new NoLeadOut(),
    };

    private static CuttingParameters Parameters(string leadOut)
    {
        var lead = new LineLeadIn { Length = 0.15, ApproachAngle = 90 };
        return new CuttingParameters
        {
            ExternalLeadIn = lead,
            InternalLeadIn = lead,
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadOut = LeadOut(leadOut),
            PierceClearance = 0,
        };
    }

    private static int CutoutOrdinal(PreparedContours prepared)
    {
        var (contour, _, _) = Assert.Single(prepared.ContoursNear(new Vector(2, 6), 1e-6));
        return contour;
    }

    [Theory]
    [InlineData("line")]
    [InlineData("arc")]
    [InlineData("none")]
    public void TheEntryFacingTheNextCutLeadsTheCutoutsRanking(string leadOut)
    {
        var prepared = PreparedContours.Capture(NotchedCutoutBetweenHoles(), Parameters(leadOut));
        var cutout = CutoutOrdinal(prepared);
        var target = HoleAbove;

        var ranked = prepared.AutomaticEntryCandidatesWithFallbacks(cutout, target)
            .RankTowardNextCut(target, HoleBelow)
            .DepartingClear(prepared, target, default)
            .LeadingWithCleanExit(prepared, cutout, target, default);

        Assert.True(ranked[0].Choice.Point.DistanceTo(NotchTop) < 1e-6, $"First entry {ranked[0].Choice.Point}.");
    }

    // A convex cutout with a lead-out is entered facing the next cut too, ahead of its corners: the
    // line from its center (4, 4) toward (8, 6) leaves it at (5, 4.5).
    [Theory]
    [InlineData("line")]
    [InlineData("arc")]
    public void AConvexCutoutIsEnteredWhereTheWayToTheNextCutLeavesIt(string leadOut)
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0, 10);
        program.LineTo(0, 0);
        program.MoveTo(3, 3);
        program.LineTo(5, 3);
        program.LineTo(5, 5);
        program.LineTo(3, 5);
        program.LineTo(3, 3);
        var prepared = PreparedContours.Capture(program, Parameters(leadOut));
        var (cutout, _, _) = Assert.Single(prepared.ContoursNear(new Vector(3, 4), 1e-6));
        var target = new Vector(8, 6);
        var ranked = prepared.AutomaticEntryCandidatesWithFallbacks(cutout, target)
            .RankTowardNextCut(target, new Vector(-2, -2))
            .DepartingClear(prepared, target, default);

        var first = ranked.LeadingWithCleanExit(prepared, cutout, target, default)[0];
        Assert.True(first.Choice.Point.DistanceTo(new Vector(5, 4.5)) < 1e-6, $"First entry {first.Choice.Point}.");
        Assert.Equal(AutomaticEntryKind.ExitFacing, first.Kind);
    }

    [Theory]
    [InlineData("line")]
    [InlineData("arc")]
    public void PlanningEntersAtTheNotchAndRaisesTheHeadOnceOutOfTheSlug(string leadOut)
    {
        var part = new Part(new Drawing("notched", NotchedCutoutBetweenHoles()));
        var result = CuttingPlanService.Plan(new CuttingPlanRequest([part], Start,
            confirmedParameters: Parameters(leadOut)));

        Assert.True(result.Status == CuttingPlanStatus.Ready,
            $"{result.Status}: " + string.Join("; ", result.Findings.Select(f => f.Message)));
        Assert.Equal(0, result.HeadRaises);
        var program = result.ProposedOrder[0].CopyProgram();
        var execution = ExecutionMotionReader.Read(program, Vector.Zero, Start, default);
        var motions = execution.Motions;

        // The cutout is entered on the notch's top edge, where the line toward the hole leaves it.
        var cutoutLeadIn = Assert.Single(motions, m => m.Layer == LayerType.Leadin
            && m.End.X > 2 && m.End.X < 4.5 && m.End.Y > 3 && m.End.Y < 10.01);
        Assert.True(cutoutLeadIn.End.DistanceTo(NotchTop) < 1e-6, $"Cutout entered at {cutoutLeadIn.End}.");

        // Its lead-out ends in the slug, and the rapid out is raised and leaves the cutout once.
        var leadOutIndex = motions.ToList().FindIndex(m => m.Layer == LayerType.Leadout
            && m.Start is { } s && s.DistanceTo(NotchTop) < 1e-6);
        Assert.True(leadOutIndex >= 0, "The cutout has no lead-out.");
        var exit = motions[leadOutIndex + 1];
        Assert.True(exit.Rapid && exit.HeadRaised, "The rapid out of the cutout's slug is not raised.");
        var ring = motions.Skip(motions.ToList().IndexOf(cutoutLeadIn) + 1).TakeWhile(m => m.Layer != LayerType.Leadout)
            .Select(m => m.Curve).ToList();
        Assert.Single(PostVerificationGeometry.ContactPoints(exit.Start!.Value, exit.End, ring, default));
        Assert.True(exit.Start!.Value.DistanceTo(exit.End) < 1, $"Exit rapid {exit.Start} -> {exit.End}.");

        Assert.True(result.RapidDistance < RapidDistanceBound,
            $"Rapid travel {result.RapidDistance} is not below {RapidDistanceBound}.");
    }

    // Without a lead-out a convex cutout keeps the tiers' facing corner.
    [Fact]
    public void AConvexCutoutWithoutALeadOutKeepsItsRanking()
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0, 10);
        program.LineTo(0, 0);
        program.MoveTo(3, 3);
        program.LineTo(5, 3);
        program.LineTo(5, 5);
        program.LineTo(3, 5);
        program.LineTo(3, 3);
        var prepared = PreparedContours.Capture(program, Parameters("none"));
        var (cutout, _, _) = Assert.Single(prepared.ContoursNear(new Vector(3, 4), 1e-6));
        var target = new Vector(8, 6);
        var ranked = prepared.AutomaticEntryCandidatesWithFallbacks(cutout, target)
            .RankTowardNextCut(target, new Vector(-2, -2))
            .DepartingClear(prepared, target, default);

        Assert.Same(ranked, ranked.LeadingWithCleanExit(prepared, cutout, target, default));
    }

    // Without a lead-out the tool leaves from the cut, where it entered: from the notch's top edge it
    // runs straight up to the hole, clear of the cutout, rather than from a corner across the top.
    [Fact]
    public void WithoutALeadOutPlanningEntersAtTheNotchAndLeavesFromIt()
    {
        var part = new Part(new Drawing("notched", NotchedCutoutBetweenHoles()));
        var result = CuttingPlanService.Plan(new CuttingPlanRequest([part], Start,
            confirmedParameters: Parameters("none")));

        Assert.True(result.Status == CuttingPlanStatus.Ready,
            $"{result.Status}: " + string.Join("; ", result.Findings.Select(f => f.Message)));
        Assert.Equal(0, result.HeadRaises);
        var motions = ExecutionMotionReader.Read(result.ProposedOrder[0].CopyProgram(), Vector.Zero, Start, default)
            .Motions.ToList();
        var cutoutLeadIn = Assert.Single(motions, m => m.Layer == LayerType.Leadin
            && m.End.X > 2 && m.End.X < 4.5 && m.End.Y > 3 && m.End.Y < 10.01);
        Assert.True(cutoutLeadIn.End.DistanceTo(NotchTop) < 1e-6, $"Cutout entered at {cutoutLeadIn.End}.");
        var exit = motions.Skip(motions.IndexOf(cutoutLeadIn)).First(m => m.Rapid);
        Assert.True(exit.Start!.Value.DistanceTo(NotchTop) < 1e-6, $"Cutout left from {exit.Start}.");
        Assert.True(exit.End.DistanceTo(HoleAbove) < HoleRadius, $"Exit rapid {exit.Start} -> {exit.End}.");
        Assert.True(result.RapidDistance < NoLeadOutRapidDistanceBound,
            $"Rapid travel {result.RapidDistance} is not below {NoLeadOutRapidDistanceBound}.");
    }

    // Entered at the notch's top-right corner, as the tiers alone rank it, the part plans with 18.54 of
    // rapid travel; from the notch's top edge, 18.43.
    private const double NoLeadOutRapidDistanceBound = 18.5;

    // Entered at its top-right corner, as the tiers alone rank it, the part plans with 19.14 of rapid
    // travel with the arc lead-out and 19.21 with the line one; from the notch, 18.83 and 18.80.
    private const double RapidDistanceBound = 19;
}
