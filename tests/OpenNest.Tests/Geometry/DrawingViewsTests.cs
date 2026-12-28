using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// A made-up 34 x 22 sheet: a double border, a title block of two cells, a 12 x 8 plate with a
/// hole seen face on, its 12 x 0.25 edge view, and dimensions on both.
/// </summary>
public class DrawingViewsTests
{
    private static List<Entity> Rect(double x, double y, double w, double h) =>
    [
        new Line(x, y, x + w, y),
        new Line(x + w, y, x + w, y + h),
        new Line(x + w, y + h, x, y + h),
        new Line(x, y + h, x, y),
    ];

    private static readonly List<Entity> OuterBorder = Rect(0, 0, 34, 22);
    private static readonly List<Entity> InnerBorder = Rect(0.5, 0.5, 33, 21);
    private static readonly List<Entity> TitleCell = Rect(24, 1, 9, 2);
    private static readonly List<Entity> RevisionCell = Rect(24, 3.5, 9, 1);
    private static readonly List<Entity> Face = Rect(4, 8, 12, 8);
    private static readonly Circle Hole = new(new Vector(7, 12), 1);
    private static readonly Line BendLine = new(4, 10, 16, 10);
    private static readonly List<Entity> Edge = Rect(4, 18, 12, 0.25);

    private static readonly Vector[] FaceDimensions = [new(4, 8), new(16, 8), new(16, 16)];
    private static readonly Vector[] EdgeDimensions = [new(4, 18), new(4, 18.25)];

    private static List<Entity> Sheet(params IEnumerable<Entity>[] more) =>
        OuterBorder
            .Concat(InnerBorder)
            .Concat(TitleCell)
            .Concat(RevisionCell)
            .Concat(Face)
            .Append(Hole)
            .Append(BendLine)
            .Concat(more.SelectMany(entities => entities))
            .ToList();

    private static DrawingViews Find(IEnumerable<Entity> entities, params Vector[][] dimensions) =>
        DrawingViews.Find(entities, dimensions.SelectMany(points => points).ToList());

    private static bool IsOutline(DrawingView view, List<Entity> rectangle) =>
        rectangle.All(view.Outline.Entities.Contains);

    [Fact]
    public void Borders_AreFrames_NotViews()
    {
        var views = Find(Sheet(Edge), FaceDimensions);

        Assert.Equal(2, views.Frames.Count);
        Assert.DoesNotContain(views.Views, view => IsOutline(view, OuterBorder));
        Assert.DoesNotContain(views.Views, view => IsOutline(view, InnerBorder));
    }

    [Fact]
    public void Views_AreTheOutlinesNothingHolds_LargestFirst()
    {
        var views = Find(Sheet(Edge), FaceDimensions);

        Assert.Equal(4, views.Views.Count);
        Assert.True(IsOutline(views.Views[0], Face));
        Assert.True(IsOutline(views.Views[1], TitleCell));
        Assert.True(IsOutline(views.Views[2], RevisionCell));
        Assert.True(IsOutline(views.Views[3], Edge));
    }

    [Fact]
    public void Proposed_IsTheLargestViewADimensionMeasures()
    {
        var views = Find(Sheet(Edge), FaceDimensions, EdgeDimensions);

        Assert.True(IsOutline(views.Proposed, Face));
        Assert.Equal(3, views.Proposed.Dimensions);
    }

    [Fact]
    public void Proposed_IsNotTheViewWithTheMostDimensions()
    {
        // A formed part's edge view often carries more dimensions than its face.
        Vector[] manyOnTheEdge = [new(4, 18), new(4, 18.25), new(16, 18), new(16, 18.25)];

        var views = Find(Sheet(Edge), FaceDimensions.Take(1).ToArray(), manyOnTheEdge);

        Assert.True(IsOutline(views.Proposed, Face));
    }

    [Fact]
    public void LargerViewWithoutADimension_IsNotProposed()
    {
        // A table larger than the part: no dimension measures it.
        var table = Rect(18, 8, 14, 10);

        var views = Find(Sheet(table), FaceDimensions);

        Assert.True(IsOutline(views.Views[0], table));
        Assert.True(IsOutline(views.Proposed, Face));
    }

    [Fact]
    public void NoDimensionOnAnyView_ProposesNothing()
    {
        // The only dimension measures something open, drawn beside the views.
        var views = Find(Sheet(Edge), [new Vector(20, 14)]);

        Assert.Null(views.Proposed);
        Assert.Equal(4, views.Views.Count);
    }

