using OpenNest.CNC;
using OpenNest.Engine.BestFit;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Tests.BestFit;

/// <summary>
/// A turn that gives the same outline as an earlier one finds the same pairs, so it is not
/// searched again; its pairs are copied and must be as good as searched ones.
/// </summary>
public class BestFitSymmetryTests
{
    private const double Spacing = 0.25;

    /// <summary>Records the turns searched, and evaluates as the finder does.</summary>
    private sealed class RecordingEvaluator : IPairEvaluator
    {
        public int[] Turns { get; private set; } = [];

        public List<BestFitResult> EvaluateAll(List<PairCandidate> candidates)
        {
            Turns = TurnsOf(candidates);
            return new PairEvaluator().EvaluateAll(candidates);
        }
    }

    private static int[] TurnsOf(IEnumerable<PairCandidate> candidates) =>
        candidates
            .Select(candidate => (int)System.Math.Round(Angle.ToDegrees(candidate.Part2Rotation)))
            .Distinct()
            .Order()
            .ToArray();

    /// <summary>Off the origin, as the copies must allow for where each turn puts the part.</summary>
    private static Drawing RegularPolygon(int sides) =>
        Outline(Enumerable.Range(0, sides)
            .Select(corner => new Vector(4, 0).Rotate(corner * Angle.TwoPI / sides) + new Vector(11, 3))
            .ToArray());

    private static Drawing Outline(params Vector[] corners)
    {
        var program = new Program();
        program.MoveTo(corners[^1]);
        foreach (var corner in corners)
            program.LineTo(corner);
        return new Drawing("part", program);
    }

    private static Drawing Shape(string name) =>
        name switch
        {
            "triangle" => RegularPolygon(3),
            "square" => RegularPolygon(4),
            "hexagon" => RegularPolygon(6),
            "parallelogram" => Outline(new(5, 2), new(11, 2), new(13, 5), new(7, 5)),
            _ => Outline(new(0, 0), new(10, 0), new(10, 3), new(8.7, 3), new(8.7, 1), new(1.3, 1),
                new(1.3, 3), new(0, 3)),
        };

    [Theory]
    [InlineData("triangle", new[] { 0, 30, 90, 180 })]
    [InlineData("square", new[] { 0, 45 })]
    [InlineData("hexagon", new[] { 0, 90 })]
    [InlineData("parallelogram", new[] { 0, 56, 90 })]
    [InlineData("channel", new[] { 0, 90, 180, 270 })]
    public void EachOutlineIsSearchedOnce(string shape, int[] expected)
    {
        var evaluator = new RecordingEvaluator();

        new BestFitFinder(60, 120, evaluator).FindCandidates(Shape(shape), Spacing);

        Assert.Equal(expected, evaluator.Turns);
    }

    /// <summary>A part limited to 0 and 180 degrees can only use the half turn's pairs.</summary>
    [Fact]
    public void RepeatedTurnsKeepTheirPairs()
    {
        var results = new BestFitFinder(60, 120).FindCandidates(RegularPolygon(6), Spacing);

        Assert.Equal(new[] { 0, 60, 90, 120, 180, 240, 270, 300 },
            TurnsOf(results.Select(result => result.Candidate)));
        Assert.Equal(8, results.Select(result => result.Candidate.StrategyIndex).Distinct().Count());
        Assert.Single(results.GroupBy(result => result.Candidate.Part2Rotation)
            .Where(turn => turn.Key is 0 or System.Math.PI)
            .Select(turn => turn.Count())
            .Distinct());
    }

    [Theory]
    [InlineData("triangle")]
    [InlineData("square")]
    [InlineData("hexagon")]
    [InlineData("parallelogram")]
    public void CopiedPairsEvaluateAsTheySay(string shape)
    {
        var evaluator = new PairEvaluator();

        foreach (var result in new BestFitFinder(60, 120).FindCandidates(Shape(shape), Spacing))
        {
            var fresh = evaluator.Evaluate(result.Candidate);

            Assert.Equal(fresh.Keep, result.Keep);
            Assert.Equal(fresh.RotatedArea, result.RotatedArea, 5);
        }
    }

    /// <summary>The pair check sees more than the outline here: a lead-in counts as material
    /// and a rapid widens the part's box, so every turn is searched.</summary>
    [Theory]
    [InlineData("lead-in")]
    [InlineData("rapid")]
    public void PartWithMoreThanItsOutlineIsSearchedAtEveryTurn(string extra)
    {
        var drawing = RegularPolygon(6);
        var start = ((RapidMove)drawing.Program.Codes[0]).EndPoint;
        if (extra == "rapid")
            drawing.Program.Codes.Insert(0, new RapidMove(new Vector(0, 0)));
        else
        {
            drawing.Program.Codes[0] = new RapidMove(start - new Vector(0.5, 0));
            drawing.Program.Codes.Insert(1, new LinearMove(start) { Layer = LayerType.Leadin });
        }
        var evaluator = new RecordingEvaluator();

        new BestFitFinder(60, 120, evaluator).FindCandidates(drawing, Spacing);

        Assert.Equal(new[] { 0, 60, 90, 120, 180, 240, 270, 300 }, evaluator.Turns);
    }
}
