using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.CNC.Reading;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.CincinnatiCIFiber;

namespace OpenNest.Tests.CNC.Reading;

/// <summary>
/// Rebuilding a nest from a posted program: drawings shared by copies, poses, winding, marks,
/// what is left out, and that posting the rebuilt nest makes the program's own cuts again.
/// </summary>
public class PostedNestBuilderTests
{
    private const string PartName = "1001 A01 PT01";

    private static readonly Vector DefaultHole = new(3, 6);

    /// <summary>A point turned <paramref name="quarterTurns"/> counterclockwise about the origin, then moved.</summary>
    private static Vector Place(Vector local, int quarterTurns, Vector at)
    {
        var turned = (quarterTurns % 4) switch
        {
            1 => new Vector(-local.Y, local.X),
            2 => new Vector(-local.X, -local.Y),
            3 => new Vector(local.Y, -local.X),
            _ => local,
        };
        return turned + at;
    }

    private static PostedCut Cut(PostedCutKind kind, PostedCompensation compensation, Vector pierce,
        IEnumerable<Motion> localMoves, int quarterTurns, Vector at)
    {
        var cut = new PostedCut { Kind = kind, Compensation = compensation, Pierce = Place(pierce, quarterTurns, at) };
        foreach (var move in localMoves)
        {
            cut.Moves.Add(move switch
            {
                ArcMove arc => new ArcMove(Place(arc.EndPoint, quarterTurns, at), Place(arc.CenterPoint, quarterTurns, at), arc.Rotation) { Layer = arc.Layer },
                LinearMove line => new LinearMove(Place(line.EndPoint, quarterTurns, at)) { Layer = line.Layer },
                _ => throw new ArgumentException("Only lines and arcs."),
            });
        }
        return cut;
    }

    /// <summary>
    /// A 10 x 10 square with a round hole (radius 1, off center so every turn differs), cut as a
    /// post writes it: an optional etch mark first, the hole pierced at its center with a linear
    /// lead-in, then the perimeter with a linear lead-in and a lead-out. Clockwise perimeter and
    /// counterclockwise hole unless <paramref name="reversed"/>.
    /// </summary>
    private static PostedPart Square(string name, int number, Vector at, int quarterTurns = 0, bool mark = false,
        bool reversed = false, Vector? hole = null, double size = 10)
    {
        var part = new PostedPart { Name = name, Number = number };
        var center = hole ?? DefaultHole;

        if (mark)
        {
            part.Cuts.Add(Cut(PostedCutKind.Mark, PostedCompensation.None, new Vector(2, 2), new Motion[]
            {
                new LinearMove(new Vector(4, 2)) { Layer = LayerType.Scribe },
                new LinearMove(new Vector(4, 3)) { Layer = LayerType.Scribe },
            }, quarterTurns, at));
        }

        var holeStart = new Vector(center.X, center.Y - 1);
        part.Cuts.Add(Cut(PostedCutKind.Through, reversed ? PostedCompensation.Right : PostedCompensation.Left, center, new Motion[]
        {
            new LinearMove(holeStart) { Layer = LayerType.Leadin },
            new ArcMove(holeStart, center, reversed ? RotationType.CW : RotationType.CCW) { Layer = LayerType.Cut },
        }, quarterTurns, at));

        var corners = reversed
            ? new[] { new Vector(size, 0), new Vector(size, size), new Vector(0, size), new Vector(0, 0) }
            : new[] { new Vector(0, size), new Vector(size, size), new Vector(size, 0), new Vector(0, 0) };
        var perimeter = new List<Motion> { new LinearMove(new Vector(0, 0)) { Layer = LayerType.Leadin } };
        perimeter.AddRange(corners.Select(corner => new LinearMove(corner) { Layer = LayerType.Cut }));
        perimeter.Add(new LinearMove(new Vector(-0.125, -0.125)) { Layer = LayerType.Leadout });
        part.Cuts.Add(Cut(PostedCutKind.Through, reversed ? PostedCompensation.Right : PostedCompensation.Left,
            new Vector(0, -0.25), perimeter, quarterTurns, at));

        return part;
    }

    private static PostedProgram MakeProgram(params PostedPart[] parts)
    {
        var program = new PostedProgram
        {
            SourceName = "N26-0001.cnc",
            MaterialName = "Mild Steel",
            MaterialCode = "MSN",
            AssistGas = "N2",
            Thickness = 0.06,
        };
        var sheet = new PostedSheet { Length = 120, Width = 60, FirstLine = 10 };
        sheet.Parts.AddRange(parts);
        program.Sheets.Add(sheet);
        return program;
    }

