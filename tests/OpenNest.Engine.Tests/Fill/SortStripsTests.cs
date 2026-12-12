using OpenNest.Engine.Fill;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Fill;

public class SortStripsTests
{
    private static Part MakeRectPart(double x, double y, double w, double h)
    {
        var pgm = new OpenNest.CNC.Program();
        pgm.Codes.Add(new OpenNest.CNC.RapidMove(new Vector(0, 0)));
        pgm.Codes.Add(new OpenNest.CNC.LinearMove(new Vector(w, 0)));
        pgm.Codes.Add(new OpenNest.CNC.LinearMove(new Vector(w, h)));
        pgm.Codes.Add(new OpenNest.CNC.LinearMove(new Vector(0, h)));
        pgm.Codes.Add(new OpenNest.CNC.LinearMove(new Vector(0, 0)));
        var drawing = new Drawing("rect", pgm);
        return new Part(drawing, new Vector(x, y));
    }

    [Fact]
    public void SortColumnsByHeight_NonUniformGaps_DoesNotExceedOriginalSpan()
    {
        // Three columns with non-uniform gaps between them (5, then 1) and heights
        // ordered so the sort-by-height pass must reorder them (tallest first, then
        // shortest, then medium). The tallest column's original position leaves a
        // 5-unit gap to its neighbor; that single sampled gap must not get replayed
        // as the spacing for the whole staircase once it's no longer the leading pair.
        var tall = MakeRectPart(0, 0, 10, 30); // Left 0-10,  gap of 5 to next
        var shortCol = MakeRectPart(15, 0, 5, 5); // Left 15-20, gap of 1 to next
        var medium = MakeRectPart(21, 0, 20, 15); // Left 21-41

        var originalRight = new[] { tall, shortCol, medium }.Max(p => p.BoundingBox.Right);
        var originalLeft = new[] { tall, shortCol, medium }.Min(p => p.BoundingBox.Left);
        var originalSpan = originalRight - originalLeft;

        var parts = new List<Part> { tall, shortCol, medium };
        IterativeShrinkFiller.SortColumnsByHeight(parts, spacing: 1.0);

        var newRight = parts.Max(p => p.BoundingBox.Right);
        var newLeft = parts.Min(p => p.BoundingBox.Left);
        var newSpan = newRight - newLeft;

        Assert.True(
            newSpan <= originalSpan + 1e-9,
            $"Resequenced columns must not exceed the original footprint: original span {originalSpan}, new span {newSpan}"
        );
    }

    private static double Span(IEnumerable<Part> parts) =>
        parts.Max(p => p.BoundingBox.Top) - parts.Min(p => p.BoundingBox.Bottom);

    [Fact]
    public void SortRowsByWidth_RowsNearerThanTheSpacing_MoveAsOneAndKeepTheSpan()
    {
        // Three rows 4 high whose boxes are 0.2 apart at a 0.25 spacing, as interlocked rows
        // are: the outlines keep the spacing only as they lie. Restacking them a full spacing
        // apart would lengthen the fill by 0.05 a gap, past the area it was fitted to.
        var wide = MakeRectPart(0, 0, 30, 4);
        var narrow = MakeRectPart(0, 4.2, 10, 4);
        var medium = MakeRectPart(0, 8.4, 20, 4);
        var parts = new List<Part> { wide, narrow, medium };

        IterativeShrinkFiller.SortRowsByWidth(parts, spacing: 0.25);

        Assert.Equal(12.4, Span(parts), 9);
        Assert.Equal(0, wide.BoundingBox.Bottom, 9);
        Assert.Equal(4.2, narrow.BoundingBox.Bottom, 9);
        Assert.Equal(8.4, medium.BoundingBox.Bottom, 9);
    }

    [Fact]
    public void SortRowsByWidth_RowsAFullSpacingApart_AreSortedNarrowestFirst()
    {
        var wide = MakeRectPart(0, 0, 30, 4);
        var narrow = MakeRectPart(0, 4.25, 10, 4);
        var medium = MakeRectPart(0, 8.5, 20, 4);
        var parts = new List<Part> { wide, narrow, medium };

        IterativeShrinkFiller.SortRowsByWidth(parts, spacing: 0.25);

        Assert.Equal(0, narrow.BoundingBox.Bottom, 9);
        Assert.Equal(4.25, medium.BoundingBox.Bottom, 9);
        Assert.Equal(8.5, wide.BoundingBox.Bottom, 9);
        Assert.Equal(12.5, Span(parts), 9);
    }

    [Fact]
    public void SortRowsByWidth_InterlockedRowsMoveTogetherPastASeparateRow()
    {
        // The two wide rows are 0.2 apart and stay so; the narrow row above them is a full
        // spacing away and sorts to the bottom.
        var lower = MakeRectPart(0, 0, 30, 4);
        var upper = MakeRectPart(0, 4.2, 30, 4);
        var narrow = MakeRectPart(0, 8.45, 10, 4);
        var parts = new List<Part> { lower, upper, narrow };

        IterativeShrinkFiller.SortRowsByWidth(parts, spacing: 0.25);

        Assert.Equal(0, narrow.BoundingBox.Bottom, 9);
        Assert.Equal(4.25, lower.BoundingBox.Bottom, 9);
        Assert.Equal(8.45, upper.BoundingBox.Bottom, 9);
        Assert.Equal(12.45, Span(parts), 9);
    }

    [Fact]
    public void SortColumnsByHeight_GapsAHairUnderTheSpacing_DoNotAddUpPastTheSpan()
    {
        // Columns 4e-6 nearer than the spacing still sort, but never restack wider than the
        // fill's own gaps: eleven such gaps at the full spacing would end 4.4e-5 farther out.
        const double gap = 0.25 - 0.000004;
        var parts = new List<Part>();
        for (var i = 0; i < 12; i++)
            parts.Add(MakeRectPart(i * (2 + gap), 0, 2, 30 - i));
        var originalRight = parts.Max(p => p.BoundingBox.Right);

        IterativeShrinkFiller.SortColumnsByHeight(parts, spacing: 0.25);

        Assert.True(parts.Max(p => p.BoundingBox.Right) <= originalRight + 1e-9);
        Assert.Equal(19, parts[0].BoundingBox.Width, 9); // shortest column first
        Assert.Equal(0, parts[0].BoundingBox.Left, 9);
    }
}
