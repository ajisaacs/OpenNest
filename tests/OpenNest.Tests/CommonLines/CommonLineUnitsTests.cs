using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.Geometry;

namespace OpenNest.Tests.CommonLines;

/// <summary>
/// Common-line tolerances follow the nest's units: a millimeter nest holds shared edges to the
/// same physical gap tolerance and shortest span as an inch nest, not to the inch numbers.
/// </summary>
public class CommonLineUnitsTests
{
    private const double Kerf = 0.3;
    private const double Width = 100;
    private const double Height = 50;

    [Fact]
    public void Groups_FollowTheirNestsUnits_WhenAddedAndWhenChanged()
    {
        var nest = new Nest { Units = Units.Millimeters };
        var plate = nest.CreatePlate();
        var a = Rectangle(0, 0);
        var b = Rectangle(Width + Kerf, 0);
        plate.Parts.Add(a);
        plate.Parts.Add(b);

        var group = plate.JoinCommonLine(new[] { a, b }, Kerf);

        Assert.Equal(Units.Millimeters, plate.Units);
        Assert.Equal(Units.Millimeters, group.Units);
        Assert.Equal(Units.Millimeters, plate.CopyLayout().CommonLines.Single().Units);
        nest.Units = Units.Inches;
        Assert.Equal(Units.Inches, group.Units);
    }

    [Fact]
    public void Millimeters_GapOffTheKerfByAFewMicrons_StillShares()
    {
        // 0.005 mm off the kerf: inside the 0.0127 mm (0.0005 in) tolerance, outside 0.0005 mm.
        var (plate, group) = Joined(Units.Millimeters, Width + Kerf + 0.005, 0);

        Assert.True(CommonLineGeometry.Check(group).IsIntact);
        plate.Units = Units.Inches;
        Assert.False(CommonLineGeometry.Check(group).IsIntact);
    }

    [Fact]
    public void Millimeters_OverlapShorterThanAQuarterInch_DoesNotShare()
    {
        // 3 mm of overlap: longer than 0.25, shorter than 6.35 mm (0.25 in).
        var (plate, group) = Joined(Units.Millimeters, Width + Kerf, Height - 3);

        Assert.False(CommonLineGeometry.Check(group).IsIntact);
        plate.Units = Units.Inches;
        Assert.True(CommonLineGeometry.Check(group).IsIntact);
    }

    [Fact]
    public void Millimeters_JoinLinesUpCornersAFewMillimetersOff()
    {
        // 3 mm along the edge is nearly aligned in a millimeter nest.
        var nest = new Nest { Units = Units.Millimeters };
        var plate = nest.CreatePlate();
        plate.Size = new Size(1500, 3000);
        plate.PartSpacing = 5;
        var a = Rectangle(10, 10);
        var b = Rectangle(10 + Width + 8, 13);
        plate.Parts.Add(a);
        plate.Parts.Add(b);

        var result = CommonLineJoiner.Join(plate, new[] { a, b }, Kerf, 25.4);

        Assert.True(result.Succeeded, result.Failure);
        Assert.Equal(0, b.Location.DistanceTo(new Vector(10 + Width + Kerf, 10)), 9);
        Assert.Equal(Units.Millimeters, result.Group.Units);
    }

    [Fact]
    public void Millimeters_JoiningOntoAGroupThatNoLongerShares_IsRefused()
    {
        // b and d overlap by 3 mm: under the 6.35 mm shortest span, so their group is broken.
        var nest = new Nest { Units = Units.Millimeters };
        var plate = nest.CreatePlate();
        plate.Size = new Size(1500, 3000);
        var a = Rectangle(10, 10);
        var b = Rectangle(10 + Width + 8, 10);
        var d = Rectangle(10 + 2 * Width + 8 + Kerf, 10 + Height - 3);
        plate.Parts.Add(a);
        plate.Parts.Add(b);
        plate.Parts.Add(d);
        plate.JoinCommonLine(new[] { b, d }, Kerf);

        var result = CommonLineJoiner.Join(plate, new[] { a, b }, Kerf, 25.4);

        Assert.False(result.Succeeded);
        Assert.Contains("no longer shares", result.Failure);
        Assert.Equal(10 + Width + 8, b.Location.X, 9);
    }

    private static (Plate Plate, CommonLineGroup Group) Joined(Units units, double x, double y)
    {
        var nest = new Nest { Units = units };
        var plate = nest.CreatePlate();
        plate.Size = new Size(1500, 3000);
        var a = Rectangle(0, 0);
        var b = Rectangle(x, y);
        plate.Parts.Add(a);
        plate.Parts.Add(b);
        return (plate, plate.JoinCommonLine(new[] { a, b }, Kerf));
    }

    private static Part Rectangle(double x, double y)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(Width, 0));
        program.Codes.Add(new LinearMove(Width, Height));
        program.Codes.Add(new LinearMove(0, Height));
        program.Codes.Add(new LinearMove(0, 0));
        var part = new Part(new Drawing("PLATE", program));
        part.Offset(x, y);
        return part;
    }
}