    [Fact]
    public void DimensionPointJustOffTheOutline_StillMeasuresTheView()
    {
        // 12 wide: a point 0.02 outside counts, one 0.03 outside does not.
        Assert.NotNull(Find(Sheet(), [new Vector(16.02, 12)]).Proposed);
        Assert.Null(Find(Sheet(), [new Vector(16.03, 12)]).Proposed);
    }

    [Fact]
    public void BareFlatPattern_IsOneView_WithNoFrame()
    {
        var views = Find(Face.Append(Hole), FaceDimensions);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(Assert.Single(views.Views), Face));
    }

    [Fact]
    public void RectangularPartWithTwoHoles_IsNotAFrame()
    {
        // It fills the sheet and holds two outlines, as a frame does, but a dimension starts
        // on its edge: dimensions measure a part, never a border.
        var plate = Rect(0, 0, 20, 10);
        var holes = new[] { new Circle(new Vector(4, 5), 1), new Circle(new Vector(16, 5), 1) };

        var views = Find(plate.Concat(holes), [new Vector(0, 0), new Vector(4, 5)]);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, plate));
    }

    [Fact]
    public void WithoutDimensions_NothingIsAFrame()
    {
        // A border and a plate with holes cannot be told apart, so nothing is set aside.
        var views = Find(Sheet(Edge));

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(Assert.Single(views.Views), OuterBorder));
        Assert.Null(views.Proposed);
    }

    // A border round a plate with no holes: nothing it holds has an outline of its own inside.
    private static readonly List<Entity> SolidPlateSheet =
        OuterBorder.Concat(TitleCell).Concat(Face).ToList();

    private static List<Vector> Texts(int count, double x, double y) =>
        Enumerable.Range(0, count).Select(i => new Vector(x + i, y + 0.25 * i)).ToList();

    [Theory]
    [InlineData(24, 1)]
    [InlineData(1, 1)]
    [InlineData(1, 18)]
    [InlineData(24, 18)]
    public void TitleBlockTextInACorner_MakesABorderAFrame(double x, double y)
    {
        var views = DrawingViews.Find(SolidPlateSheet, FaceDimensions, Texts(5, x, y));

        Assert.Single(views.Frames);
        Assert.True(IsOutline(views.Proposed, Face));
    }

    [Fact]
    public void FewTextsInACorner_AreNotATitleBlock()
    {
        // A part number and a note or two are etched on plates.
        var views = DrawingViews.Find(SolidPlateSheet, FaceDimensions, Texts(4, 24, 1));

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, OuterBorder));
    }

    [Fact]
    public void TextsSpreadOverTheSheet_AreNotATitleBlock()
    {
        List<Vector> spread = [new(1, 1), new(33, 1), new(33, 21), new(1, 21), new(17, 11)];

        var views = DrawingViews.Find(SolidPlateSheet, FaceDimensions, spread);

        Assert.Empty(views.Frames);
    }

    [Fact]
    public void TextsBesideTheRectangle_AreNotItsTitleBlock()
    {
        var views = DrawingViews.Find(SolidPlateSheet, FaceDimensions, Texts(8, 35, 1));

        Assert.Empty(views.Frames);
    }

    [Fact]
    public void PlateFullOfText_IsNotAFrame_WhenADimensionStartsOnItsEdge()
    {
        // A nameplate: its engraving is packed like a title block, but it is dimensioned.
        var plate = Rect(0, 0, 20, 10);
        var hole = new Circle(new Vector(4, 5), 1);

        var views = DrawingViews.Find(
            plate.Append(hole), [new Vector(0, 0), new Vector(4, 5)], Texts(5, 14, 1));

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, plate));
    }

    [Fact]
    public void RoundedRectangle_IsNotAFrame()
    {
        var rounded = new List<Entity>
        {
            new Line(2, 0, 32, 0),
            new Line(34, 2, 34, 20),
            new Line(32, 22, 2, 22),
            new Line(0, 20, 0, 2),
            new Arc(2, 2, 2, System.Math.PI, 1.5 * System.Math.PI),
            new Arc(32, 2, 2, 1.5 * System.Math.PI, 2 * System.Math.PI),
            new Arc(32, 20, 2, 0, 0.5 * System.Math.PI),
            new Arc(2, 20, 2, 0.5 * System.Math.PI, System.Math.PI),
        };

        var views = Find(rounded.Concat(Face).Concat(TitleCell), FaceDimensions);

        Assert.Empty(views.Frames);
        Assert.Single(views.Views);
    }

    [Fact]
    public void Holds_TakesTheOutline_AndWhatLiesInsideIt()
    {
        var views = Find(Sheet(Edge), FaceDimensions);
        var face = views.Proposed;

        Assert.All(Face, entity => Assert.True(DrawingViews.Holds(face, entity)));
        Assert.True(DrawingViews.Holds(face, Hole));
        Assert.True(DrawingViews.Holds(face, BendLine));
        Assert.All(Edge, entity => Assert.False(DrawingViews.Holds(face, entity)));
        Assert.All(TitleCell, entity => Assert.False(DrawingViews.Holds(face, entity)));
        Assert.All(InnerBorder, entity => Assert.False(DrawingViews.Holds(face, entity)));
    }

    [Fact]
    public void OpenGeometry_IsNeverAView()
    {
        var open = new List<Entity> { new Line(0, 0, 10, 0), new Line(10, 0, 10, 5) };

        var views = Find(open, [new Vector(0, 0)]);

        Assert.Empty(views.Views);
        Assert.Null(views.Proposed);
    }

    [Theory]
    [InlineData(4, 5, 16, 5)]
    [InlineData(3, 5, 5, 5)]
    [InlineData(0.05, 5, 19.95, 5)]
    public void RectangularPlateDimensionedOnlyInside_IsNotAFrame(
        double x1, double y1, double x2, double y2)
    {
        // Hole to hole, a hole's diameter, or points just inside the edge: no dimension starts
        // on the plate's edge, yet nothing inside it is a view of its own.
        var plate = Rect(0, 0, 20, 10);
        var holes = new[] { new Circle(new Vector(4, 5), 1), new Circle(new Vector(16, 5), 1) };

        var views = Find(plate.Concat(holes), [new Vector(x1, y1), new Vector(x2, y2)]);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, plate));
    }

    [Fact]
    public void PlateWithCountersunkHoles_IsNotAFrame_WhenADimensionStartsOnItsEdge()
    {
        // A countersink is a circle inside a circle, as a view with a hole is, so only the
        // dimension from the plate's corner says this rectangle is the part.
        var plate = Rect(0, 0, 20, 10);
        var holes = new[]
        {
            new Circle(new Vector(4, 5), 1), new Circle(new Vector(4, 5), 0.5),
            new Circle(new Vector(16, 5), 1), new Circle(new Vector(16, 5), 0.5),
        };

        var views = Find(plate.Concat(holes), [new Vector(0, 0), new Vector(4, 5)]);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, plate));
    }

    [Fact]
    public void RectangularPlateInsideABorder_IsAView_NotASecondFrame()
    {
        // 30 x 15 on a 34 x 22 sheet: most of the sheet, with two holes, dimensioned inside.
        var plate = Rect(2, 5, 30, 15);
        var holes = new[] { new Circle(new Vector(8, 12), 1), new Circle(new Vector(26, 12), 1) };

        var views = Find(
            OuterBorder.Concat(plate).Concat(holes).Concat(Rect(24, 1, 9, 2)),
            [new Vector(8, 12), new Vector(26, 12)]);

        Assert.Single(views.Frames);
        Assert.True(IsOutline(views.Proposed, plate));
    }

    [Fact]
    public void Holds_TakesACurvedSlotWhoseMiddleBowsOutOfItsOwnBounds()
    {
        // Half a ring, 8 to 10 radius, with a curved slot: the center of a slot arc's bounds
        // lies in the ring's open middle, outside the part.
        var ring = new List<Entity>
        {
            new Arc(0, 0, 10, 0, System.Math.PI),
            new Arc(0, 0, 8, 0, System.Math.PI),
            new Line(8, 0, 10, 0),
            new Line(-10, 0, -8, 0),
        };
        var from = System.Math.PI / 6;
        var to = 5 * System.Math.PI / 6;
        var slot = new List<Entity>
        {
            new Arc(0, 0, 9.2, from, to),
            new Arc(0, 0, 8.8, from, to),
            new Line(Polar(8.8, from), Polar(9.2, from)),
            new Line(Polar(8.8, to), Polar(9.2, to)),
        };

        var views = Find(ring.Concat(slot), [new Vector(10, 0)]);

        Assert.All(slot, entity => Assert.True(DrawingViews.Holds(views.Proposed, entity)));
    }

    private static Vector Polar(double radius, double angle) =>
        new(radius * System.Math.Cos(angle), radius * System.Math.Sin(angle));

    [Fact]
    public void Holds_TakesACopyOfAnOutlineEdge()
    {
        // A file that draws an edge twice: the copy is on the boundary, on any side.
        var views = Find(Sheet(), FaceDimensions);
        var copies = Rect(4, 8, 12, 8);

        Assert.All(copies, entity => Assert.True(DrawingViews.Holds(views.Proposed, entity)));
    }
}
