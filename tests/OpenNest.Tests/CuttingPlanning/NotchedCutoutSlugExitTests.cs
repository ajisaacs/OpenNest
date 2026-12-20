using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

// A cutout's lead-out ends in its slug, and the rapid out is made head up only when it leaves the
// cutout once. Here the cutout has a notch up from its top edge: entered at its top-left corner,
// its rapid out to the hole above the notch leaves through the top edge, then passes back in and
// out of the notch. That rapid stays head down, so the checks refuse it and planning looks for
// another route, rather than raising the head over the cutout just cut.
public class NotchedCutoutSlugExitTests
{
    private static readonly Vector HoleBelow = new(3.25, 2.25);
    private static readonly Vector HoleAbove = new(3.5, 10.5);
    private const double HoleRadius = 0.15;

    private static Program NotchedCutoutBetweenHoles()
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(0, 0);
        program.LineTo(7, 0);
        program.LineTo(7, 12);
        program.LineTo(0, 12);
        program.LineTo(0, 0);

        // 2.5 x 6.5 cutout with 0.125 corners and a 1 x 0.5 notch up from its top edge.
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

    private static ContourChoice EntryAt(PreparedContours prepared, Vector point)
    {
        var (contour, entity, native) = Assert.Single(prepared.ContoursNear(point, 1e-6));
        return prepared.Entry(contour, entity, native);
    }

    [Fact]
    public void ASlugExitThatPassesBackOverItsNotchStaysHeadDown()
    {
        var lead = new LineLeadIn { Length = 0.15, ApproachAngle = 90 };
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = lead,
            InternalLeadIn = lead,
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadOut = new LineLeadOut { Length = 0.125, ApproachAngle = 90 },
            PierceClearance = 0,
        };
        var prepared = PreparedContours.Capture(NotchedCutoutBetweenHoles(), parameters);
        var below = EntryAt(prepared, new Vector(HoleBelow.X - HoleRadius, HoleBelow.Y));
        var cutout = EntryAt(prepared, new Vector(2.125, 9.5));
        var above = EntryAt(prepared, new Vector(HoleAbove.X - HoleRadius, HoleAbove.Y));
        var perimeter = EntryAt(prepared, new Vector(0, 6));

        var program = prepared.Emit([below, cutout, above, perimeter]);
        var rapids = ExecutionMotionReader.Read(program, Vector.Zero, new Vector(-2, -2), default)
            .Motions.Where(m => m.Rapid).ToArray();

        // Out of the round hole's slug into the cutout: a hole is convex, so it leaves once.
        var intoCutout = Assert.Single(rapids, m => m.End.Y > 9.2 && m.End.Y < 9.5 && m.End.X < 2.2);
        Assert.True(intoCutout.HeadRaised);
        // Out of the cutout's slug to the hole above: it crosses the notch again, so it is not raised.
        var outOfCutout = Assert.Single(rapids, m => m.End.DistanceTo(HoleAbove) < HoleRadius);
        Assert.False(outOfCutout.HeadRaised);
        var findings = new ReleasedContourState().Check(
            ExecutionMotionReader.Read(program, Vector.Zero, new Vector(-2, -2), default), new Vector(-2, -2), 1);
        Assert.Contains(findings, f => f.Kind == PostVerificationKind.RapidCrossing
            && f.RapidEnd == outOfCutout.End);
    }

    // Planning avoids such an exit by other routes, one of them a cutout pierced by erosion, which
    // has no lead-out. An arc lead-in has no length setting, so its erosion goes as deep as its
    // pierce lies from the wall; it never pierces on the cut itself.
    [Fact]
    public void AnArcLeadInErodesItsCutoutAsDeepAsItsPierce()
    {
        var program = new Program(Mode.Absolute);
        program.MoveTo(0, 0);
        program.LineTo(7, 0);
        program.LineTo(7, 12);
        program.LineTo(0, 12);
        program.LineTo(0, 0);
        program.MoveTo(2, 2);
        program.LineTo(4.5, 2);
        program.LineTo(4.5, 9);
        program.LineTo(2, 9);
        program.LineTo(2, 2);
        var arc = new ArcLeadIn { Radius = 0.25, SweepAngle = 90 };
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = arc,
            InternalLeadIn = arc,
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadOut = new LineLeadOut { Length = 0.125, ApproachAngle = 90 },
            PierceClearance = 0,
        };
        var prepared = PreparedContours.Capture(program, parameters);
        var cutout = EntryAt(prepared, new Vector(2, 5)).ContourOrdinal;

        var eroded = prepared.ErodedPierceEntries(cutout, prepared.Entries(cutout, new Vector(-2, -2)), 4);

        Assert.NotEmpty(eroded);
        foreach (var pierce in eroded.Select(c => c.Pierce!.Value))
        {
            var wall = new[] { pierce.X - 2, 4.5 - pierce.X, pierce.Y - 2, 9 - pierce.Y }.Min();
            Assert.True(wall >= 0.25 - 1e-3, $"Pierce {pierce} is {wall} from the cutout's wall.");
        }
    }
}
