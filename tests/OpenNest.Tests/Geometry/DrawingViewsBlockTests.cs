using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.Tests.Geometry;

/// <summary>
/// Views drawn by block inserts. A made-up sheet whose own geometry is a 6 x 4 detail, with a
/// 12 x 8 plate with a hole drawn by one block insert and a 34 x 22 border by another.
/// </summary>
public class DrawingViewsBlockTests
{
    private static List<Entity> Rect(double x, double y, double w, double h) =>
    [
        new Line(x, y, x + w, y),
        new Line(x + w, y, x + w, y + h),
        new Line(x + w, y + h, x, y + h),
        new Line(x, y + h, x, y),
    ];

    private static readonly List<Entity> Detail = Rect(22, 8, 6, 4);
    private static readonly List<Entity> Plate = Rect(4, 8, 12, 8);
    private static readonly Circle Hole = new(new Vector(7, 12), 1);
    private static readonly List<Entity> Border = Rect(0, 0, 34, 22);

    private static readonly Vector[] OnThePlate = [new(4, 8), new(16, 8)];
    private static readonly Vector[] OnTheDetail = [new(22, 8), new(28, 8)];

    private static List<Entity> PlateBlock => Plate.Append(Hole).ToList();

    private static DrawingViews Find(
        IEnumerable<Entity> drawing, Vector[] dimensions, params List<Entity>[] blocks) =>
        DrawingViews.Find(drawing, dimensions, blocks: blocks);

    private static bool IsOutline(DrawingView view, List<Entity> rectangle) =>
        rectangle.All(view.Outline.Entities.Contains);

    [Fact]
    public void BlockOutline_IsAView_MarkedAsFromABlock()
    {
        var views = Find(Detail, OnTheDetail, PlateBlock);

        Assert.Equal(2, views.Views.Count);
        Assert.True(IsOutline(views.Views[0], Plate));
        Assert.True(views.Views[0].FromBlock);
        Assert.True(IsOutline(views.Views[1], Detail));
        Assert.False(views.Views[1].FromBlock);
    }

    [Fact]
    public void BlockLines_NeverCloseAnOutlineWithTheDrawings()
    {
        // Three sides drawn in the drawing and the fourth by a block, as a border's lines and
        // a table block's meet around a part.
        var threeSides = Plate.Take(3).ToList();
        var fourth = Plate.Skip(3).ToList();

        Assert.Empty(Find(threeSides, OnThePlate, fourth).Views);
        Assert.Single(Find(threeSides.Concat(fourth), OnThePlate).Views);
    }

    [Fact]
    public void LinesOfTwoBlocks_NeverCloseAnOutlineTogether()
    {
        var views = Find([], OnThePlate, Plate.Take(2).ToList(), Plate.Skip(2).ToList());

        Assert.Empty(views.Views);
    }

