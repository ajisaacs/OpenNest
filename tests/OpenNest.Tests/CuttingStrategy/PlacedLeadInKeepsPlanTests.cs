using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Tests.CuttingStrategy;

/// <summary>
/// Plate > Place Lead-in on a planned part moves only the chosen contour's entry: every other
/// contour keeps its leads and its place in the cut order, and a replan keeps the placed program.
/// </summary>
public class PlacedLeadInKeepsPlanTests
{
    private static readonly Vector NotchTop = new(14.5, 8);

    [Fact]
    public void PlacingOnACutout_KeepsTheOtherContoursLeadsAndTheOrder()
    {
        var (plate, part) = PlannedPart();
        var before = Runs(part.Program);
        var hole = new Line(new Vector(3, 6), new Vector(3, 3));
        var point = new Vector(3, 4.5);

        part.ApplySingleLeadIn(Parameters(), point, hole, ContourType.Internal);

        AssertOnlyContourMoved(before, Runs(part.Program), ContourAt(before, point), point);
        Assert.True(part.HasManualLeadIns);
        Assert.Single(plate.Parts);
    }

    [Fact]
    public void PlacingAtANotchTop_EntersThereAndKeepsTheRest()
    {
        var (_, part) = PlannedPart();
        var before = Runs(part.Program);
        var notchTop = new Line(new Vector(15, 8), new Vector(14, 8));

        part.ApplySingleLeadIn(Parameters(), NotchTop, notchTop, ContourType.Internal);

        var after = Runs(part.Program);
        AssertOnlyContourMoved(before, after, ContourAt(before, NotchTop), NotchTop);
        var moved = after[ContourAt(before, NotchTop)];
        // The pierce is in the cutout's scrap, straight below the notch top.
        Assert.True(moved.Pierce.Y < NotchTop.Y && moved.Pierce.Y > 7);
    }

