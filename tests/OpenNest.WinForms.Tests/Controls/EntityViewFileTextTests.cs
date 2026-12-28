using System.Drawing;
using System.Drawing.Imaging;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Dimensions;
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

    // CAD starts each line five thirds of the height below the last.
    [Theory]
    [InlineData(StringAlignment.Near, 0, -5 / 3.0)]
    [InlineData(StringAlignment.Center, 5 / 6.0, -5 / 6.0)]
    [InlineData(StringAlignment.Far, 5 / 3.0, 0)]
    public void EachLineOfAText_IsDrawnBelowTheLast(
        StringAlignment vertical, double firstUp, double secondUp) => ArchUnitsTests.RunSta(() =>
    {
        Vector Center(string value)
        {
            var text = new CadText
            {
                Position = Middle,
                Value = value,
                Height = 1,
                VAlign = vertical,
            };
            return CenterOfWhatIsAdded(view => view.Texts = [text]);
        }

        var alone = Center("MM");

        AssertNear(new Vector(alone.X, alone.Y + firstUp), Center("MM\n"));
        AssertNear(new Vector(alone.X, alone.Y + secondUp), Center("\nMM"));
    });

    [Fact]
    public void RemarkOnADimension_FollowsItsLastLine() => ArchUnitsTests.RunSta(() =>
    {
        var text = new CadText { Position = new Vector(2, 7), Value = "5.00\nTYP", Height = 0.5 };
        using var view = SheetView();

        var remark = PixelsAdded(v => v.FileDimensions = [Checked("5.00", 1, text)])
            .Select(p => view.PointControlToWorld(p.Place))
            .Where(p => p.X > 4 && p.Y > 4)
            .ToList();

        // The second line starts 5/6 below the first, which is at 7.
        Assert.NotEmpty(remark);
        Assert.InRange(remark.Average(p => p.Y), 5.4, 6.17);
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

    [Theory]
    [InlineData("4.00", 1, 110, 190, 255)]
    [InlineData("5.00", 1, 255, 95, 85)]
    [InlineData("5.00 NTS", 1, 255, 150, 50)]
    [InlineData("8.00", 2, 255, 150, 50)]
    public void FileDimension_IsDrawnInTheColorOfItsResult(
        string typed, double scale, int red, int green, int blue) => ArchUnitsTests.RunSta(() =>
    {
        var added = PixelsAdded(view => view.FileDimensions = [Checked(typed, scale)]);

        Assert.Contains(Color.FromArgb(red, green, blue), added.Select(p => p.Color));
    });

    [Fact]
    public void FileDimensionNotVerified_IsGray() => ArchUnitsTests.RunSta(() =>
    {
        var neverChecked = new FileDimension { Lines = Checked("4.00", 1).Lines };
        foreach (var dimension in new[] { Checked("SEE NOTE", 1), neverChecked })
        {
            var added = PixelsAdded(view => view.FileDimensions = [dimension]);
            Assert.All(added, p => Assert.InRange(p.Color.B - p.Color.R, 0, 20));
        }
    });

    [Fact]
    public void DifferingFileDimension_SaysWhatIsMeasured() => ArchUnitsTests.RunSta(() =>
    {
        int Width(string typed)
        {
            var text = new CadText { Position = new Vector(4, 5), Value = "5.00", Height = 0.5 };
            var dimension = Checked(typed, 1, text);
            var columns = PixelsAdded(view => view.FileDimensions = [dimension])
                .Select(p => p.Place.X)
                .ToList();
            return columns.Max() - columns.Min();
        }

        Assert.True(Width("5.00") > 1.5 * Width("4.00"));
    });

    // The dimensioned strip is 4 high and broken half way along.
    [Fact]
    public void FileDimensionAcrossAShortenedView_IsOrange() => ArchUnitsTests.RunSta(() =>
    {
        Vector[] kinked = [new(6, 0), new(6, 1.7), new(6.3, 1.9), new(5.7, 2.1), new(6, 4)];
        var geometry = new List<Entity>
        {
            new Line(0, 0, 6, 0), new Line(0, 4, 6, 4),
            new Line(6.5, 0, 12, 0), new Line(6.5, 4, 12, 4),
        };
        foreach (var dx in new[] { 0, 0.5 })
            for (var i = 1; i < kinked.Length; i++)
                geometry.Add(new Line(
                    new Vector(kinked[i - 1].X + dx, kinked[i - 1].Y),
                    new Vector(kinked[i].X + dx, kinked[i].Y)));
        var source = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            Second = new Vector(12, 0),
            Text = "70.25",
        };
        var dimension = new FileDimension
        {
            Finding = Assert.Single(DimensionCheck.Run([source], geometry).Findings),
            Lines = [new Line(new Vector(1, 2), new Vector(5, 2))],
        };

        var added = PixelsAdded(view => view.FileDimensions = [dimension]);

        Assert.Equal(DimensionStatus.Shortened, dimension.Finding.Status);
        Assert.Contains(Color.FromArgb(255, 150, 50), added.Select(p => p.Color));
    });

    [Fact]
    public void CheckedFinding_DrawsItsDimensionHeavier() => ArchUnitsTests.RunSta(() =>
    {
        var dimension = Checked("4.00", 1);
        var plain = PixelsAdded(view => view.FileDimensions = [dimension]).Count;
        var marked = PixelsAdded(view =>
        {
            view.FileDimensions = [dimension];
            view.CheckedFinding = dimension.Finding;
        }).Count;

        Assert.True(marked > 1.5 * plain, $"{marked} pixels marked, {plain} plain.");
    });

    // A dimension typed over a line 4 long, drawn as one line away from the sheet's own.
    private static FileDimension Checked(string typed, double scale, params CadText[] texts)
    {
        var measured = new Line(new Vector(1, 3), new Vector(5, 3));
        var source = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = measured.StartPoint,
            Second = measured.EndPoint,
            Text = typed,
            Scale = scale,
        };
        return new FileDimension
        {
            Finding = Assert.Single(DimensionCheck.Run([source], [measured]).Findings),
            Lines = [new Line(new Vector(1, 2), new Vector(5, 2))],
            Texts = [.. texts],
        };
    }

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
        var added = PixelsAdded(add);
        using var view = SheetView();
        return view.PointControlToWorld(
            new Point((int)added.Average(p => p.Place.X), (int)added.Average(p => p.Place.Y)));
    }

    private static List<(Point Place, Color Color)> PixelsAdded(Action<EntityView> add)
    {
        using var view = SheetView();
        using var before = Picture(view);
        add(view);
        using var after = Picture(view);

        var added = new List<(Point, Color)>();
        for (var row = 0; row < ViewSize; row++)
            for (var column = 0; column < ViewSize; column++)
            {
                var color = after.GetPixel(column, row);
                if (before.GetPixel(column, row) != color)
                    added.Add((new Point(column, row), color));
            }
        Assert.NotEmpty(added);
        return added;
    }

    private static Bitmap Picture(EntityView view)
    {
        var picture = new Bitmap(ViewSize, ViewSize, PixelFormat.Format32bppArgb);
        view.DrawToBitmap(picture, new Rectangle(0, 0, ViewSize, ViewSize));
        return picture;
    }
}
