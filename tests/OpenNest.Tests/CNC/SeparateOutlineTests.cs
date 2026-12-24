using System.Text;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.Posting;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;
using OpenNest.Posts.Cincinnati;
using OpenNest.Tests.CuttingPlanning;

namespace OpenNest.Tests.CNC;

/// <summary>
/// The kerf side of drawings with more than one outside, and of supplied blanks, whose outside is
/// never cut: every contour's kerf must fall in the scrap whichever way it runs.
/// </summary>
public class SeparateOutlineTests
{
    private static readonly CutParameters Parameters = new() { Feedrate = 100, HoleFeedrate = 50, RapidTravelRate = 600, Units = Units.Inches };

    private static void AddLoop(Program program, bool clockwise, params Vector[] corners)
    {
        var points = clockwise ? corners : corners.Reverse().ToArray();
        program.Codes.Add(new RapidMove(points[0]));
        foreach (var point in points.Skip(1).Append(points[0]))
            program.Codes.Add(new LinearMove(point) { Layer = LayerType.Cut });
    }

    // Corners clockwise from the lower left.
    private static Vector[] Rectangle(double x, double y, double width, double height) =>
        [new(x, y), new(x, y + height), new(x + width, y + height), new(x + width, y)];

    private static void AddCircle(Program program, Vector center, double radius)
    {
        var start = new Vector(center.X + radius, center.Y);
        program.Codes.Add(new RapidMove(start));
        program.Codes.Add(new ArcMove(start, center, RotationType.CCW) { Layer = LayerType.Cut });
    }

    private static Plate PlateWith(Program program)
    {
        var plate = new Plate(new Size(60, 120));
        plate.Parts.Add(new Part(new Drawing("shapes", program), Vector.Zero));
        return plate;
    }

    // Outside flags as the posts and the simulator each see them, contour by contour.
    private static void AssertOutsides(Program program, params bool[] expected)
    {
        var plate = PlateWith(program);
        var contours = PostContours.Extract(plate.Parts[0]);
        Assert.Equal(expected, contours.Select(c => c.IsPerimeter));
        foreach (var contour in contours)
        {
            var clockwise = ContourWinding.SignedArea(contour) < 0;
            Assert.Equal(clockwise == contour.IsPerimeter ? KerfType.Left : KerfType.Right, contour.Kerf);
        }

        var simulated = CutSimulation.Build(plate, Parameters).Steps
            .Where(s => s.Kind == CutSimulationStepKind.Cut)
            .GroupBy(s => s.ContourIndex)
            .Select(g => !g.First().IsHole);
        Assert.Equal(expected, simulated);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)] // as import winds everything but the largest outline
    public void TwoSeparateOutlines_AreBothOutsides_AndEachKeepsItsHole(bool secondClockwise)
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, clockwise: false, Rectangle(2, 2, 2, 2));
        AddLoop(program, clockwise: true, Rectangle(0, 0, 10, 10));
        AddLoop(program, clockwise: false, Rectangle(22, 2, 1, 1));
        AddLoop(program, secondClockwise, Rectangle(20, 0, 6, 6));

        AssertOutsides(program, false, true, false, true);
    }

    [Fact]
    public void AnOutlineInTheNotchOfAnother_IsAnOutside()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, clockwise: true,
            new(0, 0), new(0, 20), new(4, 20), new(4, 4), new(20, 4), new(20, 0));
        AddLoop(program, clockwise: false, Rectangle(8, 8, 5, 5));

        AssertOutsides(program, true, true);
    }

    [Fact]
    public void ASmallHoleAgainstALargeRoundEdge_StaysAHole()
    {
        var program = new Program(Mode.Absolute);
        for (var i = 0; i < 24; i++)
        {
            var angle = i * System.Math.PI / 12 + 0.13;
            AddCircle(program, new Vector(30 + 29.8 * System.Math.Cos(angle), 30 + 29.8 * System.Math.Sin(angle)), 0.1);
        }
        AddCircle(program, new Vector(30, 30), 30);

        AssertOutsides(program, [.. Enumerable.Repeat(false, 24), true]);
    }

    [Fact]
    public void HolesInAnOutlineCutInPiecesAroundTabs_StayHoles()
    {
        // Tabs in the middle of the top and bottom leave a left and a right piece.
        var program = new Program(Mode.Absolute);
        AddLoop(program, clockwise: false, Rectangle(1, 4, 1, 1));
        AddLoop(program, clockwise: false, Rectangle(17, 4, 1, 1));
        AddLoop(program, clockwise: true,
            new(9, 0), new(0, 0), new(0, 10), new(9, 10), new(11, 10), new(20, 10), new(20, 0), new(11, 0));
        var edges = program.Codes.OfType<LinearMove>().Where(m => m.EndPoint is { X: 11, Y: 10 } or { X: 9, Y: 0 });
        foreach (var tab in edges)
            tab.Suppressed = true;

        var contours = PostContours.Extract(PlateWith(program).Parts[0]);

        Assert.Equal(4, contours.Count);
        Assert.All(contours.Take(2), hole => Assert.False(hole.IsPerimeter));
    }

    [Fact]
    public void PlannedDoor_CompensatesEveryCutoutAsAHole()
    {
        var plate = PlannedDoor();

        var contours = PostContours.Extract(plate.Parts[0]);

        Assert.Equal(3, contours.Count);
        Assert.All(contours, c => Assert.False(c.IsPerimeter));
        Assert.All(contours, c =>
            Assert.Equal(ContourWinding.SignedArea(c) < 0 ? KerfType.Right : KerfType.Left, c.Kerf));
        Assert.All(CutSimulation.Build(plate, Parameters).Steps.Where(s => s.Kind == CutSimulationStepKind.Cut),
            s => Assert.True(s.IsHole));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PlannedDoor_CincinnatiCompensatesEveryCutoutAlike(bool partSubprograms)
    {
        var nest = new Nest("Door") { Units = Units.Inches };
        nest.Plates.Add(PlannedDoor());
        var config = new CincinnatiPostConfig
        {
            RequireLibraries = false,
            ConfigurationName = "CL940",
            PostedAccuracy = 4,
            UsePartSubprograms = partSubprograms,
        };
        using var stream = new MemoryStream();

        new CincinnatiPostProcessor(config).Post(nest, stream);

        // The plan runs every cutout clockwise, so each needs the part on the left.
        var text = Encoding.UTF8.GetString(stream.ToArray());
        Assert.DoesNotContain("G41", text);
        Assert.Contains("G42", text);
    }

    private static Plate PlannedDoor()
    {
        var plate = new Plate(new Size(20, 30));
        plate.Parts.Add(new Part(new Drawing("door", DisplayPerimeterTests.Door()), Vector.Zero));
        var proposal = CuttingPlanBatch.Capture([plate], ExplicitContourTests.Parameters(), false).Plan();
        Assert.Equal(CuttingCommitStatus.Applied, proposal.Apply(acceptWarnings: false).Status);
        return plate;
    }
}
