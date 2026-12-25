using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests.Diagnostics;

/// <summary>Leads of unlocked parts against every part on the plate, as posting checks them.</summary>
public class PlacedLeadReviewTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeadIntoThePartBeside_WarnsOnce(bool leadOut)
    {
        var report = Analyze(Square(0, 0, 4, new Vector(leadOut ? 4.5 : 6, 2), leadOut ? new Vector(6, 2) : null),
            Square(5, 0, 4));

        var finding = Assert.Single(Find(report, PostVerificationKind.LeadContact));
        Assert.Equal(1, finding.PartNumber);
        Assert.Equal(2, finding.OtherPartNumber);
        Assert.StartsWith(leadOut ? "Lead-out" : "Lead-in", finding.Message);
        Assert.NotNull(finding.Location);
        Assert.False(report.CanPost(false));
        Assert.Contains("Leads into parts: 1 warning(s)", report.ToDisplayText());
    }

    [Fact]
    public void LeadStartingInItsOwnPart_Warns()
    {
        var finding = Assert.Single(Find(Analyze(Square(0, 0, 4, new Vector(2, 2))), PostVerificationKind.LeadContact));

        Assert.Equal(1, finding.PartNumber);
        Assert.Null(finding.OtherPartNumber);
        Assert.Contains("its own part", finding.Message);
    }

    [Fact]
    public void LeadIntoAnotherInsertOfTheSameCutout_Warns()
    {
        var report = Analyze(Square(5, 9, 2, new Vector(9, 10)), Square(8, 9, 2), Frame());

        var finding = Assert.Single(Find(report, PostVerificationKind.LeadContact));
        Assert.Equal((1, 2), (finding.PartNumber, finding.OtherPartNumber));
        Assert.Empty(Find(report, PostVerificationKind.NestedLead));
    }

    [Fact]
    public void LeadTheNestedPartCheckReports_IsNotReportedTwice()
    {
        // The insert's lead starts in the frame around its cutout.
        var report = Analyze(Square(9, 9, 2, new Vector(17, 10)), Frame());

        Assert.Single(Find(report, PostVerificationKind.NestedLead));
        Assert.Empty(Find(report, PostVerificationKind.LeadContact));
    }

    [Fact]
    public void LockedLead_IsReportedOnlyAsAFixedLead()
    {
        var part = Square(0, 0, 4, new Vector(6, 2));
        part.LeadInsLocked = true;

        var report = Analyze(part, Square(5, 0, 4));

        Assert.Single(Find(report, PostVerificationKind.FixedLead));
        Assert.Empty(Find(report, PostVerificationKind.LeadContact));
    }

    [Fact]
    public void LeadIntoADisplayOnlyPart_Warns_AndItsOwnLeadsAreNotChecked()
    {
        var shown = Square(5, 0, 4, new Vector(3, 2));
        shown.DisplayOnly = true;

        var finding = Assert.Single(Find(Analyze(Square(0, 0, 4, new Vector(6, 2)), shown), PostVerificationKind.LeadContact));

        Assert.Equal((1, 2), (finding.PartNumber, finding.OtherPartNumber));
    }

    [Fact]
    public void LeadsThatStayInScrap_AreClear()
    {
        var report = Analyze(Square(0, 0, 4, new Vector(4.5, 2), new Vector(4.5, 2.5)), Square(5, 0, 4), Square(0, 5, 4));

        Assert.Empty(Find(report, PostVerificationKind.LeadContact));
        Assert.Empty(Find(report, PostVerificationKind.Incomplete));
    }

    [Theory]
    [InlineData(4.6, false)]
    [InlineData(6, true)]
    public void LeadOfAProgramOffItsDrawing_WarnsOnlyWhenItMeetsAPart(double leadStart, bool warns)
    {
        // Cut 0.1 outside the drawing, as a program with the kerf already added.
        var part = Square(0, 0, 4);
        var placed = new Program();
        placed.MoveTo(leadStart, 2);
        placed.Codes.Add(new LinearMove(4.1, 2) { Layer = LayerType.Leadin });
        foreach (var (x, y) in new[] { (4.1, -0.1), (-0.1, -0.1), (-0.1, 4.1), (4.1, 4.1), (4.1, 2.0) })
            placed.LineTo(x, y);
        Assert.True(part.RestoreLeadInProgram(placed, false));

        var findings = Find(Analyze(part, Square(5, 0, 4)), PostVerificationKind.LeadContact);

        Assert.Equal(warns ? 1 : 0, findings.Length);
        Assert.All(findings, f => Assert.Equal(2, f.OtherPartNumber));
    }

    [Fact]
    public void LeadNearAPartThatCannotBeRead_IsIncompleteNotClear()
    {
        // The neighbor's outline crosses itself.
        var bow = new Program();
        bow.MoveTo(0, 0);
        bow.LineTo(4, 4);
        bow.LineTo(4, 0);
        bow.LineTo(0, 4);
        bow.LineTo(0, 0);

        var report = Analyze(Square(0, 0, 4, new Vector(6, 2)), new Part(new Drawing("bow", bow), new Vector(5, 0)));

        Assert.Contains(Find(report, PostVerificationKind.Incomplete), f => f.PartNumber == 2);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlannedPlate_IsClear_UntilAPartMovesOntoALead(bool tabbed)
    {
        var parameters = ExplicitContourTests.Parameters();
        parameters.TabsEnabled = tabbed;
        parameters.TabConfig = new NormalTab { Size = 0.1 };
        var plate = new Plate(new Size(20, 30));
        for (var i = 0; i < 3; i++)
            plate.Parts.Add(new Part(new Drawing("square" + i, CleanSquare(4)), new Vector(3 + 7 * i, 3)));
        var proposal = CuttingPlanBatch.Capture([plate], parameters, false).Plan();
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply(acceptWarnings: false).Status);
        var nest = new Nest();
        nest.Plates.Add(plate);
        Assert.Empty(Find(PostVerificationAnalyzer.Analyze(nest), PostVerificationKind.LeadContact));

        // Lay a new part over the middle of the first planned lead-in, clear of the part itself.
        var led = plate.Parts[0];
        var motion = ExecutionMotionReader.Read(led.Program, led.Location, null, default)
            .Motions.First(m => !m.Rapid && m.Layer == LayerType.Leadin);
        plate.Parts.Add(new Part(new Drawing("late", CleanSquare(0.04)), motion.Curve.Midpoint - new Vector(0.02, 0.02)));

        Assert.Contains(Find(PostVerificationAnalyzer.Analyze(nest), PostVerificationKind.LeadContact),
            f => f.PartNumber == plate.Parts.IndexOf(led) + 1 && f.OtherPartNumber == plate.Parts.Count);
    }

    private static PostVerificationFinding[] Find(PostVerificationReport report, PostVerificationKind kind) =>
        report.Findings.Where(f => f.Kind == kind).ToArray();

    private static PostVerificationReport Analyze(params Part[] parts)
    {
        var nest = new Nest();
        var plate = nest.CreatePlate();
        plate.Size = new Size(60, 60);
        plate.EdgeSpacing = new Spacing();
        foreach (var part in parts)
        {
            part.Offset(5, 5);
            plate.Parts.Add(part);
        }
        plate.PartSpacing = 0;
        return PostVerificationAnalyzer.Analyze(nest);
    }

    private static Program CleanSquare(double size)
    {
        var clean = new Program();
        clean.MoveTo(size, size / 2);
        Outline(clean, size);
        return clean;
    }

    private static void Outline(Program program, double size)
    {
        program.LineTo(size, 0);
        program.LineTo(0, 0);
        program.LineTo(0, size);
        program.LineTo(size, size);
        program.LineTo(size, size / 2);
    }

    // A square cut from its right-edge midpoint; lead points are in the same frame as x and y.
    private static Part Square(double x, double y, double size, Vector? leadIn = null, Vector? leadOut = null)
    {
        var part = new Part(new Drawing("square", CleanSquare(size)), new Vector(x, y));
        var start = (leadIn ?? new Vector(x + size + 0.25, y + size / 2)) - part.Location;
        var placed = new Program();
        placed.MoveTo(start.X, start.Y);
        placed.Codes.Add(new LinearMove(size, size / 2) { Layer = LayerType.Leadin });
        Outline(placed, size);
        if (leadOut is { } end)
            placed.Codes.Add(new LinearMove(end - part.Location) { Layer = LayerType.Leadout });
        Assert.True(part.RestoreLeadInProgram(placed, false));
        return part;
    }

    // A 20 x 20 frame with a 12 x 12 cutout from (4, 4), led from the cutout's lower right corner.
    private static Part Frame()
    {
        var clean = new Program();
        clean.MoveTo(16, 5);
        Cutout(clean);
        clean.MoveTo(20, 10);
        Outline(clean, 20);
        var part = new Part(new Drawing("frame", clean));
        var placed = new Program();
        placed.MoveTo(15.5, 5);
        placed.Codes.Add(new LinearMove(16, 5) { Layer = LayerType.Leadin });
        Cutout(placed);
        placed.MoveTo(20.5, 10);
        placed.Codes.Add(new LinearMove(20, 10) { Layer = LayerType.Leadin });
        Outline(placed, 20);
        Assert.True(part.RestoreLeadInProgram(placed, false));
        return part;

        static void Cutout(Program program)
        {
            program.LineTo(16, 16);
            program.LineTo(4, 16);
            program.LineTo(4, 4);
            program.LineTo(16, 4);
            program.LineTo(16, 5);
        }
    }
}
