using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// The CAD Converter's view draws a file's texts and dimensions where, and turned the way, CAD
/// does. The sheet is 10 x 10 with everything placed around its middle.
/// </summary>
public class EntityViewFileTextTests
{
    private const int ViewSize = 500;
    private static readonly Vector Middle = new(5, 5);

    // Left-aligned text sitting on its position reads away from it, in the direction it is turned.
    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(90, 0, 1)]
    [InlineData(180, -1, 0)]
    [InlineData(270, 0, -1)]
    [InlineData(45, 1, 1)]
    public void Text_IsTurnedCounterclockwise_AsInCad(double degrees, int right, int up) =>
        ArchUnitsTests.RunSta(() =>
        {
            var text = new CadText
            {
                Position = Middle,
                Value = "MMMMMM",
                Height = 0.5,
                Rotation = OpenNest.Math.Angle.ToRadians(degrees),
                VAlign = StringAlignment.Center,
            };

            var drawn = CenterOfWhatIsAdded(view => view.Texts = [text]);

            Assert.Equal(right, Side(drawn.X - Middle.X));
            Assert.Equal(up, Side(drawn.Y - Middle.Y));
        });

    [Fact]
    public void FileDimension_DrawsItsLinesArrowheadsAndValue() => ArchUnitsTests.RunSta(() =>
    {
        var lines = new FileDimension { Lines = [new Line(new Vector(2, 8), new Vector(4, 8))] };
        var arrowhead = new FileDimension
        {
            Fills = [[new Vector(7, 8), new Vector(8, 8.4), new Vector(8, 7.6)]],
        };
        var value = new FileDimension
        {
            Texts =
            [
                new CadText
                {
                    Position = new Vector(3, 2),
                    Value = "2.76",
                    Height = 0.5,
                    HAlign = StringAlignment.Center,
                    VAlign = StringAlignment.Center,
                },
            ],
        };

        AssertNear(new Vector(3, 8), CenterOfWhatIsAdded(view => view.FileDimensions = [lines]));
        AssertNear(
            new Vector(7.67, 8), CenterOfWhatIsAdded(view => view.FileDimensions = [arrowhead]));
        AssertNear(new Vector(3, 2), CenterOfWhatIsAdded(view => view.FileDimensions = [value]));
    });

    [Fact]
    public void ZoomToFit_ShowsTheFilesDimensionsOutsideThePart() => ArchUnitsTests.RunSta(() =>
    {
        using var view = SheetView();
        view.FileDimensions =
        [
            new FileDimension { Lines = [new Line(new Vector(0, -4), new Vector(10, -4))] },
        ];

        view.ZoomToFit();

        var end = view.PointWorldToControl(new Vector(10, -4));
        Assert.True(view.ClientRectangle.Contains(end), $"The line ends at {end}.");
    });

    private static void AssertNear(Vector expected, Vector actual) =>
        Assert.True(expected.DistanceTo(actual) < 0.2, $"Drawn around {actual}, not {expected}.");

    private static int Side(double offset) =>
        System.Math.Abs(offset) < 0.2 ? 0 : System.Math.Sign(offset);

    private static EntityView SheetView()
    {
        var view = new EntityView { Size = new System.Drawing.Size(ViewSize, ViewSize) };
        view.Entities.Add(new Line(new Vector(0, 0), new Vector(10, 0)));
        view.Entities.Add(new Line(new Vector(0, 10), new Vector(10, 10)));
        view.CreateControl();
        view.ZoomToFit();
        return view;
    }

    // Where in the drawing the pixels lie that only appear once something is added.
    private static Vector CenterOfWhatIsAdded(Action<EntityView> add)
    {
        using var view = SheetView();
        using var before = Picture(view);
        add(view);
        using var after = Picture(view);

        double x = 0, y = 0, count = 0;
        for (var row = 0; row < ViewSize; row++)
            for (var column = 0; column < ViewSize; column++)
            {
                if (before.GetPixel(column, row) == after.GetPixel(column, row))
                    continue;
                x += column;
                y += row;
                count++;
            }
        Assert.True(count > 0, "Nothing was drawn.");
        return view.PointControlToWorld(new Point((int)(x / count), (int)(y / count)));
    }

    private static Bitmap Picture(EntityView view)
    {
        var picture = new Bitmap(ViewSize, ViewSize, PixelFormat.Format32bppArgb);
        view.DrawToBitmap(picture, new Rectangle(0, 0, ViewSize, ViewSize));
        return picture;
    }
}
