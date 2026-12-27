using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Desktop.Interaction;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Interaction;

/// <summary>
/// Picks on a drawing's own entities, as the CAD Converter does: a 10 x 6 part with a radius-1
/// hole at (4, 3) and a radius-2 arc joining (10, 4) to (8, 6), at 0.1 units to the pixel.
/// </summary>
public class DimensionPickerTests
{
    private static readonly Line Bottom = WithId(new Line(0, 0, 10, 0));
    private static readonly Line Top = WithId(new Line(8, 6, 0, 6));
    private static readonly Circle Hole = WithId(new Circle(new Vector(4, 3), 1));
    private static readonly Arc Corner =
        WithId(new Arc(new Vector(8, 4), 2, 0, System.Math.PI / 2));
    private static readonly List<Entity> Part = [Bottom, Top, Hole, Corner];

    private readonly DimensionPicker picker = new(pixels => pixels * 0.05)
    {
        Targets = DimensionTargets.FromEntities(Part),
    };

    private static T WithId<T>(T entity) where T : Entity
    {
        entity.Id = Guid.NewGuid();
        return entity;
    }

    // What the click placed, as a drawing stores it, or null.
    private DrawingDimension? Click(double x, double y)
    {
        var world = new Vector(x, y);
        picker.Track(world);
        return picker.Press()?.StoredAt(world, picker.RadialMinimum);
    }

    [Theory]
    [InlineData(4, 3, DimensionAnchor.Center, 3)]
    [InlineData(4, 4, DimensionAnchor.TangentLeft, 4)]
    [InlineData(4, 2, DimensionAnchor.TangentRight, 2)]
    [InlineData(0, 6, DimensionAnchor.End, 6)]
    [InlineData(4, 6, DimensionAnchor.Middle, 6)]
    [InlineData(2, 6, DimensionAnchor.Line, 6)]
    [InlineData(10, 4, DimensionAnchor.Start, 4)]
    public void What_is_picked_is_stored_and_measures_the_same(
        double x, double y, DimensionAnchor anchor, double value)
    {
        Assert.Null(Click(2, 0));
        Assert.Null(Click(x, y));
        picker.Track(new Vector(12, 2));
        var shown = picker.Preview;

        var stored = Click(12, 2)!;

        Assert.Equal(anchor, stored.Anchor);
        Assert.Equal(Bottom.Id, stored.EntityId);
        var layout = DimensionBuilder.Layout(Part, stored);
        Assert.Equal(value, layout.Value, 12);
        Assert.Equal(0, layout.LineStart.DistanceTo(shown.LineStart), 12);
        Assert.Equal(0, layout.LabelPoint.DistanceTo(shown.LabelPoint), 12);
        Assert.False(picker.IsPicking);
    }

    [Fact]
    public void Empty_space_stores_the_length()
    {
        Click(2, 0);

        var stored = Click(5, -2)!;

        Assert.Equal(DimensionAnchor.Length, stored.Anchor);
        Assert.Equal(Guid.Empty, stored.ToEntityId);
        Assert.Equal(-2, stored.Offset, 12);
        Assert.Null(stored.Along);
    }

    [Fact]
    public void A_circle_stores_a_diameter_and_an_arc_a_radius()
    {
        Click(5, 3);
        var diameter = Click(4, 9)!;
        var middle = 4 + 2 * System.Math.Sqrt(0.5);
        Click(4 + middle, middle);
        var radius = Click(12, 8)!;

        Assert.Equal((DimensionKind.Diameter, Hole.Id), (diameter.Kind, diameter.EntityId));
        Assert.Equal((DimensionKind.Radius, Corner.Id), (radius.Kind, radius.EntityId));
        Assert.All(new[] { diameter, radius },
            d => Assert.True(DimensionBuilder.Layout(Part, d).IsValid));
    }

    // The hole's radius is 20 pixels, too small to tell its tangent points apart, and the corner
    // arc's 40.
    [Theory]
    [InlineData(5, 3, DimensionAnchor.Center, 3)]
    [InlineData(4, 4, DimensionAnchor.Center, 3)]
    [InlineData(9.414, 5.414, DimensionAnchor.Center, 4)]
    [InlineData(8.1, 6, DimensionAnchor.End, 6)]
    public void A_curve_then_a_line_measures_from_its_center_or_the_tangent_point_clicked(
        double x, double y, DimensionAnchor anchor, double value)
    {
        Assert.Null(Click(x, y));
        Assert.Equal(DimensionPicker.CurveHint, picker.Hint);
        picker.Track(new Vector(2, 0));
        Assert.Contains("line", picker.Hint);
        Assert.Equal(value, picker.Preview.Value, 12);

        Assert.Null(Click(2, 0));
        Assert.Equal(DimensionPicker.PlaceHint, picker.Hint);
        var stored = Click(12, 2)!;

        Assert.Equal(DimensionKind.Aligned, stored.Kind);
        Assert.Equal((Bottom.Id, anchor), (stored.EntityId, stored.Anchor));
        Assert.Equal(value, DimensionBuilder.Layout(Part, stored).Value, 12);
        Assert.False(picker.IsPicking);
    }

    [Fact]
    public void A_curve_then_a_line_stores_the_same_as_the_line_then_its_center()
    {
        Click(2, 0);
        Click(4, 3);
        var lineFirst = Click(12, 2)!;
        Click(5, 3);
        Click(2, 0);

        var curveFirst = Click(12, 2)!;

        Assert.True(curveFirst.MeasuresSameAs(lineFirst));
        Assert.Equal(lineFirst.Offset, curveFirst.Offset, 12);
    }

    [Fact]
    public void A_line_through_the_center_is_passed_over_and_the_diameter_placed()
    {
        var through = WithId(new Line(6, 3, 9, 3));
        picker.Targets = DimensionTargets.FromEntities([Hole, through]);
        Click(4, 4);

        var stored = Click(7, 3)!;

        Assert.Equal(DimensionKind.Diameter, stored.Kind);
    }

    [Fact]
    public void An_entity_without_an_id_cannot_be_picked()
    {
        var targets = DimensionTargets.FromEntities([new Line(0, 0, 10, 0) { Id = Guid.Empty }]);

        Assert.Empty(targets.Entities);
        Assert.Empty(DimensionTargets.None.Entities);
    }
}