    private static PostedNestBuildResult Build(PostedProgram program)
    {
        var result = PostedNestBuilder.Build(program);
        Assert.NotNull(result.Nest);
        return result;
    }

    /// <summary>The part's clean drawing geometry placed on the sheet, as it would be cut without lead-ins.</summary>
    private static List<Entity> CleanSheetGeometry(Part part)
    {
        var clean = (Part)part.Clone();
        clean.RemoveLeadIns();
        var entities = ConvertProgram.ToGeometry(clean.Program).Where(entity => entity.Layer != SpecialLayers.Rapid).ToList();
        foreach (var entity in entities)
            entity.Offset(clean.Location);
        return entities;
    }

    private static void AssertNear(Vector expected, Vector actual, double tolerance = 1e-6) =>
        Assert.True(expected.DistanceTo(actual) <= tolerance, $"Expected {expected}, got {actual}");

    [Fact]
    public void TranslatedCopies_ShareOneDrawing()
    {
        var result = Build(MakeProgram(
            Square(PartName, 1, new Vector(1, 1)),
            Square(PartName, 2, new Vector(20.5, 1.25))));

        var drawing = Assert.Single(result.Nest.Drawings);
        Assert.Equal(PartName, drawing.Name);
        Assert.Equal(2, drawing.Quantity.Required);

        var parts = result.Nest.Plates[0].Parts;
        Assert.Equal(2, parts.Count);
        Assert.All(parts, part => Assert.Equal(0, part.Rotation, 9));
        AssertNear(new Vector(19.5, 0.25), parts[1].Location - parts[0].Location);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void CopyPiercedElsewhere_WithPostedRounding_SharesTheDrawing()
    {
        // The copy starts its perimeter mid-edge, cuts it the other way and lands a corner a
        // rounding step off: still the same part.
        var copy = new PostedPart { Name = PartName, Number = 2 };
        var at = new Vector(30, 5);
        copy.Cuts.Add(Square(PartName, 0, at).Cuts[0]);
        var perimeter = new PostedCut { Kind = PostedCutKind.Through, Compensation = PostedCompensation.Right, Pierce = new Vector(35, 4.75) };
        perimeter.Moves.Add(new LinearMove(new Vector(35, 5)) { Layer = LayerType.Leadin });
        foreach (var point in new[] { new Vector(40, 5), new Vector(40.0004, 15), new Vector(30, 15), new Vector(30, 5), new Vector(35, 5) })
            perimeter.Moves.Add(new LinearMove(point) { Layer = LayerType.Cut });
        copy.Cuts.Add(perimeter);

        var result = Build(MakeProgram(Square(PartName, 1, new Vector(1, 1)), copy));

        var drawing = Assert.Single(result.Nest.Drawings);
        Assert.Equal(2, drawing.Quantity.Required);
        AssertNear(at, result.Nest.Plates[0].Parts[1].Location - result.Nest.Plates[0].Parts[0].Location + new Vector(1, 1), 1e-3);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void TurnedCopies_ShareOneDrawing_WithTheirRotation(int quarterTurns)
    {
        var at = new Vector(40, 30);
        var result = Build(MakeProgram(
            Square(PartName, 1, new Vector(1, 1)),
            Square(PartName, 2, at, quarterTurns)));

        var drawing = Assert.Single(result.Nest.Drawings);
        Assert.Equal(2, drawing.Quantity.Required);

        var turned = result.Nest.Plates[0].Parts[1];
        Assert.Equal(quarterTurns * OpenNest.Math.Angle.HalfPI, turned.Rotation, 9);

        // The clean drawing in the part's pose lies where the program cut it.
        var geometry = CleanSheetGeometry(turned);
        var circle = Assert.Single(geometry.OfType<Circle>());
        AssertNear(Place(DefaultHole, quarterTurns, at), circle.Center);
        var lines = geometry.OfType<Line>().ToList();
        Assert.Equal(4, lines.Count);
        foreach (var corner in new[] { new Vector(0, 0), new Vector(10, 0), new Vector(10, 10), new Vector(0, 10) })
            Assert.Contains(lines, line => line.StartPoint.DistanceTo(Place(corner, quarterTurns, at)) < 1e-6);
    }

    [Fact]
    public void SameName_DifferentShape_GetsANumberedDrawing()
    {
        var result = Build(MakeProgram(
            Square(PartName, 1, new Vector(1, 1)),
            Square(PartName, 2, new Vector(20, 1), size: 12),
            Square(PartName, 3, new Vector(40, 1), size: 12),
            Square(PartName, 4, new Vector(60, 1), hole: new Vector(4, 6))));

        var names = result.Nest.Drawings.Select(drawing => drawing.Name).OrderBy(name => name).ToList();
        Assert.Equal(new[] { PartName, PartName + "-2", PartName + "-3" }, names);
        Assert.Equal(2, result.Nest.Drawings.Single(drawing => drawing.Name == PartName + "-2").Quantity.Required);
    }

    [Fact]
    public void MirroredShape_IsADifferentDrawing()
    {
        // The hole mirrored across the square's center line: no turn makes the two alike.
        var result = Build(MakeProgram(
            Square(PartName, 1, new Vector(1, 1)),
            Square(PartName, 2, new Vector(20, 1), hole: new Vector(7, 6))));

        Assert.Equal(2, result.Nest.Drawings.Count);
    }

    [Fact]
    public void BlankNames_MatchByShapeAmongUnnamedDrawings()
    {
        var result = Build(MakeProgram(
            Square("", 1, new Vector(1, 1)),
            Square("", 2, new Vector(20, 1), quarterTurns: 2),
            Square("", 3, new Vector(40, 1), size: 12),
            // A named part of the same shape keeps its own drawing.
            Square(PartName, 4, new Vector(60, 1))));

        var byName = result.Nest.Drawings.ToDictionary(drawing => drawing.Name);
        Assert.Equal(3, byName.Count);
        Assert.Equal(2, byName["Part 1"].Quantity.Required);
        Assert.Equal(1, byName["Part 2"].Quantity.Required);
        Assert.Equal(1, byName[PartName].Quantity.Required);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DrawingProgram_HoldsHolesThenPerimeter_WoundAsAnImport(bool reversed)
    {
        var result = Build(MakeProgram(Square(PartName, 1, new Vector(5, 5), reversed: reversed)));
        var drawing = Assert.Single(result.Nest.Drawings);

        Assert.Equal(Mode.Incremental, drawing.Program.Mode);
        var absolute = (OpenNest.CNC.Program)drawing.Program.Clone();
        absolute.Mode = Mode.Absolute;
        var first = Assert.IsType<RapidMove>(absolute.Codes[0]);
        AssertNear(Vector.Zero, first.EndPoint);
        Assert.DoesNotContain(absolute.Codes.OfType<Motion>(), motion => PostContours.LayerOf(motion) is LayerType.Leadin or LayerType.Leadout);

        var contours = PostContours.Extract(drawing.Program, Vector.Zero);
        Assert.Equal(2, contours.Count);
        Assert.False(contours[0].IsPerimeter);
        Assert.True(contours[1].IsPerimeter);
        Assert.True(ContourWinding.SignedArea(contours[0]) > 0, "Hole should run counterclockwise");
        Assert.True(ContourWinding.SignedArea(contours[1]) < 0, "Perimeter should run clockwise");
        Assert.All(contours, contour => Assert.Equal(KerfType.Left, contour.Kerf));
        Assert.Equal(100 - System.Math.PI, drawing.Area, 6);
    }

    [Fact]
    public void Marks_GoIntoTheDrawingOnTheScribeLayer()
    {
        var result = Build(MakeProgram(Square(PartName, 1, new Vector(1, 1), mark: true)));
        var drawing = Assert.Single(result.Nest.Drawings);

        var contours = PostContours.Extract(drawing.Program, Vector.Zero);
        Assert.Equal(3, contours.Count);
        var mark = Assert.Single(contours, contour => contour.IsMark);
        Assert.Equal(2, mark.Cuts.Count);
        Assert.False(mark.IsPerimeter);
        Assert.True(contours[^1].IsPerimeter);

        var part = result.Nest.Plates[0].Parts[0];
        var placedMarks = PostContours.Extract(part).Where(contour => contour.IsMark).ToList();
        AssertNear(new Vector(3, 3), Assert.Single(placedMarks).Pierce);
    }

    [Fact]
    public void SheetCuts_AreWarnedOnceAndLeftOut()
    {
        var sheetCuts = new PostedPart { IsSheetCuts = true };
        for (var i = 0; i < 2; i++)
        {
            var cutOff = new PostedCut { Kind = PostedCutKind.Open, Pierce = new Vector(50, -0.1 + i) };
            cutOff.Moves.Add(new LinearMove(new Vector(50, 60)) { Layer = LayerType.Cut });
            sheetCuts.Cuts.Add(cutOff);
        }
        var part = Square(PartName, 1, new Vector(1, 1));
        var shared = new PostedCut { Kind = PostedCutKind.Open, Pierce = new Vector(11, 0) };
        shared.Moves.Add(new LinearMove(new Vector(11, 10)) { Layer = LayerType.Cut });
        part.Cuts.Add(shared);

        var result = Build(MakeProgram(part, sheetCuts));

        var warning = Assert.Single(result.Warnings);
        Assert.Contains("left out 3 ", warning.Message);
        Assert.Equal(10, warning.Line);
        var placed = Assert.Single(result.Nest.Plates[0].Parts);
        Assert.Equal(2, PostContours.Extract(placed).Count);
    }

    [Fact]
    public void PartWhoseCutsAreSplit_IsPlacedWhereItFirstAppears()
    {
        var whole = Square(PartName, 1, new Vector(1, 1));
        var holeFirst = new PostedPart { Name = PartName, Number = 1 };
        holeFirst.Cuts.Add(whole.Cuts[0]);
        var perimeterLater = new PostedPart { Name = PartName, Number = 1 };
        perimeterLater.Cuts.Add(whole.Cuts[1]);
        var other = Square("1001 A01 PT02", 2, new Vector(20, 1), size: 12);

        var result = Build(MakeProgram(holeFirst, other, perimeterLater));

        var warning = Assert.Single(result.Warnings);
        Assert.Contains("part 1", warning.Message);
        Assert.Contains(PartName, warning.Message);
        var parts = result.Nest.Plates[0].Parts;
        Assert.Equal(2, parts.Count);
        Assert.Equal(PartName, parts[0].BaseDrawing.Name);
        Assert.Equal(2, PostContours.Extract(parts[0]).Count);
        Assert.Same(holeFirst, result.Sources[parts[0]]);
        Assert.Same(other, result.Sources[parts[1]]);
    }

    [Fact]
    public void NestAndPlate_TakeTheProgramsValues()
    {
        var program = MakeProgram(Square(PartName, 1, new Vector(1, 1)), Square(PartName, 2, new Vector(20, 1)));
        program.Sheets[0].Quantity = 3;
        program.Units = Units.Millimeters;

        var result = Build(program);
        var nest = result.Nest;

        Assert.Equal("N26-0001", nest.Name);
        Assert.Equal(Units.Millimeters, nest.Units);
        Assert.Equal("Mild Steel", nest.Material.Name);
        Assert.Equal(0.06, nest.Thickness);
        Assert.Equal("N2", nest.AssistGas);

        var plate = Assert.Single(nest.Plates);
        Assert.Equal(120, plate.Size.Length);
        Assert.Equal(60, plate.Size.Width);
        Assert.Equal(3, plate.Quantity);
        Assert.Equal(Units.Millimeters, plate.Units);
        Assert.Null(plate.CuttingPlan);

        var drawing = Assert.Single(nest.Drawings);
        Assert.Equal(6, drawing.Quantity.Required);
        Assert.Equal(6, drawing.Quantity.Nested);
        Assert.All(plate.Parts, part =>
        {
            Assert.True(part.HasManualLeadIns);
            Assert.False(part.LeadInsLocked);
        });

        program.Name = "N26-0002";
        Assert.Equal("N26-0002", Build(program).Nest.Name);
    }

    [Fact]
    public void UncompensatedClosedCuts_AreWarnedOnce()
    {
        var first = Square(PartName, 1, new Vector(1, 1));
        var second = Square(PartName, 2, new Vector(20, 1));
        foreach (var cut in first.Cuts.Concat(second.Cuts))
            cut.Compensation = PostedCompensation.None;

        var result = Build(MakeProgram(first, second));

        var warning = Assert.Single(result.Warnings);
        Assert.Contains("kerf", warning.Message);
        Assert.Equal(2, result.Nest.Plates[0].Parts.Count);
    }

    [Fact]
    public void OddInput_IsWarnedNotThrown()
    {
        var empty = new PostedPart { Name = "1001 A01 PT03", Number = 2 };
        empty.Cuts.Add(new PostedCut { Kind = PostedCutKind.Through, Pierce = new Vector(5, 5) });

        var result = Build(MakeProgram(Square(PartName, 1, new Vector(1, 1)), empty));

        Assert.Single(result.Nest.Plates[0].Parts);
        Assert.Contains(result.Warnings, warning => warning.Message.Contains("1001 A01 PT03"));
        Assert.NotEmpty(PostedNestBuilder.Build(null).Warnings);
        Assert.Empty(PostedNestBuilder.Build(new PostedProgram()).Nest.Plates);
    }

    /// <summary>The program's pierces and cut moves in order, as <see cref="CIFiberReplay"/> reports a posted file's.</summary>
    private static (List<Vector> Pierces, List<(int Pierce, Vector From, Vector To, Vector? Center, bool Clockwise, string? Compensation)> Moves) Expected(PostedProgram program)
    {
        var pierces = new List<Vector>();
        var moves = new List<(int, Vector, Vector, Vector?, bool, string?)>();
        foreach (var cut in program.Sheets.SelectMany(sheet => sheet.Parts).Where(part => !part.IsSheetCuts).SelectMany(part => part.Cuts))
        {
            pierces.Add(cut.Pierce);
            var compensation = cut.Kind == PostedCutKind.Mark ? null
                : cut.Compensation == PostedCompensation.Right ? "G42" : "G41";
            var from = cut.Pierce;
            foreach (var move in cut.Moves)
            {
                var arc = move as ArcMove;
                moves.Add((pierces.Count, from, move.EndPoint, arc?.CenterPoint, arc?.Rotation == RotationType.CW, compensation));
                from = move.EndPoint;
            }
        }
        return (pierces, moves);
    }

    private static void AssertReplays(PostedProgram program, string output)
    {
        var replay = CIFiberReplay.Run(output);
        var (pierces, moves) = Expected(program);

        Assert.Equal(pierces.Count, replay.Pierces.Count);
        for (var i = 0; i < pierces.Count; i++)
            AssertNear(pierces[i], replay.Pierces[i], 1e-4);

        Assert.Equal(moves.Count, replay.Moves.Count);
        for (var i = 0; i < moves.Count; i++)
        {
            var expected = moves[i];
            var actual = replay.Moves[i];
            Assert.Equal(expected.Pierce, actual.Pierce);
            AssertNear(expected.From, actual.From, 1e-4);
            AssertNear(expected.To, actual.To, 1e-4);
            Assert.Equal(expected.Center.HasValue, actual.Center.HasValue);
            if (expected.Center is { } center)
            {
                AssertNear(center, actual.Center!.Value, 1e-4);
                Assert.Equal(expected.Clockwise, actual.Clockwise);
            }
            Assert.Equal(expected.Compensation, actual.Compensation);
        }
    }

    // The post leaves marks out unless told to etch them.
    private static CIFiberPostConfig Etching() => new() { ConfigurationName = "CI FIBER 8K", SkipScribe = false };

    private static PostedProgram MixedProgram() =>
        MakeProgram(
            Square(PartName, 1, new Vector(1, 1), mark: true),
            Square(PartName, 2, new Vector(30, 2), quarterTurns: 1, mark: true),
            Square("1001 A01 PT02", 3, new Vector(40, 20), quarterTurns: 2, reversed: true, size: 12),
            Square(PartName, 4, new Vector(70.5, 40.25), quarterTurns: 3, mark: true),
            Square("", 5, new Vector(90, 5), hole: new Vector(5, 5)));

    [Fact]
    public void PostingTheRebuiltNest_MakesTheProgramsCutsAgain()
    {
        var program = MixedProgram();
        var result = Build(program);
        Assert.Empty(result.Warnings);
        Assert.Equal(3, result.Nest.Drawings.Count);

        AssertReplays(program, CIFiberReplay.Post(result.Nest, Etching()));
    }

    [Fact]
    public void RebuiltNest_PostsTheSameAfterSavingAndReopening()
    {
        var program = MixedProgram();
        var nest = Build(program).Nest;
        var expected = CIFiberReplay.Post(nest, Etching());

        using var stream = new MemoryStream();
        new NestWriter(nest).Write(stream);
        stream.Position = 0;
        var reader = new NestReader(stream);
        var reopened = reader.Read();

        Assert.Empty(reader.Warnings);
        Assert.All(reopened.Plates.SelectMany(plate => plate.Parts), part => Assert.True(part.HasManualLeadIns));
        var posted = CIFiberReplay.Post(reopened, Etching());
        AssertReplays(program, posted);
        Assert.Equal(StripDate(expected), StripDate(posted));
    }

    // The header's third line is the time of posting.
    private static string StripDate(string output) =>
        string.Join("\n", output.Split('\n').Where((_, index) => index != 2));
}
