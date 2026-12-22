using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.Dimensions;

public class LinearMeasureTests
{
    [Fact]
    public void Length_is_the_true_length_at_any_angle()
    {
        Assert.Equal(10, LinearMeasure.Length(new Line(2, 3, 12, 3)).Value, 12);
        Assert.Equal(7, LinearMeasure.Length(new Line(4, 9, 4, 2)).Value, 12);
        var diagonal = LinearMeasure.Length(new Line(1, 1, 4, 5));
        Assert.Equal(5, diagonal.Value, 12);
        Assert.Equal(0, diagonal.From.DistanceTo(new Vector(1, 1)), 12);
        Assert.Equal(0, diagonal.Direction.DistanceTo(new Vector(0.6, 0.8)), 12);
        Assert.Equal(LinearMeasure.NoLength, LinearMeasure.Length(new Line(1, 1, 1, 1)).Error);
    }

    [Fact]
    public void Non_parallel_lines_measure_the_shortest_gap_between_the_segments()
    {
        // A horizontal edge and an edge tilted 10 degrees whose nearest ends are 2.000 apart.
        var angle = Angle.ToRadians(10);
        var tilted = new Line(new Vector(12, 0),
            new Vector(12 + 10 * PortableMath.Cos(angle), 10 * PortableMath.Sin(angle)));

        var gap = LinearMeasure.Between(new Line(0, 0, 10, 0), tilted);

        Assert.True(gap.IsValid);
        Assert.Equal("2.000", gap.Value.ToString("0.000"));
        Assert.Equal(2, gap.Value, 12);
        Assert.Equal(0, gap.From.DistanceTo(new Vector(10, 0)), 12);
        Assert.Equal(0, gap.To.DistanceTo(new Vector(12, 0)), 12);
    }

    [Fact]
    public void A_gap_can_end_partway_along_the_other_segment()
    {
        // The vertical's lower end is 3 above the middle of the horizontal.
        var gap = LinearMeasure.Between(new Line(0, 0, 10, 0), new Line(5, 3, 7, 9));

        Assert.Equal(3, gap.Value, 12);
        Assert.Equal(0, gap.From.DistanceTo(new Vector(5, 0)), 12);
        Assert.Equal(0, gap.To.DistanceTo(new Vector(5, 3)), 12);
    }

    [Fact]
    public void Parallel_lines_with_no_overlap_measure_their_perpendicular_separation()
    {
        var first = new Line(0, 0, 10, 0);
        var second = new Line(15, 3, 25, 3);

        var separation = LinearMeasure.Between(first, second);

        Assert.Equal(3, separation.Value, 12);
        Assert.Same(first, separation.FromEdge);
        Assert.Same(second, separation.ToEdge);
        Assert.Equal(0, separation.Direction.DistanceTo(new Vector(0, 1)), 12);
    }

    [Fact]
    public void Vertical_and_diagonal_parallel_lines_measure_their_separation()
    {
        var vertical = LinearMeasure.Between(new Line(1, 0, 1, 5), new Line(5, 9, 5, 7));
        Assert.Equal(4, vertical.Value, 12);

        var diagonal = LinearMeasure.Between(new Line(0, 0, 3, 3), new Line(0, 2, 3, 5));
        Assert.Equal(System.Math.Sqrt(2), diagonal.Value, 12);
    }

    [Fact]
    public void Collinear_crossing_and_meeting_lines_are_refused()
    {
        Assert.Equal(LinearMeasure.Collinear,
            LinearMeasure.Between(new Line(0, 0, 10, 0), new Line(12, 0, 20, 0)).Error);
        Assert.Equal(LinearMeasure.Crossing,
            LinearMeasure.Between(new Line(0, 0, 10, 10), new Line(0, 10, 10, 0)).Error);
        // Edges meeting at a corner, or one ending on the other, touch: no gap either.
        Assert.Equal(LinearMeasure.Touching,
            LinearMeasure.Between(new Line(0, 0, 10, 0), new Line(0, 0, 0, 6)).Error);
        Assert.Equal(LinearMeasure.Touching,
            LinearMeasure.Between(new Line(0, 0, 10, 0), new Line(5, 0, 5, 6)).Error);
        Assert.Equal(
            "the lines meet: click a line that does not touch it, or empty space for its length",
            LinearMeasure.Touching);
    }

    [Fact]
    public void Only_linear_measure_builds_a_measurement()
    {
        var type = typeof(LinearMeasurement);
        Assert.Empty(type.GetConstructors());
        Assert.All(type.GetProperties(), p => Assert.False(p.SetMethod?.IsPublic ?? false));
    }

    [Fact]
    public void A_point_past_the_end_measures_to_the_line_extended()
    {
        // A 10.000 horizontal edge; a hole center 3.000 above it and 2.000 beyond its right end.
        var edge = new Line(0, 0, 10, 0);

        var distance = LinearMeasure.ToPoint(edge, new Vector(12, 3));

        Assert.Equal("3.000", distance.Value.ToString("0.000"));
        Assert.Equal(3, distance.Value, 12);
        Assert.Equal(0, distance.From.DistanceTo(new Vector(12, 0)), 12);
        Assert.Same(edge, distance.FromEdge);
        Assert.Null(distance.ToEdge);
    }

    [Fact]
    public void A_point_measures_square_to_a_diagonal_line_and_is_refused_on_it()
    {
        var line = new Line(0, 0, 4, 4);

        Assert.Equal(System.Math.Sqrt(2), LinearMeasure.ToPoint(line, new Vector(0, 2)).Value, 12);
        Assert.Equal(LinearMeasure.OnTheLine, LinearMeasure.ToPoint(line, new Vector(6, 6)).Error);
    }

    [Fact]
    public void A_circle_is_tangent_square_to_the_line_at_any_angle()
    {
        var tangents = LinearMeasure.TangentPoints(new Line(0, 0, 4, 4), new Circle(10, 0, 2));

        var offset = System.Math.Sqrt(2);
        Assert.Equal(2, tangents.Count);
        Assert.Contains(tangents, t => t.DistanceTo(new Vector(10 - offset, offset)) < 1e-12);
        Assert.Contains(tangents, t => t.DistanceTo(new Vector(10 + offset, -offset)) < 1e-12);
    }

    [Theory]
    [InlineData(false, 12)]
    [InlineData(true, 8)]
    public void An_arc_has_only_the_tangents_on_its_sweep(bool reversed, double x)
    {
        // From 300 to 60 degrees: through 0 counterclockwise, through 180 reversed.
        var arc = new Arc(new Vector(10, 0), 2, Angle.ToRadians(300), Angle.ToRadians(60),
            reversed);

        var tangent = Assert.Single(LinearMeasure.TangentPoints(new Line(0, 0, 0, 5), arc));

        Assert.Equal(0, tangent.DistanceTo(new Vector(x, 0)), 12);
    }

    [Fact]
    public void A_line_has_no_tangent_points() =>
        Assert.Empty(LinearMeasure.TangentPoints(new Line(0, 0, 0, 5), new Line(1, 0, 1, 5)));
}
