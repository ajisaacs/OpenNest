using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests;

public class OutlineGapsTests
{
    // Just past what twelve or fewer rounded moves can add up to, so planning refuses it.
    private const double SmallGap = 0.00005;

    [Theory]
    [InlineData(Mode.Incremental)]
    [InlineData(Mode.Absolute)]
    public void Fix_ClosesASmallGap_SoThePlateCanBePlanned(Mode mode)
    {
        var (drawing, plate) = Placed(Square(SmallGap, mode));
        Assert.False(Plan(plate).CanApplyWithWarnings);
        var gap = Assert.Single(OutlineGaps.Find(drawing, Units.Inches));
        Assert.True(gap.CanFix, gap.Refusal);
        Assert.Equal(SmallGap, gap.Size, 9);
        var part = plate.Parts[0];
        var pose = (part.Location, part.Rotation);

        var report = OutlineGaps.Fix(drawing, [plate], Units.Inches);

        Assert.Equal((1, 0), (report.UpdatedParts, report.KeptParts));
        Assert.Empty(OutlineGaps.Find(drawing, Units.Inches));
        Assert.Equal(pose, (part.Location, part.Rotation));
        Assert.True(ProgramContent.Equal(drawing.Program, part.Program));
        var proposal = Plan(plate);
        Assert.True(proposal.CanApply, string.Join(Environment.NewLine, proposal.Describe("in")));
    }

    [Theory]
    [InlineData(Mode.Incremental)]
    [InlineData(Mode.Absolute)]
    public void Fix_MovesOnlyTheEndOfTheOpenContour(Mode mode)
    {
        var drawing = new Drawing("1001 A01 PT01", SquareWithOpenHole(SmallGap, mode));
        var original = drawing.Program;
        var before = Ends(original);

        OutlineGaps.Fix(drawing, [], Units.Inches);

        var after = Ends(drawing.Program);
        Assert.NotSame(original, drawing.Program);
        Assert.Equal(before.Length, after.Length);
        for (var i = 0; i < before.Length; i++)
            Assert.Equal(i == 4 ? SmallGap : 0, before[i].DistanceTo(after[i]), 10);
        Assert.Equal(mode, drawing.Program.Mode);
    }

    [Theory]
    [InlineData(Mode.Incremental)]
    [InlineData(Mode.Absolute)]
    public void Fix_KeepsALastArcOnACircle(Mode mode)
    {
        var program = new Program();
        program.MoveTo(14, 3);
        program.LineTo(20, 3);
        program.LineTo(20, 7);
        program.LineTo(14, 7);
        program.ArcTo(new Vector(14 + SmallGap, 3), new Vector(14, 5), RotationType.CCW);
        program.Mode = mode;
        var drawing = new Drawing("1001 A01 PT02", program);

        OutlineGaps.Fix(drawing, [], Units.Inches);

        var material = LeadMaterialSnapshot.Capture(drawing.Program, Vector.Zero);
        Assert.True(material.IsComplete, material.Reason);
        var arc = Assert.IsType<ArcMove>(drawing.Program.Codes[^1]);
        var start = mode == Mode.Incremental ? Vector.Zero : new Vector(14, 7);
        Assert.Equal(arc.CenterPoint.DistanceTo(start), arc.CenterPoint.DistanceTo(arc.EndPoint), 10);
    }

    [Theory]
    [InlineData(-SmallGap, true)] // Falls short of a full circle.
    [InlineData(SmallGap, false)] // A speck of an arc, not a circle.
    public void ASingleArc_IsClosedOnlyWhenItIsNearlyAFullCircle(double y, bool fixable)
    {
        var program = new Program();
        program.MoveTo(5, 5);
        program.ArcTo(new Vector(5, 5 + y), new Vector(4, 5), RotationType.CCW);
        var drawing = new Drawing("1001 A01 PT03", program);

        Assert.Equal(fixable, Assert.Single(OutlineGaps.Find(drawing, Units.Inches)).CanFix);

        OutlineGaps.Fix(drawing, [], Units.Inches);
        Assert.Equal(fixable ? 0 : 1, OutlineGaps.Find(drawing, Units.Inches).Count);
    }

