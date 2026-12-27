using System.Collections.Generic;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Tests.Geometry;

public class NativeContoursTests
{
    private static ShapeProfile Rectangle(double width, double height) => new(new List<Entity>
    {
        new Line(new Vector(0, 0), new Vector(width, 0)),
        new Line(new Vector(width, 0), new Vector(width, height)),
        new Line(new Vector(width, height), new Vector(0, height)),
        new Line(new Vector(0, height), new Vector(0, 0)),
    });

    [Fact]
    public void Transformed_TurnsAboutTheOriginThenMoves()
    {
        var local = NativeContours.Of(Rectangle(4, 2), Vector.Zero);

        var moved = local.Transformed(System.Math.PI / 2, new Vector(10, 5));

        // A quarter turn puts the 4 x 2 rectangle at x -2..0, y 0..4 before the move.
        Assert.Equal(8, moved.Bounds.Left, 9);
        Assert.Equal(10, moved.Bounds.Right, 9);
        Assert.Equal(5, moved.Bounds.Bottom, 9);
        Assert.Equal(9, moved.Bounds.Top, 9);
    }

    [Fact]
    public void Translated_MatchesContoursBuiltAtTheLocation()
    {
        var profile = Rectangle(4, 2);
        var other = NativeContours.Of(Rectangle(1, 1), new Vector(8, 0));

        var moved = NativeContours.Of(profile, Vector.Zero).Translated(new Vector(3, 0));
        var built = NativeContours.Of(profile, new Vector(3, 0));

        Assert.Equal(built.GapTo(other, 5, out _), moved.GapTo(other, 5, out var onMoved, out var onOther), 9);
        Assert.Equal(1, moved.GapTo(other, 5, out _), 9);
        Assert.Equal(7, onMoved.X, 9);
        Assert.Equal(8, onOther.X, 9);
    }

    [Fact]
    public void Nested_FindsAPartInsideAnotherWithoutTouching()
    {
        var outer = NativeContours.Of(Rectangle(10, 10), Vector.Zero);
        var inner = NativeContours.Of(Rectangle(1, 1), new Vector(4, 4));
        var apart = NativeContours.Of(Rectangle(1, 1), new Vector(20, 0));

        Assert.True(outer.Nested(inner));
        Assert.True(inner.Nested(outer));
        Assert.False(outer.Nested(apart));
    }

    private static ShapeProfile Disc(double radius) =>
        new(new List<Entity> { new Circle(Vector.Zero, radius) });

    private static bool Overlap(ShapeProfile first, ShapeProfile second, Vector at)
    {
        var a = NativeContours.ForContact(first, Vector.Zero);
        var b = NativeContours.ForContact(second, at);
        Assert.Equal(a.Overlaps(b), b.Overlaps(a));
        return a.Overlaps(b);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.00001, false)]
    [InlineData(0.00003, true)]
    [InlineData(0.01, true)]
    public void Overlaps_ComparesTheDepthOfFlatSidesWithTheLimit(double depth, bool expected)
    {
        var part = Rectangle(1.09375, 0.53125);

        Assert.Equal(expected, Overlap(part, part, new Vector(1.09375 - depth, 0.2)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.00004, true)]
    public void Overlaps_AllowsForTheFlatteningOfTwoFacingArcs(double depth, bool expected)
    {
        for (var degrees = 0; degrees < 360; degrees += 7)
        {
            var angle = degrees * System.Math.PI / 180;
            var at = new Vector(System.Math.Cos(angle), System.Math.Sin(angle)) * (2.5 - depth);

            Assert.Equal(expected, Overlap(Disc(1.5), Disc(1), at));
        }
    }

    [Fact]
    public void Overlaps_FindsIdenticalContainedAndCrossingParts()
    {
        var bar = Rectangle(4, 1);

        Assert.True(Overlap(bar, bar, Vector.Zero));
        Assert.True(Overlap(Disc(1), Disc(1), Vector.Zero));
        Assert.True(Overlap(bar, Rectangle(1, 0.5), new Vector(1, 0.25)));
        Assert.True(Overlap(bar, Rectangle(1, 0.5), Vector.Zero)); // In a corner, two sides shared.
        Assert.True(Overlap(bar, Rectangle(1, 4), new Vector(1, -2))); // No corner inside either.
    }

    private static ShapeProfile Ring(double radius, double web) => new(new List<Entity>
    {
        new Circle(Vector.Zero, radius), new Circle(Vector.Zero, radius - web),
    });

    [Theory]
    [InlineData(12.03125, 0.13125)]
    [InlineData(6.03125, 0.25)]
    [InlineData(2.03125, 0.25)]
    [InlineData(2.03125, 0.002)]
    public void Overlaps_JudgesThinRingsWithoutSearchingForTheirDeepestPoint(double radius,
        double web)
    {
        var ring = Ring(radius, web);
        var first = NativeContours.ForContact(ring, Vector.Zero);
        var beside = NativeContours.ForContact(ring, new Vector(2 * radius, 0));
        var stacked = NativeContours.ForContact(ring, Vector.Zero);
        var filling = NativeContours.ForContact(Disc(radius - web), Vector.Zero);
        var covering = NativeContours.ForContact(Disc(radius), Vector.Zero);

        Assert.False(first.Overlaps(beside));
        Assert.True(first.Overlaps(stacked));
        Assert.False(first.Overlaps(filling));
        Assert.True(first.Overlaps(covering));
        Assert.All(new[] { first, beside, stacked, filling, covering },
            contours => Assert.Equal(0, contours.CoreSearchCells));
    }

    [Fact]
    public void Overlaps_SearchesAPartTooThinForAScanLine()
    {
        // Thinner than the depth a scan line's point must have on every side.
        var sliver = Rectangle(0.001, 0.00006);
        var first = NativeContours.ForContact(sliver, Vector.Zero);

        Assert.True(first.Overlaps(NativeContours.ForContact(sliver, Vector.Zero)));
        Assert.True(first.CoreSearchCells > 0);
    }

    [Fact]
    public void Overlaps_AllowsASlugInItsOwnCutout()
    {
        var frame = new ShapeProfile(new List<Entity>
        {
            new Circle(Vector.Zero, 3), new Circle(Vector.Zero, 1),
        });

        Assert.False(Overlap(frame, Disc(1), Vector.Zero));
        Assert.False(Overlap(frame, Disc(0.5), new Vector(0.5, 0)));
        Assert.True(Overlap(frame, Disc(0.5), new Vector(0.501, 0)));
        Assert.True(Overlap(frame, frame, Vector.Zero));
    }
}
