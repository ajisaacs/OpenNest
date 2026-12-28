using System;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// The check that a finished CI Fiber program, read back, cuts what the nest holds: programs
/// changed after posting must be refused with where they differ, and never written.
/// </summary>
public class CIFiberReadBackTests
{
    /// <summary>A 10 x 10 square with a 1 in hole at its center, both with line lead-ins.</summary>
    private static Program SquareWithHole()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.5, 5), new Vector(5, 5), RotationType.CCW));
        program.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        return program;
    }

    private static Nest NestOf(Program program, string name = "1001-88R", int quantity = 1)
    {
        var plate = new Plate(60, 120) { Quantity = quantity };
        var drawing = new Drawing(name, program);
        plate.Parts.Add(new Part(drawing, new Vector(1, 2)));
        plate.Parts.Add(new Part(drawing, new Vector(13, 2)));
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    private static void Check(Nest nest, string program, CIFiberPostConfig? config = null) =>
        new CIFiberReadBackCheck(config ?? new CIFiberPostConfig()).EnsureMatches(nest, nest.Plates.ToList(), program);

    private static string Replace(string program, string old, string with)
    {
        var at = program.IndexOf(old, StringComparison.Ordinal);
        Assert.True(at >= 0, $"The program has no {old}");
        return program[..at] + with + program[(at + old.Length)..];
    }

    [Theory]
    [InlineData("G1X1Y12\n", "G1X1Y12.01\n", "cut 2 (part \"1001-88R\") does not follow the part at move 2")]
    [InlineData("G1X11Y12\n", "", "cut 2 (part \"1001-88R\") has 4 moves, not 5")]
    [InlineData("G0X6Y7\n", "G0X6Y7.5\n", "cut 1 (part \"1001-88R\") pierces at (6, 7.5), not (6, 7)")]
    [InlineData("G41\n", "G42\n", "has compensation Right, not Left")]
    [InlineData("G3X6.5Y7I-0.5J0", "G2X6.5Y7I-0.5J0", "does not follow the part at move 2")]
    [InlineData("G3X6.5Y7I-0.5J0", "G3X6.5Y7I-0.4J0", "does not follow the part at move 2")]
    [InlineData("G3X6.5Y7I-0.5J0", "G1X6.5Y7", "does not follow the part at move 2")]
    [InlineData("V.E.X_SIZE = 120.000", "V.E.X_SIZE = 100.000", "sheet layout 1 is 100 x 60, not 120 x 60")]
    [InlineData("V.E.THICKNESS = 0.060", "V.E.THICKNESS = 0.250", "its thickness is 0.25, not 0.06")]
    [InlineData("V.E.UNIT = 1", "V.E.UNIT = 0", "it is in Millimeters, not Inches")]
    public void ChangedProgram_IsRefusedWithWhereItDiffers(string old, string with, string difference)
    {
        var nest = NestOf(SquareWithHole());
        var program = CIFiberReplay.Post(nest);
        Check(nest, program);

        var error = Assert.Throws<InvalidOperationException>(() => Check(nest, Replace(program, old, with)));

        Assert.Contains(difference, error.Message);
    }

    [Fact]
    public void MissingLastPart_IsRefused()
    {
        var nest = NestOf(SquareWithHole());
        var program = CIFiberReplay.Post(nest);
        var start = program.IndexOf("( Part #2 )", StringComparison.Ordinal);
        var end = program.LastIndexOf("( PART END )", StringComparison.Ordinal);

        var error = Assert.Throws<InvalidOperationException>(() => Check(nest, program.Remove(start, end - start)));

        Assert.Contains("has 2 cuts, not 4", error.Message);
    }

    [Fact]
    public void ProgramThatCannotBeRead_IsRefusedWithTheReadersReason()
    {
        var nest = NestOf(SquareWithHole());

        var error = Assert.Throws<InvalidOperationException>(
            () => Check(nest, "( only a comment )"));

        Assert.Contains(
            "The program holds no motion: it is not a CI Fiber program. Check", error.Message);
        Assert.IsType<PostedProgramReadException>(error.InnerException);
    }

    [Fact]
    public void MissingRepeat_IsRefused()
    {
        var program = CIFiberReplay.Post(NestOf(SquareWithHole(), quantity: 2));

        var error = Assert.Throws<InvalidOperationException>(
            () => Check(NestOf(SquareWithHole(), quantity: 3), program));

        Assert.Contains("is cut 2 times, not 3", error.Message);
    }

    [Fact]
    public void MissingHeadRaise_IsRefused()
    {
        var part = SquareWithHole();
        part.Codes.Insert(3, new Comment(HeadRaise.Marker));
        var nest = NestOf(part);
        var config = new CIFiberPostConfig { HeadRaiseCode = "M21" };
        var program = CIFiberReplay.Post(nest, config);

        var error = Assert.Throws<InvalidOperationException>(
            () => Check(nest, Replace(program, "M21\n", ""), config));

        Assert.Contains("cut 2 (part \"1001-88R\") does not raise the head", error.Message);
    }

    [Fact]
    public void ProgramThatReadsBackDifferently_IsNotWritten()
    {
        // A name that closes its comment and starts a new line puts a cut into the program.
        var nest = NestOf(SquareWithHole(), "A )\nG1X50Y50\n( B");
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "OLD PROGRAM");

            var error = Assert.Throws<InvalidOperationException>(
                () => new CIFiberPostProcessor(new CIFiberPostConfig()).Post(nest, file));

            Assert.Contains("was not written", error.Message);
            Assert.Equal("OLD PROGRAM", File.ReadAllText(file));
        }
        finally
        {
            File.Delete(file);
        }
    }
}
