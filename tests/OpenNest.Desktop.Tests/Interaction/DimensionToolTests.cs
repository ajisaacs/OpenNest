using System.Linq;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Desktop.Interaction;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Interaction;

public class DimensionToolTests
{
    private readonly Plate plate = Fixture();
    private readonly TestToolHost host;
    private readonly DimensionTool tool;

    public DimensionToolTests()
    {
        host = new TestToolHost(plate);
        tool = new DimensionTool(host);
        host.Tools.SetTool(tool);
    }

    /// <summary>
    /// A 100x100 sheet: a 10x6 block at (20, 20); a 10x1 bar at (20, 50) with a radius-0.5
    /// circle centered 2 beyond its right end and 3 above it, at (32, 53); a 10x10 plate at
    /// (60, 20) with a radius-2 corner arc centered at (68, 22); and a 10x10 square at (40, 20)
    /// in line with the block's bottom edge.
    /// </summary>
    private static Plate Fixture()
    {
        var plate = new Plate(new Size(100, 100));
        plate.Parts.Add(Rect(10, 6, 20, 20));
        plate.Parts.Add(Rect(10, 1, 20, 50));
        var circle = new Program();
        circle.Codes.Add(new RapidMove(new Vector(0.5, 0)));
        circle.Codes.Add(new ArcMove(new Vector(0.5, 0), new Vector(0, 0)));
        plate.Parts.Add(new Part(new Drawing("circle", circle), new Vector(32, 53)));
        var fillet = new Program();
        fillet.Codes.Add(new RapidMove(new Vector(0, 0)));
        fillet.Codes.Add(new LinearMove(new Vector(8, 0)));
        fillet.Codes.Add(new ArcMove(new Vector(10, 2), new Vector(8, 2), RotationType.CCW));
        fillet.Codes.Add(new LinearMove(new Vector(10, 10)));
        fillet.Codes.Add(new LinearMove(new Vector(0, 10)));
        fillet.Codes.Add(new LinearMove(new Vector(0, 0)));
        plate.Parts.Add(new Part(new Drawing("fillet", fillet), new Vector(60, 20)));
        plate.Parts.Add(Rect(10, 10, 40, 20));
        return plate;
    }

    private static Part Rect(double width, double height, double x, double y) =>
        new(new Drawing($"rect {width}x{height}", InteractionFixtures.Rect(width, height)),
            new Vector(x, y));

    private void Hover(double x, double y) => tool.PointerMoved(host.At(x, y, ToolButton.None));

    private DimensionLayout Last => tool.Placed[^1];

    [Fact]
    public void A_line_then_empty_space_places_its_length()
    {
        host.Click(25, 20);
        Assert.True(tool.IsBusy);
        Assert.Equal(DimensionTool.SecondHint, tool.Hint);

        // The length follows the pointer before the click.
        Hover(25, 14);
        Assert.Equal(10, tool.Preview.Value, 12);
        Assert.Equal(14, tool.Preview.LineStart.Y, 12);

        host.Click(25, 14);

        Assert.False(tool.IsBusy);
        Assert.Equal(DimensionKind.Aligned, Last.Kind);
        Assert.Equal("10.000", Last.DisplayText);
        Assert.Equal(14, Last.LineEnd.Y, 12);
        Hover(25, 8);
        Assert.Equal(DimensionTool.IdleHint, tool.Hint);
    }

    [Fact]
    public void A_line_then_a_second_line_measures_between_them()
    {
        host.Click(22, 20);
        host.Click(22, 26);

        Assert.Equal(DimensionTool.PlaceHint, tool.Hint);
        Hover(35, 23);
        Assert.Equal(6, tool.Preview.Value, 12);
        host.Click(35, 23);

        Assert.Equal("6.000", Last.DisplayText);
        Assert.Equal(35, Last.LineStart.X, 12);
        Assert.False(tool.IsBusy);
    }

    [Fact]
    public void A_line_then_a_center_past_its_end_measures_to_the_line_extended()
    {
        host.Click(23, 50);
        Hover(32.1, 53.1);
        Assert.Equal(DimensionSnapKind.Center, tool.HoverSnap?.Kind);
        Assert.Contains("center", tool.Hint);

        host.Click(32.1, 53.1);
        host.Click(32, 51.5);

        Assert.Equal("3.000", Last.DisplayText);
        // The extension line runs from the bar's end along its edge extended.
        Assert.Equal(0, Last.ExtensionStart.DistanceTo(new Vector(30, 50)), 12);
        Assert.Equal(0, Last.LineStart.DistanceTo(new Vector(32, 50)), 12);
    }

