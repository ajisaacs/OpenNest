using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Converters;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingPlanning;

/// <summary>
/// A drawing of several separate pieces: only the largest would get outside leads, and the others
/// would be pierced in their own material, so nothing may choose leads for it.
/// </summary>
public class SeparatePiecesTests
{
    private static void Square(Program program, double x, double y, double size)
    {
        program.MoveTo(x, y);
        program.LineTo(x, y + size);
        program.LineTo(x + size, y + size);
        program.LineTo(x + size, y);
        program.LineTo(x, y);
    }

    private static Program Squares(params (double X, double Y, double Size)[] squares)
    {
        var program = new Program();
        foreach (var (x, y, size) in squares)
            Square(program, x, y, size);
        return program;
    }

    // Two holes in an outline whose last edge stops short of its start.
    private static Program OutlineWithAGap()
    {
        var program = Squares((3, 3, 2), (10, 10, 2));
        program.MoveTo(1, 1);
        program.LineTo(1, 17);
        program.LineTo(17, 17);
        program.LineTo(17, 1);
        program.LineTo(2, 1);
        return program;
    }

    private static Program Layout(string name) => name switch
    {
        "apart" => Squares((1, 1, 8), (12, 1, 5)),
        "apartWithHoles" => Squares((3, 3, 2), (1, 1, 8), (13, 2, 1), (12, 1, 5)),
        "islandInAHole" => Squares((6, 6, 5), (3, 3, 12), (1, 1, 16)),
        "outlineWithAGap" => OutlineWithAGap(),
        "oneWithHoles" => Squares((3, 3, 2), (6, 6, 2), (1, 1, 16)),
        "holeOverTheEdge" => Squares((1, 1, 16), (15, 6, 4)),
        _ => throw new ArgumentOutOfRangeException(nameof(name)),
    };

    private static Plate PlateWith(Program program)
    {
        var plate = new Plate(new Size(20, 30));
        plate.Parts.Add(new Part(new Drawing("pieces", program), new Vector(1, 1)));
        return plate;
    }

    [Theory]
    [InlineData("apart")]
    [InlineData("apartWithHoles")]
    public void PlanCutting_RefusesSeparatePiecesAndNamesTheRemedy(string layout)
    {
        var proposal = CuttingPlanBatch.Capture([PlateWith(Layout(layout))], ExplicitContourTests.Parameters(), false).Plan();

        Assert.False(proposal.CanApply);
        Assert.False(proposal.CanApplyWithWarnings);
        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(PlateWith(Layout(layout)),
            confirmedParameters: ExplicitContourTests.Parameters()));
        Assert.Contains(result.Findings, f => f.Message.Contains("click Separate"));
    }

    [Fact]
    public void PlanCutting_StillPlansOnePieceWithHoles()
    {
        var proposal = CuttingPlanBatch.Capture([PlateWith(Layout("oneWithHoles"))], ExplicitContourTests.Parameters(), false).Plan();

        Assert.True(proposal.CanApply);
    }

    [Theory]
    [InlineData("holeOverTheEdge")]
    [InlineData("islandInAHole")] // a cut-through letter O
    public void PlanCutting_StillOffersAnUnverifiedPlan(string layout)
    {
        var proposal = CuttingPlanBatch.Capture([PlateWith(Layout(layout))], ExplicitContourTests.Parameters(), false).Plan();

        Assert.True(proposal.CanApplyWithWarnings);
    }

    [Theory]
    [InlineData("apart")]
    [InlineData("apartWithHoles")]
    public void ManualLeadIns_RefuseSeparatePiecesAndLeaveThePartAlone(string layout)
    {
        var part = new Part(new Drawing("pieces", Layout(layout)), Vector.Zero);
        var before = ExplicitContourTests.Fingerprint(part.Program);
        var edge = ConvertProgram.ToGeometry(part.Program).First(e => e.Layer == SpecialLayers.Cut);

        var refusal = Assert.Throws<InvalidOperationException>(() => part.ApplySingleLeadIn(
            ExplicitContourTests.Parameters(), new Vector(1, 3), edge, ContourType.External));
        Assert.Throws<InvalidOperationException>(() => part.ApplyLeadIns(ExplicitContourTests.Parameters(), Vector.Zero));

        Assert.Contains("click Separate", refusal.Message);
        Assert.False(part.HasManualLeadIns);
        Assert.Equal(before, ExplicitContourTests.Fingerprint(part.Program));
    }

    [Theory]
    [InlineData("oneWithHoles")]
    [InlineData("holeOverTheEdge")]
    [InlineData("islandInAHole")]
    [InlineData("outlineWithAGap")]
    public void ManualLeadIns_StillLeadOnePiece(string layout)
    {
        var part = new Part(new Drawing("piece", Layout(layout)), Vector.Zero);

        part.ApplyLeadIns(ExplicitContourTests.Parameters(), Vector.Zero);

        Assert.True(part.HasManualLeadIns);
    }
}
