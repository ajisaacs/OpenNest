using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

public class MarkClearanceTests
{
    private static List<Entity> Square() =>
        new()
        {
            new Line(0, 0, 10, 0),
            new Line(10, 0, 10, 10),
            new Line(10, 10, 0, 10),
            new Line(0, 10, 0, 0),
        };

    private static Line Mark(double x1, double y1, double x2, double y2) =>
        new(x1, y1, x2, y2) { Layer = SpecialLayers.Scribe };

    private static List<Entity> WithMarks(params Line[] marks)
    {
        var entities = Square();
        entities.AddRange(marks);
        return entities;
    }

    private static List<Shape> ClosedShapes(IEnumerable<Entity> entities) =>
        ShapeBuilder.GetShapes(entities.ToList()).Where(s => s.IsClosed()).ToList();

    [Fact]
    public void MarksInsideThePerimeterClaimNothing()
    {
        var entities = WithMarks(Mark(2, 5, 8, 5), Mark(5, 2, 5, 8));

        var nesting = entities.ForNesting();

        Assert.Equal(entities.Take(4), nesting);
    }

    [Fact]
    public void MarksEndingOnThePerimeterClaimNothing()
    {
        // A bend etch tick runs from the part's edge inward.
        var entities = WithMarks(Mark(0, 5, 1, 5), Mark(10, 5, 9, 5));

        Assert.Equal(entities.Take(4), entities.ForNesting());
        Assert.False(entities.HasMarkClearance());
    }

    [Fact]
    public void ALabelBesideThePartJoinsItsOutline()
    {
        // "<1" drawn 1 to 3 units right of the part: never touching it.
        var entities = WithMarks(Mark(13, 3, 11, 5), Mark(11, 5, 13, 7), Mark(14, 3, 14, 7));

        var shapes = ClosedShapes(entities.ForNesting());

        var outline = Assert.Single(shapes);
        var box = outline.BoundingBox;
        Assert.Equal(0, box.Left, 2);
        Assert.Equal(14, box.Right, 3);
        Assert.Equal(0, box.Bottom, 2);
        Assert.Equal(10, box.Top, 2);
        // The label's room is claimed, the open sheet between them is not all claimed.
        Assert.True(System.Math.Abs(outline.Area()) > 100);
        Assert.True(System.Math.Abs(outline.Area()) < 140);
        Assert.True(entities.HasMarkClearance());
    }

    [Fact]
    public void MaterialWithoutMarksKeepsTheRealPerimeter()
    {
        var entities = WithMarks(Mark(11, 5, 14, 5));

        var shapes = ClosedShapes(entities.ForNestingWithoutMarks());

        Assert.Equal(100, System.Math.Abs(Assert.Single(shapes).Area()), 6);
    }

    [Fact]
    public void AMarkRunningPastTheEdgeIsOnThePartAndClaimsNothing()
    {
        // A PEP bend tick may end past the material; the part must still sit flush to an edge.
        var entities = WithMarks(Mark(9.5, 5, 14, 5), Mark(5, 5, 5, 12));

        Assert.Equal(entities.Take(4), entities.ForNesting());
        Assert.False(entities.HasMarkClearance());
    }

    [Fact]
    public void CutoutsSurviveTheGrownOutline()
    {
        var entities = WithMarks(Mark(11, 5, 14, 5));
        entities.Add(new Circle(5, 5, 2));

        var shapes = ClosedShapes(entities.ForNesting());

        Assert.Equal(2, shapes.Count);
        Assert.Contains(shapes, s => s.Entities.Single() is Circle);
    }

    [Fact]
    public void APartCoveringAnotherPartsLabelIntersectsIt()
    {
        var labelled = new Drawing("labelled", ConvertGeometry.ToProgram(WithMarks(Mark(12, 2, 12, 8))));
        var plain = new Drawing("plain", ConvertGeometry.ToProgram(Square()));
        Assert.Contains(labelled.Program.Codes.OfType<LinearMove>(), m => m.Layer == LayerType.Scribe);

        var first = new Part(labelled);
        var overLabel = new Part(plain) { Location = new Vector(11, 0) };
        var clear = new Part(plain) { Location = new Vector(13, 0) };

        Assert.True(first.Intersects(overLabel, out _));
        Assert.False(first.Intersects(clear, out _));
    }

