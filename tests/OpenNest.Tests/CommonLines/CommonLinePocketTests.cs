using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CommonLines;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CommonLines;

/// <summary>
/// Pockets between joined parts (docs/common-line-cutting.md#pockets): facing notches whose shared
/// spans stop either side of them enclose scrap. The member cut first cuts its common lines first,
/// each pierced in the scrap before it, then each pocket as a hole pierced in its middle, then the
/// rest of its outside; its partner never cuts its notches.
/// </summary>
public class CommonLinePocketTests
{
    private const double Kerf = CommonLinePlanningTests.Kerf;
    private const double Width = 10;
    private const double Height = 4;

    // The notches' spans along the shared edge, in part coordinates.
    private static readonly (double From, double To)[] Notches = [(2, 3.5), (6.5, 8)];

    /// <summary>A Width x Height plate part with <see cref="Notches"/> <paramref name="depth"/> deep into its top or bottom edge.</summary>
    private static Drawing Notched(bool top, double depth)
    {
        var program = new Program();
        if (top)
        {
            program.Codes.Add(new RapidMove(0, 0));
            program.Codes.Add(new LinearMove(Width, 0));
            program.Codes.Add(new LinearMove(Width, Height));
            foreach (var (from, to) in Notches.Reverse())
            {
                program.Codes.Add(new LinearMove(to, Height));
                program.Codes.Add(new LinearMove(to, Height - depth));
                program.Codes.Add(new LinearMove(from, Height - depth));
                program.Codes.Add(new LinearMove(from, Height));
            }
            program.Codes.Add(new LinearMove(0, Height));
            program.Codes.Add(new LinearMove(0, 0));
        }
        else
        {
            program.Codes.Add(new RapidMove(0, 0));
            foreach (var (from, to) in Notches)
            {
                program.Codes.Add(new LinearMove(from, 0));
                program.Codes.Add(new LinearMove(from, depth));
                program.Codes.Add(new LinearMove(to, depth));
                program.Codes.Add(new LinearMove(to, 0));
            }
            program.Codes.Add(new LinearMove(Width, 0));
            program.Codes.Add(new LinearMove(Width, Height));
            program.Codes.Add(new LinearMove(0, Height));
            program.Codes.Add(new LinearMove(0, 0));
        }
        return new Drawing(top ? "NOTCHED TOP" : "NOTCHED BOTTOM", program);
    }

    /// <summary>Two notched parts joined along their notched edges, notches facing.</summary>
    internal static Plate Pair(double depth = 0.05, double x = 2, double y = 2)
    {
        var plate = new Plate(48, 120) { PartSpacing = 0.25 };
        var bottom = new Part(Notched(top: true, depth), new Vector(x, y));
        var top = new Part(Notched(top: false, depth), new Vector(x, y + Height + Kerf));
        plate.Parts.Add(bottom);
        plate.Parts.Add(top);
        plate.JoinCommonLine([bottom, top], Kerf);
        return plate;
    }

    private static IReadOnlyList<CommonLinePocket> Pockets(Plate plate) =>
        CommonLinePockets.Find(CommonLineCutting.Order(plate.CommonLines[0], CommonLineGeometry.Check(plate.CommonLines[0])),
            CuttingPlanService.OwnedClean, plate.Parts.ToList());

    private static bool IsCut(ExecutionMotion m) => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display;

    [Fact]
    public void Find_EachPairOfFacingNotchesIsOnePocketOfTheFirstMember()
    {
        var plate = Pair();

        var pockets = Pockets(plate);

        Assert.Equal(2, pockets.Count);
        Assert.All(pockets, pocket => Assert.Same(plate.Parts[0], pocket.Owner));
        Assert.All(pockets, pocket => Assert.Same(plate.Parts[1], pocket.Partner));
        foreach (var (pocket, (from, to)) in pockets.OrderBy(p => p.Start.X).Zip(Notches))
        {
            var points = pocket.Contour.Select(m => m.EndPoint).Append(pocket.Start).ToArray();
            Assert.Equal(2 + from, points.Min(p => p.X), 9);
            Assert.Equal(2 + to, points.Max(p => p.X), 9);
            Assert.Equal(2 + Height - 0.05, points.Min(p => p.Y), 9);
            Assert.Equal(2 + Height + Kerf + 0.05, points.Max(p => p.Y), 9);
            Assert.Equal(0, pocket.Contour[^1].EndPoint.DistanceTo(pocket.Start), 9);
            // Each member gives up its notch: wall, floor and wall.
            Assert.Equal(2, pocket.Edges.Count);
        }
    }

    [Fact]
    public void Find_NothingWhereAnotherPartSitsInThePocket()
    {
        var plate = Pair(depth: 1);
        var inside = new Part(new Drawing("CHIP", Square(0.5)), new Vector(2 + 2.5, 2 + Height - 0.75));
        plate.Parts.Add(inside);

        var pockets = Pockets(plate);

        Assert.Single(pockets);
        Assert.Equal(2 + 6.5, pockets[0].Contour.Select(m => m.EndPoint).Min(p => p.X), 9);
    }

