using OpenNest.CNC;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>At part spacing 0 neighbors share an edge: the leftover fill puts those edges on one
/// line, and rounding never makes its layout fail the layout check.</summary>
public class LeftoverFillZeroSpacingTests
{
    private static Program Outline(params (double X, double Y)[] corners)
    {
        var program = new Program();
        program.MoveTo(corners[0].X, corners[0].Y);
        foreach (var (x, y) in corners.Skip(1).Append(corners[0]))
            program.LineTo(x, y);
        return program;
    }

    private static Drawing Rectangle(double x, double y) =>
        new("rectangle", Outline((0, 0), (x, 0), (x, y), (0, y)));

    private static Drawing Triangle(double x, double y) =>
        new("triangle", Outline((0, 0), (x, 0), (0, y)));

    /// <summary>An L whose legs are 0.3 of its sides.</summary>
    private static Drawing Angle(double x, double y) => new("angle",
        Outline((0, 0), (x, 0), (x, y * 0.3), (x * 0.3, y * 0.3), (x * 0.3, y), (0, y)));

    private static Plate PlateWith(Size size, Drawing occupant, double edge = 0)
    {
        var plate = new Plate(size) { PartSpacing = 0, EdgeSpacing = new Spacing(edge, edge) };
        plate.Parts.Add(new Part(occupant, new Vector(edge, edge)));
        return plate;
    }

    /// <summary>A 12 x 24 sheet whose left half already holds a grid of tags.</summary>
    private static Plate HalfFullSheet(Drawing tag, double x, double y)
    {
        var plate = new Plate(12, 24) { PartSpacing = 0, EdgeSpacing = new Spacing(0, 0) };
        for (var column = 0; column < (int)(24 / x) / 2; column++)
            for (var row = 0; row < (int)(12 / y); row++)
                plate.Parts.Add(new Part(tag, new Vector(column * x, row * y)));
        return plate;
    }

    private static LeftoverFillResult Fill(Plate plate, Drawing filler, int quantity) =>
        PlateLeftoverFill.Run(new[] { plate },
            new[] { new NestItem { Drawing = filler, Quantity = quantity } },
            PlateFillService.DefaultStrategy, null, default);

    /// <summary>The gaps under 0.001 between facing box edges, overlaps included.</summary>
    private static List<double> Seams(IReadOnlyList<Part> parts)
    {
        var seams = new List<double>();
        var boxes = parts.Select(part => part.BoundingBox).ToList();
        foreach (var a in boxes)
        {
            foreach (var b in boxes.Where(b => !ReferenceEquals(a, b)))
            {
                if (System.Math.Min(a.Top, b.Top) - System.Math.Max(a.Bottom, b.Bottom) > 0.01)
                    seams.Add(System.Math.Abs(b.Left - a.Right));
                if (System.Math.Min(a.Right, b.Right) - System.Math.Max(a.Left, b.Left) > 0.01)
                    seams.Add(System.Math.Abs(b.Bottom - a.Top));
            }
        }
        return seams.Where(gap => gap < 0.001).ToList();
    }

    [Theory]
    [InlineData(1.88, 0.5, 50, 50)]
    [InlineData(1.88, 0.5, 400, 156)]
    [InlineData(1.09375, 0.53125, 50, 50)] // Off the 1e-4 grid.
    [InlineData(1.09375, 0.53125, 500, 264)]
    public void TagsBesideAHalfFullSheetShareTheirEdges(double x, double y, int quantity,
        int expected)
    {
        var tag = Rectangle(x, y);
        var plate = HalfFullSheet(tag, x, y);

        var result = Fill(plate, tag, quantity);

        var added = Assert.Single(result.Plates).Parts;
        Assert.Empty(result.Violations);
        Assert.Equal(expected, added.Count);
        var seams = Seams(plate.Parts.Concat(added).ToList());
        Assert.NotEmpty(seams);
        Assert.All(seams, gap => Assert.True(gap < 1e-9, $"{gap}"));
    }

    [Fact]
    public void PartsAlreadyOnThePlateDoNotMove()
    {
        var tag = Rectangle(1.88, 0.5);
        var plate = HalfFullSheet(tag, 1.88, 0.5);
        var before = plate.Parts.Select(part => (part, part.Location)).ToList();

        Fill(plate, tag, 50);

        Assert.Equal(before.Count, plate.Parts.Count);
        Assert.All(before.Zip(plate.Parts), pair =>
        {
            Assert.Same(pair.First.part, pair.Second);
            Assert.True(pair.First.Location.X.Equals(pair.Second.Location.X));
            Assert.True(pair.First.Location.Y.Equals(pair.Second.Location.Y));
        });
    }

    [Fact]
    public void TrianglesTouchingOnSlantedEdgesPassTheLayoutCheck()
    {
        var plate = PlateWith(new Size(12, 14), Angle(1.48, 7.35));

        var result = Fill(plate, Triangle(1.85, 1.45), 4);

        Assert.Empty(result.Violations);
        Assert.Equal(4, Assert.Single(result.Plates).Parts.Count);
    }

    [Fact]
    public void ATriangleTouchingAnOccupantsCornerPassesTheLayoutCheck()
    {
        var plate = PlateWith(new Size(10, 11), Angle(5.81, 4.43));

        var result = Fill(plate, Triangle(1.74, 8.58), 1);

        Assert.Empty(result.Violations);
        Assert.Single(Assert.Single(result.Plates).Parts);
    }
}