    [Theory]
    [InlineData(0.0009, Units.Inches, true)]
    [InlineData(0.002, Units.Inches, false)]
    [InlineData(0.002, Units.Millimeters, true)]
    [InlineData(0.03, Units.Millimeters, false)]
    public void AGapPastTheLimit_IsReportedButNeverClosed(double size, Units units, bool fixable)
    {
        var drawing = new Drawing("1001 A01 PT04", Square(size));
        var before = drawing.Program;

        Assert.Equal(fixable, Assert.Single(OutlineGaps.Find(drawing, units)).CanFix);
        OutlineGaps.Fix(drawing, [], units);

        Assert.Equal(fixable, !ReferenceEquals(before, drawing.Program));
    }

    [Fact]
    public void WhatPlanningClosesItself_IsNoGap()
    {
        Assert.Empty(OutlineGaps.Find(new Drawing("closed", Square(0)), Units.Inches));
        Assert.Empty(OutlineGaps.Find(new Drawing("tolerance", Square(0.0000009, Mode.Absolute)), Units.Inches));
        // Four rounded incremental moves can add up to 2.8e-6.
        Assert.Empty(OutlineGaps.Find(new Drawing("drift", Square(0.000002)), Units.Inches));
    }

    [Fact]
    public void Marks_AreNotOutlines()
    {
        var program = Square(0, Mode.Absolute);
        program.MoveTo(2, 2);
        program.Codes.Add(new LinearMove(4, 2) { Layer = LayerType.Scribe });
        program.MoveTo(2, 4);
        program.Codes.Add(new LinearMove(4, 4) { Layer = LayerType.Break });

        Assert.Empty(OutlineGaps.Find(new Drawing("marked", program), Units.Inches));
    }

    [Fact]
    public void ALastCutTooShortToAdjust_IsLeftForCad()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0.0015, 0);
        program.LineTo(0.0005, 0);

        var gap = Assert.Single(OutlineGaps.Find(new Drawing("short", program), Units.Inches));

        Assert.Contains("too short", gap.Refusal);
    }

    [Fact]
    public void PinnedLeadIns_AreLeftForCad()
    {
        var drawing = new Drawing("pinned", Square(SmallGap));
        drawing.CutPins.Add(new ContourCutPin(new Vector(5, 0), new LineLeadIn { Length = 0.25, ApproachAngle = 90 }, new NoLeadOut()));

        Assert.False(Assert.Single(OutlineGaps.Find(drawing, Units.Inches)).CanFix);
    }

    [Fact]
    public void PartsWithLeadIns_KeepTheirPrograms()
    {
        var (drawing, plate) = Placed(Square(SmallGap));
        var kept = new Part(drawing, new Vector(20, 1)) { HasManualLeadIns = true, LeadInsLocked = true };
        plate.Parts.Add(kept);
        var program = kept.Program;

        var report = OutlineGaps.Fix(drawing, [plate], Units.Inches);

        Assert.Equal((1, 1), (report.UpdatedParts, report.KeptParts));
        Assert.Same(program, kept.Program);
        Assert.True(kept.HasManualLeadIns && kept.LeadInsLocked);
    }

    private static (Drawing Drawing, Plate Plate) Placed(Program program)
    {
        var drawing = new Drawing("1001 A01 PT01", program);
        return (drawing, BestEffortCuttingPlanTests.Plate(new Part(drawing, new Vector(1, 1))));
    }

    private static CuttingPlanProposal Plan(Plate plate) =>
        CuttingPlanBatch.Capture([plate], ExplicitContourTests.Parameters(), false).Plan();

    // A 10 x 10 square whose last cut stops short of its start.
    private static Program Square(double gap, Mode mode = Mode.Incremental)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        AddSquare(program, 0, 10, gap);
        program.Mode = mode;
        return program;
    }

    private static Program SquareWithOpenHole(double gap, Mode mode)
    {
        var program = new Program();
        program.MoveTo(4, 4);
        AddSquare(program, 4, 2, gap);
        program.MoveTo(0, 0);
        AddSquare(program, 0, 10, 0);
        program.Mode = mode;
        return program;
    }

    private static void AddSquare(Program program, double corner, double size, double gap)
    {
        program.LineTo(corner + size, corner);
        program.LineTo(corner + size, corner + size);
        program.LineTo(corner, corner + size);
        program.LineTo(corner, corner + gap);
    }

    private static Vector[] Ends(Program program) =>
        ExecutionMotionReader.ReadSupported(program, Vector.Zero, null).Motions.Select(m => m.End).ToArray();
}
