using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;

namespace OpenNest.Tests.CNC;

/// <summary>
/// The plates every post writes a program for: those with a part to cut, in nest order.
/// </summary>
public class PostedPlatesTests
{
    private static readonly Drawing Square = new("SYN-01", SquareProgram());

    [Fact]
    public void Of_KeepsThePlatesWithAPartToCut_InNestOrder()
    {
        var nest = new Nest("N26-0001");
        var first = PlateWith(new Part(Square, new Vector(1, 1)));
        var empty = PlateWith();
        var shownOnly = PlateWith(new Part(Square, new Vector(1, 1)) { DisplayOnly = true });
        var mixed = PlateWith(
            new Part(Square, new Vector(1, 1)) { DisplayOnly = true },
            new Part(Square, new Vector(9, 9)));
        foreach (var plate in new[] { first, empty, shownOnly, mixed })
            nest.Plates.Add(plate);

        Assert.Equal(new[] { first, mixed }, PostedPlates.Of(nest));
    }

    [Fact]
    public void Of_GivesNoPlatesForANestWithNothingToCut()
    {
        var nest = new Nest("N26-0001");
        nest.Plates.Add(PlateWith());

        Assert.Empty(PostedPlates.Of(nest));
    }

    [Fact]
    public void Of_RefusesANullNest()
    {
        var thrown = Assert.Throws<ArgumentNullException>(() => PostedPlates.Of(null));

        Assert.Equal("nest", thrown.ParamName);
    }

    private static Plate PlateWith(params Part[] parts)
    {
        var plate = new Plate(48, 96) { Quantity = 1 };
        foreach (var part in parts)
            plate.Parts.Add(part);
        return plate;
    }

    private static Program SquareProgram()
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(2, 0));
        program.Codes.Add(new LinearMove(2, 2));
        program.Codes.Add(new LinearMove(0, 2));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }
}
