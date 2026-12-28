using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.HyperthermPhoenix;

/// <summary>
/// The check that a finished Phoenix program, read back, cuts what its plate holds and never moves
/// in a state that would damage something: programs changed after posting must be refused.
/// </summary>
public class PhoenixReadBackTests
{
    /// <summary>A 10 x 10 square with a 1 in hole and an etched line, all with straight lead-ins.</summary>
    private static Nest MarkedSquareNest()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Scribe });
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.5, 5), new Vector(5, 5), RotationType.CCW));
        program.Codes.Add(new RapidMove(new Vector(-0.25, 5)));
        program.Codes.Add(new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin });
        foreach (var corner in new[]
            { new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero, new Vector(0, 5) })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var plate = new Plate(120, 60);
        plate.Parts.Add(new Part(new Drawing("1001-88R", program), new Vector(1, 1)));
        plate.Parts.Add(new Part(new Drawing("1001-88R", program), new Vector(13, 1)));
        var nest = new Nest("N26-0001") { Thickness = 0.25, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    private static string Post(Nest nest, PhoenixPostConfig? config = null)
    {
        using var stream = new MemoryStream();
        new PhoenixPostProcessor(config ?? new PhoenixPostConfig()).Post(nest, stream);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    private static string RefusalOf(Nest nest, string program) =>
        Assert.Throws<InvalidOperationException>(
            () => PhoenixReadBackCheck.EnsureMatches(nest.Plates[0], program, "program 1")).Message;

    /// <summary>Changes the first match of the pattern, which must be there.</summary>
    private static string Change(string program, string pattern, string with)
    {
        Assert.Matches(pattern, program);
        return new Regex(pattern).Replace(program, with, 1);
    }

    [Theory]
    [InlineData(@"G01X0\.Y5\.\r\n", "G01X0.Y5.01\r\n", "does not follow the part to (1, 11)")]
    [InlineData(@"G01X10\.Y0\.\r\n", "", "does not follow the part to (11, 11)")]
    [InlineData(@"G41\r\n", "G42\r\n", "has compensation Right, not Left")]
    [InlineData(@"G41\r\n", "", "has compensation None, not Left")]
    [InlineData(@"G03X-\.5Y\.5", "G02X-.5Y.5", "does not follow the part to (6.5, 6)")]
    [InlineData(@"I-\.5J0\.", "I-.4J0.", "does not follow the part to (6.5, 6)")]
    [InlineData(@"M09\r\n(.*)\r\nM10", "M07\r\n$1\r\nM08", "cuts an etch mark")]
    [InlineData(@"M08\r\n", "", "compensation ends with the torch on")]
    [InlineData(@"M07[^\r]*\r\n", "", "it cuts with the torch off")]
    [InlineData(@"M51 \(HS ON\)\r\n", "", "it rapids with height control off")]
    [InlineData(@"M08\r\nG40\r\n", "M08\r\n", "it rapids with compensation on")]
    [InlineData(@"G91\r\n", "", "the torch turns on before G20, G91 and G92")]
    [InlineData(@"M02\r\n", "", "the program does not end with M02")]
    [InlineData(@"M19\r\nM50", "G28\r\nM50", "\"G28\" is not understood")]
    public void ChangedProgram_IsRefusedWithWhatIsWrong(string pattern, string with, string fault)
    {
        var nest = MarkedSquareNest();
        var program = Post(nest);

        Assert.Contains(fault, RefusalOf(nest, Change(program, pattern, with)));
    }

    [Fact]
    public void MissingLastCut_IsRefused()
    {
        var nest = MarkedSquareNest();
        var program = Post(nest);
        var start = program.LastIndexOf("G00", StringComparison.Ordinal);
        var end = program.LastIndexOf("M19", StringComparison.Ordinal);

        Assert.Contains("has 5 cuts and marks, not 6", RefusalOf(nest, program.Remove(start, end - start)));
    }

    [Fact]
    public void TabbedPieceOnTheWrongSide_IsRefused()
    {
        var (nest, config) = PhoenixTabTests.TabbedNest();
        var program = Post(nest, config);
        var sides = Regex.Matches(program, @"\r\nG41\r\n");
        Assert.Equal(5, sides.Count);

        foreach (var side in sides.Cast<Match>())
        {
            var changed = program.Remove(side.Index, side.Length).Insert(side.Index, "\r\nG42\r\n");
            Assert.Contains("has compensation Right, not Left", RefusalOf(nest, changed));
        }
    }

    [Fact]
    public void ALineThatTakesTooLongToRead_IsRefused_AndSaysWhichMatchAndWhere()
    {
        // No line the post writes: thousands of digits where two coordinates belong, which
        // takes minutes to rule out as a move.
        var digits = new string('1', 8000);
        var program = $"G00X{digits}Y{digits}!\r\n";

        var plate = MarkedSquareNest().Plates[0];

        var refusal = Assert.Throws<InvalidOperationException>(
            () => PhoenixReadBackCheck.EnsureMatches(plate, program, "program 1"));

        Assert.Contains(
            $"program 1, line 1: it took longer than 1 s to match \"G00X{new string('1', 36)}...\" "
                + @"against the pattern ^G0([01])X(-?(?:\d+\.?\d*|\.\d+))Y(-?(?:\d+\.?\d*|\.\d+))$"
                + ", in OpenNest.Posts.HyperthermPhoenix.PhoenixProgramReader.ReadLine. Check",
            refusal.Message);
        Assert.IsType<RegexMatchTimeoutException>(refusal.InnerException?.InnerException);
    }

    [Fact]
    public void HeadLockedOvercutCutWithHeightControlOn_IsRefused()
    {
        var nest = MarkedSquareNest();
        var plate = nest.Plates[0];
        plate.CutOffs.Add(
            new CutOff(new Vector(40, 0), CutOffAxis.Vertical) { HeadLockOvercut = 1.5 });
        plate.RegenerateCutOffs(new CutOffSettings());
        var program = Post(nest);

        var unlocked = Change(program, @"M50 N\r\n(G01[^\r]*\r\nM51\(FREEZE OFF\))", "$1");

        Assert.Contains(
            "runs past the plate's edge with height control on", RefusalOf(nest, unlocked));
    }

    [Fact]
    public void ProgramThatReadsBackDifferently_IsNotWritten()
    {
        var config = new PhoenixPostConfig { MaxTableX = 0 };
        foreach (var row in config.Processes)
            row.MaterialCode = "1\r\nG00X1.Y1."; // a setting that puts a move into the program
        var dir = Directory.CreateTempSubdirectory("phoenix-read-back-").FullName;
        try
        {
            var existing = Path.Combine(dir, "JOB_001.CNC");
            File.WriteAllText(existing, "OLD PROGRAM");

            var error = Assert.Throws<InvalidOperationException>(
                () => new PhoenixPostProcessor(config).Post(MarkedSquareNest(), Path.Combine(dir, "JOB.CNC")));

            Assert.Contains("was not written", error.Message);
            Assert.Equal("OLD PROGRAM", File.ReadAllText(existing));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }
}
