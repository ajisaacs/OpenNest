using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;

namespace OpenNest.Tests.CutOffs;

/// <summary>
/// Turning a plate turns its cut-offs with it and regenerates them: the lines move with the
/// sheet, their limits and gaps follow, and every segment keeps its place in the cut sequence.
/// </summary>
public class CutOffPlateRotationTests
{
    private static Drawing MakeSquare()
    {
        var pgm = new Program();
        pgm.Codes.Add(new RapidMove(new Vector(0, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 10)));
        pgm.Codes.Add(new LinearMove(new Vector(10, 10)));
        pgm.Codes.Add(new LinearMove(new Vector(10, 0)));
        pgm.Codes.Add(new LinearMove(new Vector(0, 0)));
        return new Drawing("square", pgm);
    }

    /// <summary>A 120 x 60 sheet: part, cut, part, cut, part along X.</summary>
    private static Plate MakePlate()
    {
        var drawing = MakeSquare();
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 2)));
        plate.Parts.Add(new Part(drawing, new Vector(30, 2)));
        plate.Parts.Add(new Part(drawing, new Vector(60, 2)));
        plate.CutOffs.Add(new CutOff(new Vector(20, 0), CutOffAxis.Vertical));
        plate.CutOffs.Add(new CutOff(new Vector(50, 0), CutOffAxis.Vertical));
        plate.RegenerateCutOffs(new CutOffSettings());

        // Sequence the cut-offs between the parts, as Set Sequence does.
        foreach (var (cutOff, index) in new[] { (plate.CutOffs[0], 1), (plate.CutOffs[1], 3) })
        {
            var part = plate.Parts.First(p => ReferenceEquals(p.BaseDrawing, cutOff.Drawing));
            plate.Parts.Remove(part);
            plate.Parts.Insert(index, part);
        }
        return plate;
    }

    private static string[] Sequence(Plate plate) =>
        plate.Parts.Select(p => p.BaseDrawing.IsCutOff
            ? $"cut@{p.BoundingBox.X:F0}"
            : $"part@{p.BoundingBox.X:F0}").ToArray();

    private static IEnumerable<Line> Strokes(Plate plate, CutOff cutOff) =>
        plate.Parts.Where(p => ReferenceEquals(p.BaseDrawing, cutOff.Drawing))
            .SelectMany(p => CutOff.CutStrokes(p.Program, p.Location));

    [Fact]
    public void Rotate180_RegeneratesTheCutOffsInTheirSequencePlaces()
    {
        var plate = MakePlate();

        plate.Rotate180();

        Assert.Equal(new[] { "part@109", "cut@100", "part@80", "cut@70", "part@50" }, Sequence(plate));
        Assert.Equal(new Vector(100, 60), plate.CutOffs[0].Position);
        Assert.Equal(new Vector(70, 60), plate.CutOffs[1].Position);
    }

    [Fact]
    public void Rotate180_CutOffsStillStartAtTheOriginSideEdge()
    {
        var plate = MakePlate();

        plate.Rotate180();

        foreach (var cutOff in plate.CutOffs)
        {
            var strokes = Strokes(plate, cutOff).ToList();
            Assert.NotEmpty(strokes);
            // Cut upward from the bottom edge, as a freshly drawn line on the turned sheet is.
            Assert.All(strokes, s => Assert.True(s.EndPoint.Y > s.StartPoint.Y));
            Assert.Equal(0, strokes.Min(s => s.StartPoint.Y), 6);
        }
    }

    [Fact]
    public void Rotate180_MatchesCutOffsDrawnOnTheTurnedSheet()
    {
        var plate = MakePlate();
        plate.Rotate180();

        var drawing = MakeSquare();
        var fresh = new Plate(60, 120);
        foreach (var x in new[] { 109.0, 80, 50 })
            fresh.Parts.Add(new Part(drawing, new Vector(x, 48)));
        fresh.CutOffs.Add(new CutOff(new Vector(100, 60), CutOffAxis.Vertical));
        fresh.CutOffs.Add(new CutOff(new Vector(70, 60), CutOffAxis.Vertical));
        fresh.RegenerateCutOffs(new CutOffSettings());

        for (var i = 0; i < plate.CutOffs.Count; i++)
        {
            var turned = Strokes(plate, plate.CutOffs[i]).Select(s => (s.StartPoint, s.EndPoint));
            var drawn = Strokes(fresh, fresh.CutOffs[i]).Select(s => (s.StartPoint, s.EndPoint));
            Assert.Equal(drawn, turned);
        }
    }

    [Fact]
    public void Rotate180_TurnsTheLimitsAndGaps()
    {
        var plate = new Plate(60, 120);
        var cutOff = new CutOff(new Vector(0, 30), CutOffAxis.Horizontal)
        {
            EndLimit = 50,
            Gaps = new[] { new CutOffGap(10, 20) },
        };
        plate.CutOffs.Add(cutOff);

        plate.Rotate180();

        Assert.Equal(CutOffAxis.Horizontal, cutOff.Axis);
        Assert.Equal(30, cutOff.Position.Y, 9);
        Assert.Equal(70, cutOff.StartLimit!.Value, 9);
        Assert.Null(cutOff.EndLimit);
        Assert.Equal(new[] { new CutOffGap(100, 110) }, cutOff.Gaps);
        // The line now runs from x = 70 to the far edge, less its gap.
        var strokes = Strokes(plate, cutOff).ToList();
        Assert.NotEmpty(strokes);
        Assert.Equal(70, strokes.Min(s => System.Math.Min(s.StartPoint.X, s.EndPoint.X)), 6);
    }

    [Theory]
    [InlineData(RotationType.CW)]
    [InlineData(RotationType.CCW)]
    public void Rotate90_TurnsTheCutOffsAxisAndRegeneratesThem(RotationType direction)
    {
        var plate = MakePlate();

        plate.Rotate90(direction);

        Assert.All(plate.CutOffs, c => Assert.Equal(CutOffAxis.Horizontal, c.Axis));
        Assert.Equal(2, plate.Parts.Count(p => p.BaseDrawing.IsCutOff));
        foreach (var cutOff in plate.CutOffs)
        {
            var strokes = Strokes(plate, cutOff).ToList();
            Assert.NotEmpty(strokes);
            Assert.All(strokes, s => Assert.Equal(cutOff.Position.Y, s.StartPoint.Y, 6));
            Assert.Equal(0, strokes.Min(s => System.Math.Min(s.StartPoint.X, s.EndPoint.X)), 6);
        }
        // Cut-offs keep their places between the parts.
        Assert.Equal(new[] { false, true, false, true, false },
            plate.Parts.Select(p => p.BaseDrawing.IsCutOff).ToArray());
    }

    public enum Turn { HalfTurn, Clockwise, CounterClockwise }

    public static TheoryData<int, Turn> QuadrantTurns()
    {
        var data = new TheoryData<int, Turn>();
        for (var quadrant = 1; quadrant <= 4; quadrant++)
            foreach (var turn in Enum.GetValues<Turn>())
                data.Add(quadrant, turn);
        return data;
    }

    [Theory]
    [MemberData(nameof(QuadrantTurns))]
    public void Turn_InAnyQuadrant_MatchesCutOffsDrawnOnTheTurnedSheet(int quadrant, Turn turn)
    {
        var plate = MakePlate();
        // Move the sheet and everything on it into the quadrant, as a nest set there would be.
        var sheet = plate.BoundingBox(includeParts: false);
        var shift = new Vector(quadrant is 2 or 3 ? -sheet.Length : 0, quadrant is 3 or 4 ? -sheet.Width : 0);
        plate.Quadrant = quadrant;
        plate.Offset(shift);
        plate.RegenerateCutOffs(new CutOffSettings());
        foreach (var cutOff in plate.CutOffs)
            cutOff.FarEdgeFirst = true;

        switch (turn)
        {
            case Turn.HalfTurn: plate.Rotate180(); break;
            case Turn.Clockwise: plate.Rotate90(RotationType.CW); break;
            default: plate.Rotate90(RotationType.CCW); break;
        }

        // The same parts and lines placed fresh on the turned sheet.
        var fresh = new Plate(plate.Size) { Quadrant = plate.Quadrant };
        foreach (var part in plate.Parts.Where(p => !p.BaseDrawing.IsCutOff))
            fresh.Parts.Add(part.CloneAtOffset(Vector.Zero));
        foreach (var cutOff in plate.CutOffs)
            fresh.CutOffs.Add(new CutOff(cutOff.Position, cutOff.Axis));
        fresh.RegenerateCutOffs(new CutOffSettings());

        Assert.Equal(2, plate.Parts.Count(p => p.BaseDrawing.IsCutOff));
        for (var i = 0; i < plate.CutOffs.Count; i++)
        {
            Assert.False(plate.CutOffs[i].FarEdgeFirst);
            var turned = Strokes(plate, plate.CutOffs[i]).Select(s => (s.StartPoint, s.EndPoint));
            var drawn = Strokes(fresh, fresh.CutOffs[i]).Select(s => (s.StartPoint, s.EndPoint));
            Assert.Equal(drawn, turned);
        }
    }

    [Fact]
    public void Rotate180_WithoutKeepingTheQuadrant_FromQuadrantTwo_LandsInQuadrantFour()
    {
        var plate = new Plate(60, 120) { Quadrant = 2 };

        plate.Rotate180(keepSameQuadrant: false);

        Assert.Equal(4, plate.Quadrant);
    }
}
