using System.Linq;
using ACadSharp;
using CSMath;
using OpenNest.Bending;
using OpenNest.IO.Bending;
using AcadLine = ACadSharp.Entities.Line;
using AcadLineType = ACadSharp.Tables.LineType;
using MText = ACadSharp.Entities.MText;

namespace OpenNest.Tests.Bending;

/// <summary>
/// A notch cut through the middle of a bend splits its line in two, and SolidWorks centers the
/// bend's one note on the whole bend, in the notch's gap and away from both pieces. Both pieces
/// must still get that note's direction, angle and radius.
/// </summary>
public class SolidWorksBendDetectorSplitGapTests
{
    private const double BendY = 10.0;

    [Fact]
    public void DetectBends_NoteInTheGapOfASplitBend_AppliesToEveryPiece()
    {
        var document = new CadDocument();
        var center = CenterLineType(document);
        AddBendLine(document, center, -20, -6);
        AddBendLine(document, center, 6, 20);
        var note = AddNote(document, "UP 90%%d R 0.125", 0, BendY + 0.1);

        var bends = new SolidWorksBendDetector().DetectBends(document);

        Assert.Equal(2, bends.Count);
        Assert.All(
            bends,
            b =>
            {
                Assert.Equal(BendDirection.Up, b.Direction);
                Assert.Equal(90.0, b.Angle);
                Assert.Equal(0.125, b.Radius);
                Assert.Equal(note.Handle, b.SourceNoteHandle);
            }
        );
    }

    [Fact]
    public void DetectBends_NoteInTheGap_DoesNotTakeANoteClaimedByAnotherBend()
    {
        var document = new CadDocument();
        var center = CenterLineType(document);
        AddBendLine(document, center, -20, -6);
        AddBendLine(document, center, 6, 20);

        // A short crossing bend whose own note sits on it, inside the split bend's gap.
        var crossing = AddBendLine(document, center, 0, 0, BendY - 2, BendY + 2);
        var crossingNote = AddNote(document, "DOWN 45%%d R 0.25", 0.05, BendY);

        var bends = new SolidWorksBendDetector().DetectBends(document);

        var cross = Assert.Single(bends, b => b.StartPoint.X == 0 && b.EndPoint.X == 0);
        Assert.Equal(crossingNote.Handle, cross.SourceNoteHandle);
        Assert.All(
            bends.Where(b => b != cross),
            b =>
            {
                Assert.Null(b.NoteText);
                Assert.Equal(BendDirection.Unknown, b.Direction);
            }
        );
        Assert.NotNull(crossing);
    }

    [Theory]
    [InlineData(0, BendY + 3)] // well off the bend line
    [InlineData(26, BendY + 0.1)] // on the line but past the bend's end
    public void DetectBends_NoteOffTheSplitBendsSpan_IsNotApplied(double x, double y)
    {
        var document = new CadDocument();
        var center = CenterLineType(document);
        AddBendLine(document, center, -20, -6);
        AddBendLine(document, center, 6, 20);
        AddNote(document, "UP 90%%d R 0.125", x, y);

        var bends = new SolidWorksBendDetector().DetectBends(document);

        Assert.Equal(2, bends.Count);
        Assert.All(bends, b => Assert.Equal(BendDirection.Unknown, b.Direction));
    }

    [Fact]
    public void DetectBends_SplitBendOverTheRadiusLimit_DropsEveryPiece()
    {
        var document = new CadDocument();
        var center = CenterLineType(document);
        AddBendLine(document, center, -20, -6);
        AddBendLine(document, center, 6, 20);
        AddNote(document, "UP 90%%d R 6", -13, BendY + 0.1);

        var bends = new SolidWorksBendDetector { MaxBendRadius = 4.0 }.DetectBends(document);

        Assert.Empty(bends);
    }

    private static AcadLineType CenterLineType(CadDocument document)
    {
        var center = new AcadLineType("CENTERX2");
        document.LineTypes.Add(center);
        return center;
    }

    private static AcadLine AddBendLine(CadDocument document, AcadLineType center, double x1, double x2) =>
        AddBendLine(document, center, x1, x2, BendY, BendY);

    private static AcadLine AddBendLine(
        CadDocument document,
        AcadLineType center,
        double x1,
        double x2,
        double y1,
        double y2
    )
    {
        var line = new AcadLine(new XYZ(x1, y1, 0), new XYZ(x2, y2, 0))
        {
            Layer = document.Layers["0"],
            LineType = center,
        };
        document.Entities.Add(line);
        return line;
    }

    private static MText AddNote(CadDocument document, string text, double x, double y)
    {
        var note = new MText
        {
            Value = text,
            InsertPoint = new XYZ(x, y, 0),
            Height = 0.125,
        };
        document.Entities.Add(note);
        Assert.NotEqual(0UL, note.Handle);
        return note;
    }
}