    [Fact]
    public void DimensionedBlockView_IsProposed_WhenTheDrawingHasNone()
    {
        var views = Find(Detail, OnThePlate, PlateBlock);

        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void TheDrawingsOwnDimensionedView_IsProposed_OverALargerBlockView()
    {
        // Both are measured: a block is more often a border or a table than the part.
        var views = Find(Detail, [.. OnThePlate, .. OnTheDetail], PlateBlock);

        Assert.True(IsOutline(views.Views[0], Plate));
        Assert.True(IsOutline(views.Proposed, Detail));
    }

    [Fact]
    public void WithNoDimension_TheLargestBlockViewIsProposed_WhenTheDrawingDrawsNoView()
    {
        // The whole drawing is in blocks; a center line is all the drawing itself holds.
        var centerLine = new Line(0, 12, 34, 12);
        var smaller = Rect(22, 8, 6, 4);

        var views = Find([centerLine], [], smaller, PlateBlock);

        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void WithNoDimension_NothingIsProposed_WhenTheDrawingDrawsAView()
    {
        // A flat pattern beside a symbol kept in a block: nothing says which is the part.
        var views = Find(Detail, [], PlateBlock);

        Assert.Equal(2, views.Views.Count);
        Assert.Null(views.Proposed);
    }

    [Fact]
    public void BorderDrawnByABlock_IsAFrame()
    {
        var views = Find(Detail, OnThePlate, PlateBlock, Border);

        Assert.True(IsOutline(Assert.Single(views.Frames).Entities.ToList(), Border));
        Assert.Equal(2, views.Views.Count);
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void TitleBlockText_MakesABorderAFrame_AroundASingleBlockView()
    {
        // One block view is not enough to tell the border by what it holds.
        var titleBlock = Enumerable.Range(0, 5).Select(i => new Vector(24 + i, 1)).ToList();

        var views = DrawingViews.Find(Border, OnThePlate, titleBlock, [Plate]);

        Assert.Empty(DrawingViews.Find(Border, OnThePlate, blocks: [Plate]).Frames);
        Assert.Single(views.Frames);
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void BorderDrawnByABlock_NeverHidesTheDrawingsViews()
    {
        // With one view inside, the border is not a frame; it is a view too, but the
        // drawing's dimensioned view stays the proposal.
        var views = Find(Detail, OnTheDetail, Border);

        Assert.Empty(views.Frames);
        Assert.Equal(2, views.Views.Count);
        Assert.True(IsOutline(views.Views[0], Border));
        Assert.True(IsOutline(views.Proposed, Detail));
    }

    [Fact]
    public void DrawingsBorder_IsAFrame_WhenItHoldsABlockView()
    {
        // The plate has no hole, so nothing but its block says it is a view and the
        // rectangle around it a border.
        var titleCell = Rect(24, 1, 9, 2);

        var views = Find(Border.Concat(titleCell), OnThePlate, Plate);

        Assert.True(IsOutline(Assert.Single(views.Frames).Entities.ToList(), Border));
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void DrawingsBorder_IsNotAFrame_WhenItsViewsAreItsOwnAndHoldNothing()
    {
        var titleCell = Rect(24, 1, 9, 2);

        var views = Find(Border.Concat(titleCell).Concat(Plate), OnThePlate);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, Border));
    }

    [Fact]
    public void BordersBlock_IsAFrame_AroundViewsOfOtherBlocks()
    {
        // Three inserts: neither view holds anything, so only being another insert's and
        // measured on its edge makes the plate a view and the rectangle around it a border.
        var views = Find([], OnThePlate, Detail, Plate, Border);

        Assert.True(IsOutline(Assert.Single(views.Frames).Entities.ToList(), Border));
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void PlateWithHolesKeptInBlocks_MeasuredHoleToHole_IsNotAFrame()
    {
        List<Entity> left = [new Circle(new Vector(7, 12), 1)];
        List<Entity> right = [new Circle(new Vector(13, 12), 1)];
        Vector[] holeToHole = [new(7, 12), new(13, 12)];

        var views = Find(Plate, holeToHole, left, right);

        Assert.Empty(views.Frames);
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Theory]
    [InlineData(40)]
    [InlineData(200)]
    public void BlockLeftBesideTheSheet_LeavesTheBorderAFrame(double x)
    {
        var drawing = Border.Concat(PlateBlock).Concat(Detail).ToList();

        var views = Find(drawing, OnThePlate, Rect(x, 8, 2, 2));

        Assert.True(IsOutline(Assert.Single(views.Frames).Entities.ToList(), Border));
        Assert.True(IsOutline(views.Proposed, Plate));
    }

    [Fact]
    public void MarkLines_OutlineNothing_AndThreeSidesCloseNoOutline()
    {
        var etch = new Layer("ETCH");
        var marks = Rect(4, 8, 12, 8);
        marks.ForEach(mark => mark.Layer = etch);

        Assert.DoesNotContain(marks, EntityRoles.CanOutline);
        Assert.All(Plate, line => Assert.True(EntityRoles.CanOutline(line)));
        Assert.True(DrawingViews.ClosesAnOutline(Plate));
        Assert.False(DrawingViews.ClosesAnOutline(Plate.Take(3)));
    }

    [Fact]
    public void BlockView_HoldsWhatTheDrawingDrawsInsideIt()
    {
        var centerLine = new Line(4, 12, 16, 12);

        var views = Find(Detail.Append(centerLine), OnThePlate, PlateBlock);

        Assert.True(DrawingViews.Holds(views.Proposed, centerLine));
        Assert.True(DrawingViews.Holds(views.Proposed, Hole));
        Assert.All(Detail, entity => Assert.False(DrawingViews.Holds(views.Proposed, entity)));
    }

    private static bool IsOutline(List<Entity> outline, List<Entity> rectangle) =>
        rectangle.All(outline.Contains);
}