    [Fact]
    public void Replanning_KeepsThePlacedProgram()
    {
        var (plate, part) = PlannedPart();
        part.ApplySingleLeadIn(Parameters(), NotchTop, new Line(new Vector(15, 8), new Vector(14, 8)),
            ContourType.Internal);
        part.LeadInsLocked = true;
        var placed = Runs(part.Program);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: Parameters()));
        Assert.Equal(CuttingPlanStatus.Ready, result.Status);
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);

        Assert.Equal(placed.Select(run => run.Text), Runs(part.Program).Select(run => run.Text));
    }

    [Fact]
    public void PlacingAgain_MovesOnlyThatContour_AndKeepsTheFirstPin()
    {
        var (_, part) = PlannedPart();
        part.ApplySingleLeadIn(Parameters(), NotchTop, new Line(new Vector(15, 8), new Vector(14, 8)),
            ContourType.Internal);
        var first = Runs(part.Program);
        var point = new Vector(8, 4.5);

        part.ApplySingleLeadIn(Parameters(), point, new Line(new Vector(8, 3), new Vector(8, 6)),
            ContourType.Internal);

        var after = Runs(part.Program);
        AssertOnlyContourMoved(first, after, ContourAt(first, point), point);
        Assert.Equal(NotchTop, after[ContourAt(first, NotchTop)].Entry);
    }

    [Fact]
    public void PlacingTwiceOnARoundHole_KeepsOneSubProgramPerCalledHole()
    {
        var program = new Program();
        Outline(program, (0, 0), (20, 0), (20, 10), (0, 10));
        program.Codes.Add(new RapidMove(new Vector(6, 5)));
        program.Codes.Add(new ArcMove(new Vector(6, 5), new Vector(5, 5), RotationType.CW));
        Outline(program, (12, 3), (16, 3), (16, 7), (12, 7));
        var nest = new Nest("round");
        var drawing = new Drawing("SYN-ROUND", program);
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        var part = new Part(drawing, new Vector(2, 2));
        plate.Parts.Add(part);
        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: Parameters()));
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        var square = Runs(part.Program).Single(run => run.Box.Width > 3.9 && run.Box.Width < 4.1).Text;
        var circle = new Circle(new Vector(5, 5), 1);

        part.ApplySingleLeadIn(Parameters(), new Vector(5, 6), circle, ContourType.ArcCircle);
        part.ApplySingleLeadIn(Parameters(), new Vector(4, 5), circle, ContourType.ArcCircle);

        var calls = part.Program.Codes.OfType<SubProgramCall>().ToList();
        var call = Assert.Single(calls);
        Assert.Equal(call.Id, Assert.Single(part.Program.SubPrograms).Key);
        Assert.Same(part.Program.SubPrograms[call.Id], call.Program);
        Assert.Contains(Runs(part.Program), run => run.Text == square);
    }

    private static void AssertOnlyContourMoved(List<Run> before, List<Run> after, int moved, Vector entry)
    {
        Assert.Equal(before.Count, after.Count);
        Assert.Equal(before.Select(run => run.Center), after.Select(run => run.Center));
        Assert.All(after, run => Assert.True(run.LeadIn && run.LeadOut, $"run at {run.Center} lost its leads"));
        for (var index = 0; index < before.Count; index++)
            if (index != moved)
                Assert.Equal(before[index].Text, after[index].Text);
        Assert.NotEqual(before[moved].Text, after[moved].Text);
        Assert.True(after[moved].Entry.DistanceTo(entry) < 1e-9);
    }

    // The run of the smallest contour whose extent holds the point, edges included.
    private static int ContourAt(List<Run> runs, Vector point) =>
        runs.Select((run, index) => (run.Box, index))
            .Where(item => point.X >= item.Box.Left - 1e-9 && point.X <= item.Box.Right + 1e-9
                && point.Y >= item.Box.Bottom - 1e-9 && point.Y <= item.Box.Top + 1e-9)
            .OrderBy(item => item.Box.Area())
            .First().index;

    // A 20 x 10 plate part with two square holes and a cutout with a notch in its top edge,
    // planned and applied with line leads.
    private static (Plate Plate, Part Part) PlannedPart()
    {
        var program = new Program();
        Outline(program, (0, 0), (20, 0), (20, 10), (0, 10));
        Outline(program, (3, 3), (6, 3), (6, 6), (3, 6));
        Outline(program, (8, 3), (11, 3), (11, 6), (8, 6));
        Outline(program, (12, 2), (17, 2), (17, 7), (15, 7), (15, 8), (14, 8), (14, 7), (12, 7));
        var nest = new Nest("placed");
        var drawing = new Drawing("SYN-NOTCH", program);
        nest.Drawings.Add(drawing);
        var plate = nest.CreatePlate();
        var part = new Part(drawing, new Vector(2, 2));
        plate.Parts.Add(part);

        var result = CuttingPlanService.Plan(CuttingPlanRequest.ForPlate(plate, confirmedParameters: Parameters()));
        Assert.Equal(CuttingPlanStatus.Ready, result.Status);
        Assert.Equal(CuttingCommitStatus.Applied, CuttingPlanService.Apply([result]).Status);
        Assert.Equal(4, Runs(part.Program).Count(run => run.LeadIn && run.LeadOut));
        return (plate, part);
    }

    private static void Outline(Program program, params (double X, double Y)[] corners)
    {
        program.Codes.Add(new RapidMove(new Vector(corners[0].X, corners[0].Y)));
        foreach (var (x, y) in corners.Skip(1).Append(corners[0]))
            program.Codes.Add(new LinearMove(new Vector(x, y)));
    }

    private static CuttingParameters Parameters() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.25, ApproachAngle = 90 },
        InternalLeadIn = new LineLeadIn { Length = 0.25, ApproachAngle = 90 },
        ExternalLeadOut = new LineLeadOut { Length = 0.1 },
        InternalLeadOut = new LineLeadOut { Length = 0.1 },
        PierceClearance = 0.05,
    };

    /// <summary>One contour's cut in the part program: from its pierce to the next one.</summary>
    private sealed record Run(Vector Pierce, Vector Entry, List<Vector> Cuts, bool LeadIn, bool LeadOut, string Text)
    {
        public Box Box => BoxOf(Cuts);
        public Vector Center => Box.Center;
    }

    private static Box BoxOf(List<Vector> points)
    {
        var left = points.Min(p => p.X);
        var bottom = points.Min(p => p.Y);
        return new Box(left, bottom, points.Max(p => p.X) - left, points.Max(p => p.Y) - bottom);
    }

    private static List<Run> Runs(Program program)
    {
        var absolute = (Program)program.Clone();
        absolute.Mode = Mode.Absolute;
        var runs = new List<Run>();
        foreach (var code in absolute.Codes.Where(code => code is Motion))
        {
            if (code is RapidMove)
                runs.Add(new Run(((Motion)code).EndPoint, Vector.Invalid, [], false, false, ""));
            if (runs.Count == 0)
                continue;
            var run = runs[^1];
            var layer = (code as LinearMove)?.Layer ?? (code as ArcMove)?.Layer;
            if (layer == LayerType.Leadin)
                run = run with { LeadIn = true, Entry = ((Motion)code).EndPoint };
            else if (layer == LayerType.Leadout)
                run = run with { LeadOut = true };
            else if (code is not RapidMove)
                run.Cuts.Add(((Motion)code).EndPoint);
            runs[^1] = run with { Text = run.Text + code + "\n" };
        }
        return runs;
    }
}
