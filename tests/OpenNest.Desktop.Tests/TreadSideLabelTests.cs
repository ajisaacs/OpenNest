using OpenNest.CNC;
using OpenNest.Desktop.Rendering;

namespace OpenNest.Desktop.Tests;

/// <summary>The plate view's tread label remembers what is slow to find, never what was edited.</summary>
public class TreadSideLabelTests
{
    private const string NotSet = "TREAD SIDE NOT SET";

    private static Program Polygon(params (double X, double Y)[] corners)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(corners[^1].X, corners[^1].Y));
        foreach (var (x, y) in corners)
            program.Codes.Add(new LinearMove(x, y));
        return program;
    }

    private static Program Rectangle() => Polygon((4, 0), (4, 2), (0, 2), (0, 0));

    // The same number of moves as the rectangle, with no line of symmetry.
    private static Program Skewed() => Polygon((4, 0), (3, 2), (0, 1), (0, 0));

    [Fact]
    public void AnEdit_IsSeenAtOnce()
    {
        var drawing = new Drawing("PT01", Rectangle());
        var nest = new Nest { Material = new Material("Mild Steel", "Floor Plate") };
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(drawing));
        var label = new TreadSideLabel();
        Assert.Null(label.For(nest, plate));

        drawing.SetFormed(true);
        Assert.Equal(NotSet, label.For(nest, plate));
        drawing.SetFormed(false);
        Assert.Null(label.For(nest, plate));

        drawing.Program = Skewed();
        Assert.Equal(NotSet, label.For(nest, plate));
        drawing.TreadSide = TreadSide.Down;
        Assert.Equal("TREAD DOWN", label.For(nest, plate));

        nest.Material = new Material("Mild Steel", "A36");
        Assert.Null(label.For(nest, plate));
        Assert.Null(label.For(null, plate));
        Assert.Null(label.For(nest, null));
    }
}
