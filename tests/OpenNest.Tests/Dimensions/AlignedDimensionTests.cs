using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

public class AlignedDimensionTests
{
    [Fact]
    public void A_length_is_drawn_along_the_line_through_the_placement_point()
    {
        var layout = DimensionBuilder.Aligned(LinearMeasure.Length(new Line(0, 0, 10, 0)),
            new Vector(5, -2));

        Assert.True(layout.IsValid);
        Assert.Equal(DimensionKind.Aligned, layout.Kind);
        Assert.Equal("10.000", layout.DisplayText);
        Assert.Equal(0, layout.LineStart.DistanceTo(new Vector(0, -2)), 12);
        Assert.Equal(0, layout.LineEnd.DistanceTo(new Vector(10, -2)), 12);
        Assert.Equal(0, layout.ExtensionStart.DistanceTo(new Vector(0, 0)), 12);
        Assert.Equal(0, layout.ExtensionEnd.DistanceTo(new Vector(10, 0)), 12);
    }

    [Fact]
    public void A_point_past_the_end_gets_an_extension_line_from_the_end_of_the_edge()
    {
        var measurement = LinearMeasure.ToPoint(new Line(0, 0, 10, 0), new Vector(12, 3));

        var layout = DimensionBuilder.Aligned(measurement, new Vector(12, 1.5));

        Assert.Equal("3.000", layout.DisplayText);
        Assert.Equal(0, layout.LineStart.DistanceTo(new Vector(12, 0)), 12);
        Assert.Equal(0, layout.LineEnd.DistanceTo(new Vector(12, 3)), 12);
        Assert.Equal(0, layout.ExtensionStart.DistanceTo(new Vector(10, 0)), 12);
        Assert.Equal(0, layout.ExtensionEnd.DistanceTo(new Vector(12, 3)), 12);
    }

    [Fact]
    public void A_refused_measurement_lays_out_its_reason()
    {
        var layout = DimensionBuilder.Aligned(
            LinearMeasure.Between(new Line(0, 0, 10, 0), new Line(12, 0, 20, 0)), new Vector());

        Assert.False(layout.IsValid);
        Assert.Equal(LinearMeasure.Collinear, layout.Error);
    }

    [Fact]
    public void Adding_overall_or_radial_dimensions_never_adds_an_aligned_one()
    {
        var circle = new Circle(new Vector(5, 5), 2)
        {
            Id = Guid.NewGuid(),
            Layer = SpecialLayers.Cut,
        };
        var part = new List<Entity>
        {
            new Line(0, 0, 10, 0) { Layer = SpecialLayers.Cut },
            new Line(10, 0, 10, 8) { Layer = SpecialLayers.Cut },
            circle,
        };
        var none = new List<DrawingDimension>();

        var curves = new[] { circle };
        var added = DimensionBuilder.MissingOverall(part, none)
            .Concat(DimensionBuilder.MissingRadial(curves, DimensionKind.Radius, part, none))
            .Concat(DimensionBuilder.MissingRadial(curves, DimensionKind.Diameter, part, none))
            .Concat(DimensionBuilder.MissingRadial(curves, DimensionKind.Aligned, part, none))
            .ToList();

        Assert.Equal(4, added.Count);
        Assert.DoesNotContain(added, d => d.Kind == DimensionKind.Aligned);
    }

    private static readonly Line Bottom = new(0, 0, 10, 0) { Id = Guid.NewGuid() };
    private static readonly Line Top = new(10, 6, 0, 6) { Id = Guid.NewGuid() };
    private static readonly Circle Hole = new(new Vector(4, 3), 1) { Id = Guid.NewGuid() };

    private static DrawingDimension Stored(DimensionAnchor anchor, Entity? to,
        double offset = 0) => new()
        {
            Kind = DimensionKind.Aligned,
            EntityId = Bottom.Id,
            Anchor = anchor,
            ToEntityId = to?.Id ?? Guid.Empty,
            Offset = offset,
        };

    [Theory]
    [InlineData(DimensionAnchor.Length, 10)]
    [InlineData(DimensionAnchor.Line, 6)]
    [InlineData(DimensionAnchor.Center, 3)]
    [InlineData(DimensionAnchor.TangentLeft, 4)]
    [InlineData(DimensionAnchor.TangentRight, 2)]
    public void A_stored_one_is_measured_from_the_entities_it_names(
        DimensionAnchor anchor, double value)
    {
        var to = anchor switch
        {
            DimensionAnchor.Length => null,
            DimensionAnchor.Line => Top,
            _ => (Entity)Hole,
        };

        var layout = DimensionBuilder.Layout([Bottom, Top, Hole], Stored(anchor, to));

        Assert.True(layout.IsValid, layout.Error);
        Assert.Equal(value, layout.Value, 12);
    }

    [Fact]
    public void A_stored_one_follows_the_geometry_and_keeps_its_place()
    {
        var stored = Stored(DimensionAnchor.Line, Top, offset: -2);
        var moved = new Line(10, 8, 0, 8) { Id = Top.Id };

        var layout = DimensionBuilder.Layout([Bottom, moved], stored);

        // Measured upward from the middle of the bottom edge, 2 to the right of it.
        Assert.Equal(8, layout.Value, 12);
        Assert.Equal(0, layout.LineStart.DistanceTo(new Vector(7, 0)), 12);
    }

    [Fact]
    public void A_stored_one_whose_line_or_target_is_not_cut_is_not_shown()
    {
        var stored = Stored(DimensionAnchor.Center, Hole);

        Assert.Equal(DimensionBuilder.NotCut, DimensionBuilder.Layout([Bottom], stored).Error);
        Assert.Equal(DimensionBuilder.NotCut, DimensionBuilder.Layout([Hole], stored).Error);
    }

    [Fact]
    public void A_target_that_no_longer_has_the_point_is_not_shown()
    {
        var line = new Line(0, 3, 5, 4) { Id = Hole.Id };

        var layout = DimensionBuilder.Layout([Bottom, line], Stored(DimensionAnchor.Center, Hole));

        Assert.Equal(LinearMeasure.NoSuchPoint, layout.Error);
    }

    [Theory]
    [InlineData(5, -2)]
    [InlineData(13, 1.5)]
    [InlineData(-4, 3)]
    public void A_placement_read_from_a_point_lays_out_the_same(double x, double y)
    {
        var point = new Vector(x, y);
        var length = LinearMeasure.Length(Bottom);
        var stored = Stored(DimensionAnchor.Length, null);
        (stored.Offset, stored.Along) = length.PlacementAt(point);

        var expected = DimensionBuilder.Aligned(length, point);
        var layout = DimensionBuilder.Layout([Bottom], stored);

        Assert.Equal(0, layout.LineStart.DistanceTo(expected.LineStart), 12);
        Assert.Equal(expected.OutsideLabel == null, layout.OutsideLabel == null);
        Assert.Equal(0, layout.LabelPoint.DistanceTo(expected.LabelPoint), 12);
    }
}