    [Fact]
    public void A_snap_point_beats_the_line_under_it()
    {
        host.Click(25, 20);

        Hover(25.3, 26.2);
        Assert.Equal(DimensionSnapKind.Midpoint, tool.HoverSnap?.Kind);
        Assert.Null(tool.HoverEntity);
        Assert.Contains("midpoint", tool.Hint);

        Hover(22, 26);
        Assert.Null(tool.HoverSnap);
        Assert.IsType<Line>(tool.HoverEntity);
        Assert.Contains("line", tool.Hint);
    }

    [Fact]
    public void A_circle_measures_its_diameter_and_an_arc_its_radius()
    {
        Hover(32.5, 53);
        Assert.Equal("click the circle", tool.Hint);
        host.Click(32.5, 53);
        host.Click(35, 56);

        Assert.Equal(DimensionKind.Diameter, Last.Kind);
        Assert.Equal("\u00D81.000", Last.DisplayText);

        host.Click(69.414, 20.586);
        host.Click(72, 18);

        Assert.Equal(DimensionKind.Radius, Last.Kind);
        Assert.Equal("R2.000", Last.DisplayText);
        Assert.Equal(0, Last.Center.DistanceTo(new Vector(68, 22)), 12);
        Assert.Equal(2, tool.Placed.Count);
    }

    // The circle's center is 3 above the bar's bottom edge and its radius 0.5.
    [Theory]
    [InlineData(32.05, 53.5, DimensionSnapKind.Tangent, "3.500")]
    [InlineData(32.05, 52.5, DimensionSnapKind.Tangent, "2.500")]
    [InlineData(32.1, 53, DimensionSnapKind.Center, "3.000")]
    public void A_line_then_a_circle_measures_to_the_nearest_tangent_or_center(
        double x, double y, DimensionSnapKind kind, string value)
    {
        host.Click(23, 50);
        Hover(x, y);
        Assert.Equal(kind, tool.HoverSnap?.Kind);

        host.Click(x, y);
        host.Click(35, 51.5);

        Assert.Equal(value, Last.DisplayText);
    }

    [Fact]
    public void A_circle_then_a_line_measures_between_them()
    {
        host.Click(32.5, 53);
        host.Click(23, 50);
        Assert.Equal(DimensionTool.PlaceHint, tool.Hint);
        host.Click(35, 51.5);

        Assert.Equal("3.000", Assert.Single(tool.Placed).DisplayText);
        Assert.False(tool.IsBusy);
    }

    // A 13.5 flange far larger than the snap distance: its outline is split between them.
    [Theory]
    [InlineData(20, "56.750")]
    [InlineData(160, "43.250")]
    [InlineData(80, "50.000")]
    public void The_sheet_edge_measures_to_whichever_point_of_a_large_circle_is_nearest(
        double degrees, string value)
    {
        var flange = new Program();
        flange.Codes.Add(new RapidMove(new Vector(6.75, 0)));
        flange.Codes.Add(new ArcMove(new Vector(6.75, 0), new Vector(0, 0)));
        plate.Parts.Add(new Part(new Drawing("flange", flange), new Vector(50, 80)));
        var angle = degrees * System.Math.PI / 180;
        var x = 50 + 6.75 * System.Math.Cos(angle);
        var y = 80 + 6.75 * System.Math.Sin(angle);

        host.Click(0, 70);
        host.Click(x, y);
        host.Click(30, 95);

        Assert.Equal(value, Last.DisplayText);
    }

    [Fact]
    public void A_placed_dimension_is_selected_and_dragged_by_its_line()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        Hover(22, 14.2);
        Assert.Equal(0, tool.HoverPlaced);
        Assert.Equal(DimensionTool.PlacedHint, tool.Hint);
        host.Drag(22, 14.2, 24, 10.2);

