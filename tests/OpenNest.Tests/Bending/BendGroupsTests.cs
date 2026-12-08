using OpenNest.Bending;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Tests.Reporting;

namespace OpenNest.Tests.Bending;

public class BendGroupsTests
{
    [Fact]
    public void Find_JoinsCollinearLinesWhicheverWayTheyRun()
    {
        // One bend split by a notch, its second line drawn backward.
        var bends = new List<Bend>
        {
            Up(new Vector(0, 5), new Vector(4, 5)),
            Up(new Vector(10, 5), new Vector(6, 5)),
        };

        var group = Assert.Single(BendGroups.Find(bends, null));

        Assert.Equal([0, 1], group.Members);
        Assert.Equal(BendDirection.Up, group.Direction);
        Assert.Equal(10, group.Span, 6);
        Assert.Null(group.BentLength);
    }

    [Fact]
    public void Find_KeepsBendsThatDifferApart()
    {
        var bends = new List<Bend>
        {
            Up(new Vector(0, 5), new Vector(4, 5)),
            // On the same line, but another angle, radius or direction: another hit.
            Up(new Vector(6, 5), new Vector(10, 5), angle: 45),
            Up(new Vector(12, 5), new Vector(14, 5), radius: 0.06),
            new Bend { StartPoint = new Vector(16, 5), EndPoint = new Vector(18, 5), Direction = BendDirection.Down, Angle = 90, Radius = 0.03 },
            // Parallel but off the line, and crossing it.
            Up(new Vector(0, 5.01), new Vector(4, 5.01)),
            Up(new Vector(2, 0), new Vector(2, 10)),
            // Degenerate: left out.
            Up(new Vector(3, 3), new Vector(3, 3)),
        };

        var groups = BendGroups.Find(bends, null);

        Assert.Equal(6, groups.Count);
        Assert.All(groups, group => Assert.Single(group.Members));
        Assert.DoesNotContain(groups, group => group.Members.Contains(6));
    }

    [Fact]
    public void Find_JoinsLinesWithinTheLinearTolerance()
    {
        var close = new List<Bend>
        {
            Up(new Vector(0, 5), new Vector(4, 5)),
            Up(new Vector(6, 5.0005), new Vector(10, 5.0005)),
        };
        var apart = new List<Bend>
        {
            Up(new Vector(0, 5), new Vector(4, 5)),
            Up(new Vector(6, 5.01), new Vector(10, 5.01)),
        };

        Assert.Single(BendGroups.Find(close, null));
        // A hundredth apart: two bends in inches, one in millimeters.
        Assert.Equal(2, BendGroups.Find(apart, null).Count);
        Assert.Single(BendGroups.Find(apart, null, Units.Millimeters));
    }

    [Fact]
    public void Find_MeasuresOnlyTheMaterialOnTheBend()
    {
        // A 10 square with a 1-radius hole at (5, 5): the bend through the hole bends 8 of its 10.
        var drawing = NestReportTestData.CreateHoledDrawing("Bracket", 1);
        drawing.Bends =
        [
            Up(new Vector(0, 5), new Vector(4, 5)),
            Up(new Vector(10, 5), new Vector(6, 5)),
            Up(new Vector(0, 2), new Vector(10, 2)),
        ];

        var groups = BendGroups.Find(drawing);

        Assert.Equal(2, groups.Count);
        Assert.Equal(10, groups[0].Span, 6);
        Assert.Equal(8, groups[0].BentLength!.Value, 3);
        Assert.Equal(10, groups[1].BentLength!.Value, 3);
    }

    [Fact]
    public void Find_MeasuresAcrossAHoleASingleLineSpans()
    {
        var drawing = NestReportTestData.CreateHoledDrawing("Bracket", 1);
        drawing.Bends = [Up(new Vector(0, 5), new Vector(10, 5))];

        var group = Assert.Single(BendGroups.Find(drawing));

        Assert.Equal(8, group.BentLength!.Value, 3);
        Assert.Equal(group.BentLength, BendGroups.Find(drawing.BendsInProgramFrame(), ConvertProgram.ToGeometry(drawing.Program))[0].BentLength);
    }

    private static Bend Up(Vector start, Vector end, double angle = 90, double radius = 0.03) =>
        new() { StartPoint = start, EndPoint = end, Direction = BendDirection.Up, Angle = angle, Radius = radius };
}
