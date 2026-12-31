using System.Drawing;
using OpenNest.CNC;
using OpenNest.Controls;
using OpenNest.Geometry;
using Size = System.Drawing.Size;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>The plate view's tag for the way up a tread plate sheet lies.</summary>
public class TreadSideTagTests
{
    private static readonly SizeF TagSize = new(90, 26);

    private static PlateView NewView(TreadSide side)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(10, 0));
        program.Codes.Add(new LinearMove(10, 5));
        program.Codes.Add(new LinearMove(0, 0));
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("PT01", program) { TreadSide = side }, new Vector(5, 5)));
        var view = new PlateView { Size = new Size(800, 500), Plate = plate };
        view.ZoomToFit();
        return view;
    }

    private static RectangleF TagInControl(PlateView view)
    {
        var bounds = TreadSideTag.Bounds(view, view.Plate, TagSize);
        return new RectangleF(view.PointGraphToControl(bounds.Location), bounds.Size);
    }

    [Fact]
    public void Bounds_SitAboveThePlatesUpperLeftCornerWhenThereIsRoom() => RunSta(() =>
    {
        using var view = NewView(TreadSide.Up);
        view.ZoomToControlPoint(new Point(view.Width / 2, view.Height / 2), 0.5f);

        var bounds = TreadSideTag.Bounds(view, view.Plate, TagSize);
        var corner = view.PointWorldToGraph(0, 48);

        Assert.Equal(corner.X, bounds.X, 1f);
        Assert.True(bounds.Bottom < corner.Y, "above the plate");
    });

    [Fact]
    public void Bounds_StayInsideTheViewWhenZoomedIn() => RunSta(() =>
    {
        using var view = NewView(TreadSide.Up);
        view.ZoomToControlPoint(new Point(view.Width / 2, view.Height / 2), 4f);

        var bounds = TagInControl(view);

        Assert.True(bounds.X >= 0 && bounds.Y >= 0, bounds.ToString());
        Assert.True(bounds.Right <= view.Width && bounds.Bottom <= view.Height, bounds.ToString());
    });

    [Theory]
    [InlineData("Floor Plate", true)]
    [InlineData("A36", false)]
    public void TheTag_IsDrawnForTreadPlateOnly(string grade, bool expected) => RunSta(() =>
    {
        using var view = NewView(TreadSide.Up);
        using var plain = Draw(view);
        var nest = new Nest { Material = new Material("Mild Steel", grade) };
        view.SheetNest = () => nest;
        using var tagged = Draw(view);

        Assert.Equal(expected, Differs(plain, tagged));
    });

    // A window made off an STA thread can hang the whole run.
    private static void RunSta(Action test) =>
        StaTestThread.Run(test, TimeSpan.FromSeconds(30), "Tread side tag test timed out.");

    private static Bitmap Draw(PlateView view)
    {
        var image = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(image, new Rectangle(Point.Empty, view.Size));
        return image;
    }

    private static bool Differs(Bitmap a, Bitmap b)
    {
        for (var y = 0; y < a.Height; y++)
            for (var x = 0; x < a.Width; x++)
                if (a.GetPixel(x, y) != b.GetPixel(x, y))
                    return true;
        return false;
    }
}