        Assert.Equal(0, tool.SelectedPlaced);
        Assert.False(tool.IsBusy);
        Assert.Equal(10, Last.LineStart.Y, 9);
        Assert.Equal("10.000", Last.DisplayText);
        Assert.Null(tool.First);
    }

    [Fact]
    public void A_value_is_dragged_out_past_the_end_of_its_line_and_back()
    {
        // Across the 1-high bar.
        host.Click(23, 50);
        host.Click(23, 51);
        host.Click(27, 50.5);
        Assert.Null(Last.OutsideLabel);

        host.Drag(27, 50.5, 27, 58);

        Assert.Equal(0, Last.LabelPoint.DistanceTo(new Vector(27, 58)), 9);
        Assert.Equal(50, Last.LineStart.Y, 9);
        Assert.Equal(51, Last.LineEnd.Y, 9);
        Assert.Equal("1.000", Last.DisplayText);

        // The run out to the value is part of the line.
        Hover(27, 54.5);
        Assert.Equal(0, tool.HoverPlaced);

        host.Drag(27, 58, 27, 50.6);
        Assert.Null(Last.OutsideLabel);
    }

    [Fact]
    public void A_click_only_selects_and_empty_space_deselects()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        host.Click(22, 14.2);
        Assert.Equal(0, tool.SelectedPlaced);
        Assert.Equal(14, Last.LineStart.Y, 12);

        host.Click(25, 5);
        Assert.Null(tool.SelectedPlaced);
        Assert.Single(tool.Placed);
    }

    [Fact]
    public void A_dragged_diameter_keeps_measuring_its_circle()
    {
        host.Click(32.5, 53);
        host.Click(36, 53);
        host.Drag(35, 53, 35, 57);

        Assert.Equal("\u00D81.000", Last.DisplayText);
        Assert.Equal(0, Last.LineEnd.DistanceTo(new Vector(36, 57)), 9);
    }

    [Fact]
    public void Escape_puts_a_dragged_dimension_back()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        tool.PointerPressed(host.At(22, 14));
        tool.PointerMoved(host.At(22, 9));
        Assert.Equal(9, Last.LineStart.Y, 9);

        host.Tools.Escape();

        Assert.Same(tool, host.Tools.Current);
        Assert.False(tool.IsDragging);
        Assert.Equal(14, Last.LineStart.Y, 9);
    }

    [Fact]
    public void A_drag_ends_when_the_release_was_missed()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        tool.PointerPressed(host.At(22, 14));
        Hover(22, 9);

        Assert.False(tool.IsDragging);
        Assert.Equal(14, Last.LineStart.Y, 9);
    }

    [Fact]
    public void Delete_removes_only_the_selected_dimension()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        host.Click(25, 20);
        host.Click(25, 10);
        Assert.False(tool.DeleteSelected());

        host.Click(22, 14);

        Assert.True(tool.DeleteSelected());
        Assert.Equal(10, Assert.Single(tool.Placed).LineStart.Y, 9);
        Assert.Null(tool.SelectedPlaced);
    }

    [Fact]
    public void A_radial_value_past_its_leader_is_picked_when_the_view_measures_it()
    {
        host.Click(32.5, 53);
        host.Click(36, 53);
        Hover(38, 53);
        Assert.Null(tool.HoverPlaced);

        tool.MeasureLabel = _ => (40, 16);
        Hover(38, 53);
        Assert.Equal(0, tool.HoverPlaced);
    }

    [Fact]
    public void A_placed_dimension_does_not_block_the_second_pick()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        host.Click(20, 23.8);
        host.Click(25, 14);

        Assert.Equal(2, tool.Placed.Count);
        Assert.Equal("6.000", Last.DisplayText);
        Assert.Null(tool.SelectedPlaced);
    }

    [Fact]
    public void Collinear_and_meeting_lines_are_refused_in_the_hint()
    {
        host.Click(25, 20);
        host.Click(42, 20);

        Assert.Equal(LinearMeasure.Collinear, tool.Hint);
        Assert.Empty(tool.Placed);
        Assert.NotNull(tool.First);

        // The block's left edge meets its bottom edge at the corner.
        host.Click(20, 24.5);

        Assert.Equal(LinearMeasure.Touching, tool.Hint);
        Assert.Empty(tool.Placed);
    }

    [Fact]
    public void Escape_cancels_a_pick_then_ends_the_tool_and_clears_the_dimensions()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        host.Click(22, 20);

        host.Tools.Escape();

        Assert.Same(tool, host.Tools.Current);
        Assert.False(tool.IsBusy);
        Assert.Single(tool.Placed);

        host.Tools.Escape();

        Assert.IsType<SelectTool>(host.Tools.Current);
        Assert.Empty(tool.Placed);
    }

    [Fact]
    public void Another_plate_ends_the_tool_and_clears_the_dimensions()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        host.Plate = new Plate(new Size(50, 50));
        host.Tools.OnPlateChanged();

        Assert.IsType<SelectTool>(host.Tools.Current);
        Assert.Empty(tool.Placed);
    }

    [Fact]
    public void Adding_or_removing_a_part_clears_the_dimensions_and_rereads_the_plate()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        plate.Parts.Add(Rect(5, 5, 80, 80));

        Assert.Empty(tool.Placed);
        Assert.Same(tool, host.Tools.Current);
        Assert.NotNull(tool.Targets.EntityAt(new Vector(82, 80), 0.1));

        host.Click(25, 20);
        host.Click(25, 14);
        plate.Parts.RemoveAt(plate.Parts.Count - 1);

        Assert.Empty(tool.Placed);
        Assert.Null(tool.Targets.EntityAt(new Vector(82, 80), 0.1));
    }

    [Fact]
    public void A_resumed_tool_picks_a_part_added_while_it_was_paused()
    {
        tool.Deactivate();
        plate.Parts.Add(Rect(5, 5, 80, 80));
        tool.Activate();

        Hover(82, 80);

        Assert.IsType<Line>(tool.HoverEntity);
        Assert.Equal(80, ((Line)tool.HoverEntity).StartPoint.Y, 9);
    }

    [Fact]
    public void Moving_a_part_in_place_rereads_its_edges_and_clears_the_dimensions()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        Hover(25, 20);
        Assert.NotNull(tool.HoverEntity);

        plate.Parts[0].Offset(50, 50);
        Hover(25, 20);

        Assert.Null(tool.HoverEntity);
        Assert.Empty(tool.Placed);
        Hover(75, 70);
        Assert.Equal(70, Assert.IsType<Line>(tool.HoverEntity).StartPoint.Y, 9);
    }

    [Fact]
    public void Reordering_the_parts_clears_the_dimensions()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        plate.Parts.Reorder(Enumerable.Reverse(plate.Parts).ToList());

        Assert.Empty(tool.Placed);
    }

    [Fact]
    public void Replacing_a_part_clears_the_dimensions_and_rereads_the_plate()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        plate.Parts[4] = Rect(5, 5, 80, 80);

        Assert.Empty(tool.Placed);
        Hover(82, 80);
        Assert.Equal(80, Assert.IsType<Line>(tool.HoverEntity).StartPoint.Y, 9);
    }

    [Fact]
    public void Rotating_a_part_in_place_clears_the_dimensions()
    {
        host.Click(25, 20);
        host.Click(25, 14);

        // A quarter turn about the square's own corner: its location and program stay the
        // same objects, so only its rotation tells the tool to reread it.
        plate.Parts[4].Rotate(System.Math.PI / 2, plate.Parts[4].Location);
        Hover(35, 20);

        Assert.Empty(tool.Placed);
        Assert.IsType<Line>(tool.HoverEntity);
    }

    [Fact]
    public void Rebuilding_a_cut_off_clears_the_dimensions_and_rereads_its_line()
    {
        plate.CutOffs.Add(new CutOff(new Vector(90, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());
        Hover(90, 95);
        Assert.IsType<Line>(tool.HoverEntity);
        host.Click(25, 20);
        host.Click(25, 14);

        plate.CutOffs[0].Position = new Vector(80, 0);
        plate.RegenerateCutOffs(new CutOffSettings());
        Hover(80, 95);

        Assert.Empty(tool.Placed);
        Assert.IsType<Line>(tool.HoverEntity);
    }

    [Fact]
    public void Undo_step_removes_the_last_dimension()
    {
        host.Click(25, 20);
        host.Click(25, 14);
        host.Click(32.5, 53);
        host.Click(35, 56);

        Assert.True(tool.TryUndoStep());
        Assert.Equal(DimensionKind.Aligned, Assert.Single(tool.Placed).Kind);
        Assert.True(tool.TryUndoStep());
        Assert.False(tool.TryUndoStep());
    }

    [Fact]
    public void A_whole_session_changes_nothing_on_the_plate_or_in_the_history()
    {
        var recorder = host.RecordHistory();
        var before = Fingerprint(plate);

        host.Click(22, 20);
        host.Click(22, 26);
        host.Click(35, 23);
        host.Click(23, 50);
        host.Click(32.1, 53.1);
        host.Click(32, 51.5);
        host.Click(69.414, 20.586);
        host.Click(72, 18);
        tool.TryUndoStep();
        host.Tools.Escape();

        Assert.Equal(before, Fingerprint(plate));
        Assert.Equal(0, recorder.History.UndoCount);
        Assert.Empty(host.ChangeLabels);
    }

    private static string Fingerprint(Plate plate) =>
        string.Join(";", plate.Parts.Select(p =>
            $"{p.BaseDrawing.Name}@{p.Location.X:R},{p.Location.Y:R}/{p.Rotation:R}"
            + $"/{p.Program.Codes.Count}"))
        + $"|{plate.CutOffs.Count}";
}