    [Fact]
    public void LabelsFarFromThePartAreBridgedIntoOneOutline()
    {
        var entities = WithMarks(Mark(20, 0, 20, 4), Mark(-6, 12, -2, 12));

        var outline = Assert.Single(ClosedShapes(entities.ForNesting()));
        var box = outline.BoundingBox;

        Assert.Equal(-6, box.Left, 3);
        Assert.Equal(20, box.Right, 3);
        Assert.Equal(12, box.Top, 3);
        // Bridges are a stroke wide, not a hull.
        Assert.True(System.Math.Abs(outline.Area()) < 101);
    }

    [Theory]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(90)]
    [InlineData(137)]
    public void TheFootprintIsTheSameInEveryFrame(double degrees)
    {
        var angle = degrees * System.Math.PI / 180;
        var turnedFirst = WithMarks(Mark(12, 2, 12, 8), Mark(11, 9, 14, 11));
        foreach (var entity in turnedFirst)
            entity.Rotate(angle);
        var inTurnedFrame = Assert.Single(ClosedShapes(turnedFirst.ForNesting())).ToPolygon();

        var inDrawingFrame = Assert.Single(ClosedShapes(WithMarks(Mark(12, 2, 12, 8), Mark(11, 9, 14, 11)).ForNesting()));
        inDrawingFrame.Rotate(angle);
        var turnedAfter = inDrawingFrame.ToPolygon();

        Assert.Equal(System.Math.Abs(turnedAfter.Area()), System.Math.Abs(inTurnedFrame.Area()), 4);
        Assert.Equal(turnedAfter.BoundingBox.Left, inTurnedFrame.BoundingBox.Left, 4);
        Assert.Equal(turnedAfter.BoundingBox.Right, inTurnedFrame.BoundingBox.Right, 4);
        Assert.Equal(turnedAfter.BoundingBox.Bottom, inTurnedFrame.BoundingBox.Bottom, 4);
        Assert.Equal(turnedAfter.BoundingBox.Top, inTurnedFrame.BoundingBox.Top, 4);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(45)]
    public void TheFootprintNeverPassesTheProgramsBounds(double degrees)
    {
        var entities = WithMarks(Mark(12, 2, 12, 8), Mark(11, 9, 14, 11));
        entities.Add(new Arc(5, 0, 5, System.Math.PI, 2 * System.Math.PI));
        entities.RemoveAt(0); // the bottom edge, replaced by the arc below it
        var angle = degrees * System.Math.PI / 180;
        var program = ConvertGeometry.ToProgram(entities);
        program.Rotate(angle);

        var bounds = program.BoundingBox();
        var footprint = Assert.Single(ClosedShapes(ConvertProgram.ToGeometry(program).ForNesting())).BoundingBox;

        Assert.True(footprint.Left >= bounds.Left - 1e-9);
        Assert.True(footprint.Right <= bounds.Right + 1e-9);
        Assert.True(footprint.Bottom >= bounds.Bottom - 1e-9);
        Assert.True(footprint.Top <= bounds.Top + 1e-9);
    }

    [Fact]
    public void AnEtchFrameRoundThePartIsNeverItsPerimeter()
    {
        var entities = Square();
        entities.AddRange(new[] { Mark(-1, -1, 11, -1), Mark(11, -1, 11, 11), Mark(11, 11, -1, 11), Mark(-1, 11, -1, -1) });

        var profile = new ShapeProfile(entities);

        Assert.All(profile.Perimeter.Entities, e => Assert.False(SpecialLayers.IsMark(e.Layer)));
        Assert.Equal(100, System.Math.Abs(profile.Perimeter.Area()), 6);
    }
}
