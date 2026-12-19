using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC.Reading;

public class PostedProgramEstimatesTests
{
    [Fact]
    public void Rows_SameLayoutInInchesAndMillimeters_EstimateTheSameTime()
    {
        var inches = Program(Units.Inches, 1);
        var millimeters = Program(Units.Millimeters, 25.4);

        var rows = PostedProgramEstimates.Rows(inches, millimeters, CutParameters.Default);

        var total = rows[0];
        Assert.Contains("in/min", total.Label);
        Assert.NotEqual("n/a", total.A);
        Assert.Equal(total.A, total.B);
    }

    // One 10 in square part with a straight lead-in, in the given units.
    private static PostedProgram Program(Units units, double scale)
    {
        var program = new PostedProgram { Units = units, SourceName = units.ToString() };
        var sheet = new PostedSheet { Length = 96 * scale, Width = 48 * scale };
        program.Sheets.Add(sheet);
        var part = new PostedPart { Name = "SYN-SQUARE", Number = 1 };
        sheet.Parts.Add(part);

        Vector At(double x, double y) => new(x * scale, y * scale);
        var cut = new PostedCut { Pierce = At(0.5, 1), Compensation = PostedCompensation.Left, Condition = "L4" };
        cut.Moves.Add(new LinearMove(At(1, 1)) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { At(1, 11), At(11, 11), At(11, 1), At(1, 1) })
            cut.Moves.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        part.Cuts.Add(cut);
        return program;
    }
}
