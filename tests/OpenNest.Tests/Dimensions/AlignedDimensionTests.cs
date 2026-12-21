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
    public void The_converter_never_adds_or_shows_an_aligned_dimension()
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
        var stored = new DrawingDimension { Kind = DimensionKind.Aligned, Offset = 1 };
        Assert.Equal(DimensionBuilder.NotStored, DimensionBuilder.Layout(part, stored).Error);
    }
}