    [Fact]
    public void Plan_CutsTheCommonLinesFirst_ThenEachPocketFromItsMiddle_ThenTheOutside()
    {
        var plate = Pair();

        var result = CommonLinePlanningTests.Plan(plate);

        Assert.True(result.Status == CuttingPlanStatus.Ready, CommonLinePlanningTests.Describe(result));
        Assert.True(result.IndependentlyReplayed);
        Assert.Same(plate.Parts[0], result.ProposedOrder[0].SourcePart);
        var motions = CommonLinePlanningTests.Motions(result.ProposedOrder[0]).ToList();
        var centerline = 2 + Height + Kerf / 2;
        // Three common lines, each pierced on the centerline before it and cut along the part's edge.
        var leads = motions.Select((m, i) => (m, i)).Where(p => p.m.Layer == LayerType.Leadin).ToList();
        for (var k = 0; k < 3; k++)
        {
            Assert.Equal(centerline, leads[k].m.Start!.Value.Y, 9);
            Assert.Equal(2 + Height, motions[leads[k].i + 1].End.Y, 9);
            Assert.Equal(2 + Height, motions[leads[k].i + 1].Curve.Start.Y, 9);
        }
        // Then the two pockets, each pierced inside its middle third and closed where it began.
        foreach (var (lead, (from, to)) in leads.Skip(3).Take(2).OrderBy(l => l.m.End.X).Zip(Notches))
        {
            var pierce = lead.m.Start!.Value;
            Assert.InRange(pierce.Y, centerline - 0.02, centerline + 0.02);
            Assert.InRange(pierce.X, 2 + from, 2 + to);
            var cuts = motions.Skip(lead.i + 1).TakeWhile(IsCut).ToList();
            Assert.Equal(0, cuts[^1].End.DistanceTo(lead.m.End), 9);
            Assert.Equal(1.5 * 2 + (0.1 + Kerf) * 2, cuts.Sum(c => c.Length), 9);
        }
        // Last, the outside's remainder: never along a notch or the shared edge again.
        Assert.Equal(6, leads.Count);
        var outside = motions.Skip(leads[5].i + 1).Where(IsCut).ToList();
        Assert.DoesNotContain(outside, m => m.Curve.Start.Y > 2 + Height - 0.1 && m.End.Y > 2 + Height - 0.1);
        // The partner cuts only its outside: nothing along its notches or its shared edge.
        var partner = CommonLinePlanningTests.Motions(result.ProposedOrder[1]).Where(IsCut).ToList();
        Assert.DoesNotContain(partner, m => m.Curve.Start.Y < 2 + Height + Kerf + 0.1 && m.End.Y < 2 + Height + Kerf + 0.1);
    }

    [Fact]
    public void Applied_PassesPrePostReview()
    {
        var nest = new Nest("POCKETS");
        var plate = Pair();
        plate.CuttingParameters = CommonLinePlanningTests.Parameters();
        nest.Plates.Add(plate);
        var result = CommonLinePlanningTests.Plan(plate);
        Assert.True(result.Status == CuttingPlanStatus.Ready, CommonLinePlanningTests.Describe(result));
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);

        var findings = PostVerificationAnalyzer.Analyze(nest).Findings;

        Assert.DoesNotContain(findings, f => f.Kind is PostVerificationKind.CommonLine or PostVerificationKind.Incomplete
            or PostVerificationKind.RapidCrossing or PostVerificationKind.MissingLeadIn or PostVerificationKind.PartSpacing);
        Assert.True(CommonLineCuts.IsSinglePass(plate.Parts[0].Program));
        Assert.True(CommonLineCuts.IsSinglePass(plate.Parts[1].Program));
    }

    [Fact]
    public void Capture_MakesEachPocketAHoleOfTheFirstMember()
    {
        var plate = Pair();

        var snapshot = CuttingPlanService.Capture(CuttingPlanRequest.ForPlate(plate, Vector.Zero, 20000, CommonLinePlanningTests.Parameters()));

        var prepared = snapshot.Placements.Single(p => ReferenceEquals(p.SourcePart, plate.Parts[0])).Prepared;
        Assert.True(prepared.IsPocket(prepared.PerimeterOrdinal - 1));
        Assert.True(prepared.IsPocket(prepared.PerimeterOrdinal - 2));
        Assert.False(prepared.IsPocket(prepared.PerimeterOrdinal - 3));
    }

    [Fact]
    public void PocketThatCannotBePiercedInItsMiddle_IsLeftToTheOutsides()
    {
        // A pierce zone taller than the pocket leaves no middle to pierce, so capture drops the
        // pockets and plans the pair as without them. That zone also refuses the remainders' pierces
        // in the kerf, so the plate fails, but on the remainder, as it did before pockets.
        var plate = Pair();
        var parameters = CommonLinePlanningTests.Parameters();
        parameters.PierceDiameter = 0.5;

        var result = CommonLinePlanningTests.Plan(plate, parameters);

        var message = CommonLinePlanningTests.Describe(result);
        Assert.Equal(CuttingPlanStatus.UnsupportedGeometry, result.Status);
        Assert.Contains("common-line remainder", message);
        Assert.DoesNotContain("pocket", message, StringComparison.OrdinalIgnoreCase);
    }

    private static Program Square(double size)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(size, 0));
        program.Codes.Add(new LinearMove(size, size));
        program.Codes.Add(new LinearMove(0, size));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }
}
