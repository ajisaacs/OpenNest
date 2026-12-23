using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Posting;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.HyperthermPhoenix;

namespace OpenNest.Tests.HyperthermPhoenix;

/// <summary>
/// The Hypertherm Phoenix post: exact program text, the codes and bytes the control takes,
/// incremental motion that replays onto the source geometry, refusals and one file per plate.
/// </summary>
public class PhoenixPostProcessorTests
{
    private static readonly DateTime Date = new(2026, 12, 21);

    /// <summary>
    /// A 10 x 10 square with a 1 in hole at its center: the hole first (line lead-in from the
    /// center, one counterclockwise full circle), then the clockwise outside with a line
    /// lead-in from the left.
    /// </summary>
    private static Drawing SquareWithHole(bool reversed = false)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        var holeRotation = reversed ? RotationType.CW : RotationType.CCW;
        program.Codes.Add(new ArcMove(new Vector(5.5, 5), new Vector(5, 5), holeRotation));
        program.Codes.Add(new RapidMove(new Vector(-0.25, 5)));
        program.Codes.Add(new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin });
        var corners = new[]
        {
            new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero,
        };
        if (reversed)
            Array.Reverse(corners);
        foreach (var corner in corners.Append(new Vector(0, 5)))
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        return new Drawing("SYN-SQUARE", program);
    }

    private static Plate PlateOf(params Vector[] locations)
    {
        var drawing = SquareWithHole();
        var plate = new Plate(60, 120);
        foreach (var location in locations)
            plate.Parts.Add(new Part(drawing, location));
        return plate;
    }

    private static Nest NestOf(string material, params Plate[] plates)
    {
        var nest = new Nest("N26-0001") { Thickness = 0.25, Material = new Material(material) };
        foreach (var plate in plates)
            nest.Plates.Add(plate);
        return nest;
    }

    /// <summary>
    /// A post over <see cref="ConfigWithRow"/> with the row unedited: the shipped Mild Steel 1/4
    /// process with no Early Off, hole feeds or True Hole, so the expected text stays minimal.
    /// </summary>
    private static PhoenixPostProcessor Post() =>
        new(ConfigWithRow(_ => { })) { Clock = () => Date };

    private static byte[] PostBytes(Nest nest)
    {
        using var ms = new MemoryStream();
        Post().Post(nest, ms);
        return ms.ToArray();
    }

    private static string PostText(Nest nest) => Encoding.ASCII.GetString(PostBytes(nest));

    private const string Process =
        "G59 V502 F34\r\nG59 V503 F1\r\nG59 V504 F130\r\nG59 V505 F2\r\nG59 V506 F1\r\n"
        + "G59 V507 F29\r\nG43X0.071 (Kerf)\r\nG59 V600 F127\r\nG59 V601 F0.3\r\n"
        + "G59 V602 F200\r\nG59 V603 F0.11\r\nG59 V604 F200\r\n";

    [Fact]
    public void OnePlate_WritesTheExpectedProgram()
    {
        var text = PostText(NestOf("Mild Steel", PlateOf(new Vector(1, 1))));

        var expected =
            "(N26-0001)\r\n(DATE : 12-21-26)\r\n(MATERIAL = Mild Steel, 1/4)\r\n"
            + "(THICKNESS = .25)\r\n(PLATE SIZE = 60 X 120 )\r\n(AMPERAGE = 130)\r\n"
            + "G20\r\nG91\r\nM19 (Cancel All Stations)\r\nG92X0.Y0.\r\n"
            + "M51 (HEIGHT SENSOR ON)\r\n"
            // The hole: compensated, height sensor off, four quarter arcs.
            + "G00X6.Y6.\r\n" + Process + "G41\r\nM07\r\nM50 (HS OFF)\r\n"
            // The hole's feed comes before its lead-in, as ProNest writes it.
            + "F150 (Contour 1 Internal Feedrate)\r\n"
            + "G01X.5Y0.\r\n"
            + "G03X-.5Y.5I-.5J0.\r\nG03X-.5Y-.5I0.J-.5\r\n"
            + "G03X.5Y-.5I.5J0.\r\nG03X.5Y.5I0.J.5\r\n"
            + "M08\r\nG40\r\nM51 (HS ON)\r\n"
            // The outside.
            + "G00X-5.75Y0.\r\n" + Process + "G41\r\nM07\r\n"
            + "F150 (External Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
            + "F150 (Contour 2 External Feedrate)\r\n"
            + "G01X0.Y5.\r\nG01X10.Y0.\r\nG01X0.Y-10.\r\nG01X-10.Y0.\r\nG01X0.Y5.\r\n"
            + "M08\r\nG40\r\n"
            + "M19\r\nM50\r\nM02\r\n";
        Assert.Equal(expected, text);
    }

    [Fact]
    public void ForceIhsOnNewPart_WritesM07HsOnEachPartsFirstCutOnly()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1), new Vector(13, 1)));
        var config = ConfigWithRow(p => p.ForceIhsOnNewPart = true);

        var lines = PostText(config, nest).Split("\r\n");

        Assert.Equal(2, lines.Count(l => l == "M07 HS"));
        Assert.Equal(2, lines.Count(l => l == "M07"));
        // Each part's first cut is its hole; the outside after it gets plain M07.
        Assert.Equal("M07 HS", lines[Array.IndexOf(lines, "M50 (HS OFF)") - 1]);
        Assert.False(new PhoenixProcess().ForceIhsOnNewPart);
        Assert.DoesNotContain("M07 HS", PostText(nest));
    }

    [Fact]
    public void PlateSize_WritesTheYExtentFirst()
    {
        // 60 wide (Y) by 120 long (X): the machine's programs name the Y extent first.
        var text = PostText(NestOf("Mild Steel", PlateOf(new Vector(1, 1))));

        Assert.Contains("\r\n(PLATE SIZE = 60 X 120 )\r\n", text);
    }

    [Fact]
    public void Program_UsesOnlyCodesTheControlRuns()
    {
        var allowed = new HashSet<string>
        {
            "G00", "G01", "G02", "G03", "G20", "G40", "G41", "G42", "G43", "G59", "G91", "G92",
            "M02", "M07", "M08", "M09", "M10", "M19", "M36", "M37", "M50", "M51",
        };
        var drawing = MarkedSquare();
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.Parts.Add(new Part(drawing, new Vector(13, 1)));
        var text = PostText(NestOf("Mild Steel", plate));
        var code = Regex.Replace(text, @"\([^)]*\)", "");

        var words = Regex.Matches(code, @"[GM]\d+").Select(m => m.Value).ToList();

        Assert.NotEmpty(words);
        Assert.Contains("M09", words);
        Assert.All(words, word => Assert.Contains(word, allowed));
    }

    /// <summary>
    /// <see cref="SquareWithHole"/> with a 1 in etch line from (2, 2) after its outside, so a
    /// post that etches first must move it ahead of the cuts.
    /// </summary>
    private static Drawing MarkedSquare()
    {
        var program = SquareWithHole().Program;
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Scribe });
        return new Drawing("SYN-MARKED", program);
    }

    [Fact]
    public void Marks_AreEtchedFirstInPartOrderAfterTheHeaderProcess()
    {
        var drawing = MarkedSquare();
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.Parts.Add(new Part(drawing, new Vector(13, 1)));

        var text = PostText(NestOf("Mild Steel", plate));

        var station =
            "G59 V502 F34\r\nG59 V503 F1\r\nG59 V504 F130\r\nG59 V505 F2\r\nG59 V506 F1\r\n"
            + "G59 V507 F29\r\nG43X0.071 (Kerf)\r\n";
        var expected =
            "G92X0.Y0.\r\nM51 (HEIGHT SENSOR ON)\r\n" + station
            + "M36T1 (Select Plasma Process)\r\nM37T1 (Activate Plasma 1)\r\n"
            + "G00X3.Y3.\r\nF120\r\nM09\r\nG01X1.Y0.\r\nM10\r\n"
            + "G00X11.Y0.\r\nF120\r\nM09\r\nG01X1.Y0.\r\nM10\r\n"
            + "G40\r\n"
            + "G00X-10.Y3.\r\n" + Process + "G41\r\nM07\r\n";
        Assert.Contains(expected, text);
        Assert.Equal(2, Regex.Matches(text, "\r\nM09\r\n").Count);
        Assert.True(text.IndexOf("M10\r\nG40\r\n") < text.IndexOf("M07"));
    }

    [Fact]
    public void NoMarks_HeaderEndsWithTheHeightSensor()
    {
        var text = PostText(NestOf("Mild Steel", PlateOf(new Vector(1, 1))));

        Assert.Contains("M51 (HEIGHT SENSOR ON)\r\nG00X6.Y6.\r\nG59 V502 F34\r\n", text);
        Assert.DoesNotContain("M36T1", text);
        Assert.DoesNotContain("M37T1", text);
        Assert.DoesNotContain("M09", text);
    }

    [Fact]
    public void Program_IsAsciiCrlfWithNoBom()
    {
        var bytes = PostBytes(NestOf("Mild Steel", PlateOf(new Vector(1, 1))));

        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB);
        Assert.All(bytes, b => Assert.InRange(b, (byte)1, (byte)127));
        var text = Encoding.ASCII.GetString(bytes);
        Assert.EndsWith("M02\r\n", text);
        Assert.Equal(text.Split('\n').Length - 1, Regex.Matches(text, "\r\n").Count);
        Assert.DoesNotContain(" \r\n", text);
    }

    [Fact]
    public void Replay_EndsEveryMoveOnTheSourceGeometry()
    {
        // Off-grid locations make every rounded position differ from the source.
        var plate = PlateOf(new Vector(1.23456, 2.34567), new Vector(13.98765, 1.11111),
            new Vector(25.55555, 14.44444));
        var text = PostText(NestOf("Mild Steel", plate));

        var expected = new List<(Vector End, Vector? Center)>();
        var start = Vector.Zero;
        foreach (var contour in plate.CutParts.SelectMany(PostContours.Extract))
        {
            expected.Add((contour.Pierce, null));
            start = contour.Pierce;
            var motions = new[] { contour.LeadIn }.Concat(contour.LeadInExtra)
                .Concat(contour.Cuts).Where(m => m != null);
            foreach (var motion in motions)
            {
                if (motion is ArcMove arc && arc.EndPoint.DistanceTo(start) < 1e-9)
                {
                    var radius = start - arc.CenterPoint;
                    for (var q = 0; q < 4; q++)
                    {
                        radius = new Vector(-radius.Y, radius.X);
                        expected.Add((arc.CenterPoint + radius, arc.CenterPoint));
                    }
                }
                else
                {
                    expected.Add((motion.EndPoint, (motion as ArcMove)?.CenterPoint));
                }
                start = motion.EndPoint;
            }
        }

        var replayed = Replay(text);

        Assert.Equal(expected.Count, replayed.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.True(expected[i].End.DistanceTo(replayed[i].End) <= 0.0015, $"move {i} end");
            if (expected[i].Center is { } center)
                Assert.True(center.DistanceTo(replayed[i].Center!.Value) <= 0.0015, $"arc {i}");
        }
    }

    /// <summary>Absolute end (and arc center) of every G00-G03 block after the header.</summary>
    private const string MovePattern =
        @"^G0([0-3])X(-?[\d.]+)Y(-?[\d.]+)(?:I(-?[\d.]+)J(-?[\d.]+))?$";

    private static List<(Vector End, Vector? Center)> Replay(string text)
    {
        var moves = new List<(Vector, Vector?)>();
        var position = Vector.Zero;
        foreach (var line in text.Split("\r\n"))
        {
            var match = Regex.Match(line, MovePattern);
            if (!match.Success)
                continue;
            Vector? center = match.Groups[4].Success
                ? position + new Vector(Number(match.Groups[4].Value),
                    Number(match.Groups[5].Value))
                : null;
            position += new Vector(Number(match.Groups[2].Value), Number(match.Groups[3].Value));
            moves.Add((position, center));
        }
        return moves;
    }

    private static double Number(string text) => double.Parse(text, CultureInfo.InvariantCulture);

    [Fact]
    public void UnmappedMaterial_IsRefusedAndLeavesTheExistingFile()
    {
        var dir = Directory.CreateTempSubdirectory("phoenix-post-").FullName;
        try
        {
            var existing = Path.Combine(dir, "JOB_001.CNC");
            var old = Encoding.ASCII.GetBytes("OLD PROGRAM\r\n");
            File.WriteAllBytes(existing, old);
            var nest = NestOf("Aluminum", PlateOf(new Vector(1, 1)));

            var error = Assert.Throws<InvalidOperationException>(
                () => Post().Post(nest, Path.Combine(dir, "JOB.CNC")));

            Assert.Contains("'Aluminum'", error.Message);
            Assert.Contains("0.25 in", error.Message);
            Assert.Contains("Hypertherm Phoenix post's process table", error.Message);
            Assert.Equal(old, File.ReadAllBytes(existing));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ZeroOutsideFeed_IsRefusedAndLeavesTheExistingFile()
    {
        var dir = Directory.CreateTempSubdirectory("phoenix-post-").FullName;
        try
        {
            var existing = Path.Combine(dir, "JOB_001.CNC");
            var old = Encoding.ASCII.GetBytes("OLD PROGRAM\r\n");
            File.WriteAllBytes(existing, old);
            var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));
            var post = new PhoenixPostProcessor(ConfigWithRow(p => p.ExternalFeed = 0))
            {
                Clock = () => Date,
            };

            var error = Assert.Throws<InvalidOperationException>(
                () => post.Post(nest, Path.Combine(dir, "JOB.CNC")));

            Assert.Contains("Outside feed", error.Message);
            Assert.Equal(old, File.ReadAllBytes(existing));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ShippedTable_TakesASheetWithItsLongSideAlongY()
    {
        Assert.Contains("(PLATE SIZE = 144 X 72 )", PostText(new PhoenixPostConfig(), SheetNest(144, 72)));
    }

    [Theory]
    [InlineData(72, 144, "Plate 1 length 144 exceeds maximum table X 72. It fits turned 90°: use Plate > Rotate.")]
    [InlineData(144.25, 72, "Plate 1 width 144.25 exceeds maximum table Y 144.")]
    [InlineData(96, 96, "Plate 1 length 96 exceeds maximum table X 72.")]
    public void PlateLargerThanTheTable_IsRefusedAndLeavesTheExistingFile(double width, double length, string message)
    {
        var dir = Directory.CreateTempSubdirectory("phoenix-post-").FullName;
        try
        {
            var existing = Path.Combine(dir, "JOB_001.CNC");
            File.WriteAllText(existing, "OLD PROGRAM");

            var error = Assert.Throws<InvalidOperationException>(() =>
                new PhoenixPostProcessor(new PhoenixPostConfig())
                    .Post(SheetNest(width, length), Path.Combine(dir, "JOB.CNC")));

            Assert.Equal(message, error.Message);
            Assert.Equal("OLD PROGRAM", File.ReadAllText(existing));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    private static Nest SheetNest(double width, double length)
    {
        var plate = PlateOf(new Vector(1, 1));
        plate.Size = new Size(width, length);
        return NestOf("Mild Steel", plate);
    }

    [Fact]
    public void MetricNest_IsRefused()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));
        nest.Units = Units.Millimeters;

        Assert.Throws<InvalidOperationException>(() => PostBytes(nest));
    }

    [Fact]
    public void TwoPlates_WriteOneNumberedFileEach()
    {
        var dir = Directory.CreateTempSubdirectory("phoenix-post-").FullName;
        try
        {
            var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)), PlateOf(new Vector(2, 2)));
            var post = Post();
            var path = Path.Combine(dir, "JOB.cnc");

            post.Post(nest, path);

            var files = new[] { "JOB_001.CNC", "JOB_002.CNC" }.Select(f => Path.Combine(dir, f))
                .ToArray();
            Assert.Equal(files, post.GetOutputFiles(nest, path));
            Assert.StartsWith("(N26-0001)\r\n", File.ReadAllText(files[0]));
            Assert.Contains("\r\nG00X6.Y6.\r\n", File.ReadAllText(files[0]));
            Assert.Contains("\r\nG00X7.Y7.\r\n", File.ReadAllText(files[1]));
            Assert.Throws<InvalidOperationException>(() => PostBytes(nest));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void EmptyPlate_IsSkippedAndTakesNoNumber()
    {
        var dir = Directory.CreateTempSubdirectory("phoenix-post-").FullName;
        try
        {
            var nest = NestOf("Mild Steel",
                PlateOf(new Vector(1, 1)), new Plate(60, 120), PlateOf(new Vector(2, 2)));

            Post().Post(nest, Path.Combine(dir, "JOB.cnc"));

            var files = Directory.GetFiles(dir).Select(Path.GetFileName).Order().ToArray();
            Assert.Equal(new[] { "JOB_001.CNC", "JOB_002.CNC" }, files);
            Assert.Contains("\r\nG00X6.Y6.\r\n", File.ReadAllText(Path.Combine(dir, files[0])));
            Assert.Contains("\r\nG00X7.Y7.\r\n", File.ReadAllText(Path.Combine(dir, files[1])));
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void OnePlate_StillGetsTheFirstNumber()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));

        Assert.Equal(new[] { Path.Combine("out", "JOB_001.CNC") },
            Post().GetOutputFiles(nest, Path.Combine("out", "JOB.CNC")));
    }

    [Fact]
    public void FullCircle_BecomesFourQuarterArcs()
    {
        var lines = PostText(NestOf("Mild Steel", PlateOf(new Vector(1, 1)))).Split("\r\n");

        var arcs = lines.Where(l => l.StartsWith("G02") || l.StartsWith("G03")).ToList();

        Assert.Equal(4, arcs.Count);
        Assert.All(arcs, arc => Assert.StartsWith("G03", arc));
    }

    /// <summary>A one-part nest of <paramref name="program"/> placed at (1, 1).</summary>
    private static Nest NestOfProgram(Program program, bool cutOff = false)
    {
        var plate = new Plate(60, 120);
        var drawing = new Drawing("SYN-SHAPE", program) { IsCutOff = cutOff };
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        return NestOf("Mild Steel", plate);
    }

    private static List<string> MotionLines(string text) =>
        text.Split("\r\n").Where(l => Regex.IsMatch(l, "^G0[0-3]X")).ToList();

    private static Vector OnCircle(double angle) =>
        new(5 + 0.5 * System.Math.Cos(angle), 5 + 0.5 * System.Math.Sin(angle));

    [Fact]
    public void NearFullArc_BecomesFourQuarterArcsNotOneZeroLengthBlock()
    {
        // Ends 0.0002 in short of its start: the rounded delta is zero, so a single block
        // would read as a full circle on the control (and the hole cut twice).
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(OnCircle(-0.0004), new Vector(5, 5), RotationType.CCW));

        var moves = MotionLines(PostText(NestOfProgram(program)));

        Assert.Equal(
            new[]
            {
                "G00X6.Y6.", "G01X.5Y0.", "G03X-.5Y.5I-.5J0.", "G03X-.5Y-.5I0.J-.5",
                "G03X.5Y-.5I.5J0.", "G03X.5Y.5I0.J.5",
            },
            moves);
    }

    [Fact]
    public void ZeroLengthArcAndLine_AreDropped()
    {
        // A 0.0004 rad arc and a 0.0001 in line both round to no move: neither is written,
        // and the next move still lands on the source geometry.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(OnCircle(0.0004), new Vector(5, 5), RotationType.CCW));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5.0003)));
        program.Codes.Add(new LinearMove(new Vector(7.5, 5.0003)));

        var moves = MotionLines(PostText(NestOfProgram(program)));

        Assert.Equal(new[] { "G00X6.Y6.", "G01X.5Y0.", "G01X2.Y0." }, moves);
    }

    [Fact]
    public void OpenPolylinePart_GetsNoCompensationOrHoleHandling()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(4, 0)));
        program.Codes.Add(new LinearMove(new Vector(4, 3)));

        var lines = PostText(NestOfProgram(program)).Split("\r\n");

        Assert.DoesNotContain("G41", lines);
        Assert.DoesNotContain("G42", lines);
        Assert.DoesNotContain("M50 (HS OFF)", lines);
        Assert.DoesNotContain(lines, l => l.Contains("Internal"));
    }

    [Fact]
    public void OpenSlitInsideAPart_IsNotCompensatedOrCutAsAHole()
    {
        var program = SquareWithHole().Program;
        program.Codes.Add(new RapidMove(new Vector(3, 3)));
        program.Codes.Add(new LinearMove(new Vector(3, 7)));

        var lines = PostText(NestOfProgram(program)).Split("\r\n");

        // Only the round hole and the outside are compensated; only the hole is a hole.
        Assert.Equal(2, lines.Count(l => l == "G41"));
        Assert.Single(lines, "M50 (HS OFF)");
        Assert.Single(lines, l => l.Contains("Internal Feedrate"));
        var slit = Array.IndexOf(lines, "G00X3.Y-2.");
        Assert.True(slit > 0);
        Assert.Equal("M07", lines[slit + 13]);
    }

    [Fact]
    public void TabbedOutside_KeepsCompensationOnBothPieces()
    {
        // The 10 x 10 outside with a 2 in tab (suppressed move) on its top edge: the tab splits
        // it into two open pieces that are still the part's outline.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(-0.25, 5)));
        program.Codes.Add(new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(new Vector(0, 10)));
        program.Codes.Add(new LinearMove(new Vector(4, 10)));
        program.Codes.Add(new LinearMove(new Vector(6, 10)) { Suppressed = true });
        foreach (var corner in new[]
        {
            new Vector(10, 10), new Vector(10, 0), Vector.Zero, new Vector(0, 5),
        })
            program.Codes.Add(new LinearMove(corner));

        var lines = PostText(NestOfProgram(program)).Split("\r\n");

        Assert.Equal(2, lines.Count(l => l == "G41"));
        Assert.DoesNotContain("G42", lines);
        Assert.DoesNotContain("M50 (HS OFF)", lines);
        // The tab is crossed with the beam off.
        Assert.Contains("G00X2.Y0.", lines);
    }

    [Fact]
    public void SinglePassCommonLine_IsRefused()
    {
        var program = SquareWithHole().Program;
        program.Codes.Add(new RapidMove(new Vector(12, 0)));
        program.Codes.Add(new LinearMove(new Vector(12, 10)) { Layer = LayerType.CommonLine });

        var error = Assert.Throws<InvalidOperationException>(
            () => PostBytes(NestOfProgram(program)));

        Assert.Contains("cuts a common line once", error.Message);
    }

    /// <summary>The text after the last contour's process block.</summary>
    private static string LastContour(string text) =>
        text.Substring(text.LastIndexOf("G59 V604 F200\r\n") + "G59 V604 F200\r\n".Length);

    [Fact]
    public void OpenCut_GetsNoFeedAndEndsWithG40()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(4, 0)));
        program.Codes.Add(new LinearMove(new Vector(4, 3)));

        var text = PostText(NestOfProgram(program));

        Assert.Equal("M07\r\nG01X4.Y0.\r\nG01X0.Y3.\r\nM08\r\nG40\r\nM19\r\nM50\r\nM02\r\n",
            LastContour(text));
    }

    [Fact]
    public void CutOff_GetsNoFeedNoCompensationAndEndsWithG40()
    {
        var plate = PlateOf(new Vector(1, 1));
        var cutOff = new CutOff(new Vector(20, 0), CutOffAxis.Vertical);
        cutOff.Regenerate(plate, new CutOffSettings());
        plate.Parts.Add(new Part(cutOff.Drawing, Vector.Zero));

        var text = PostText(NestOf("Mild Steel", plate));

        Assert.Matches(@"^M07\r\n(G01X[^\r\n]+\r\n)+M08\r\nG40\r\nM19\r\nM50\r\nM02\r\n$",
            LastContour(text));
        Assert.Equal(2, Regex.Matches(text, @"\r\nF150 \(Contour").Count);
    }

    [Fact]
    public void HeadLockedCutOff_FreezesTheHeadForTheOvercut()
    {
        var plate = PlateOf(new Vector(1, 1));
        plate.CutOffs.Add(new CutOff(new Vector(40, 0), CutOffAxis.Vertical)
        {
            HeadLockOvercut = 1.5,
        });
        plate.RegenerateCutOffs(new CutOffSettings());

        var text = PostText(NestOf("Mild Steel", plate));

        Assert.Equal(
            "M07\r\nG01X0.Y60.\r\nM50 N\r\nG01X0.Y1.5\r\nM51(FREEZE OFF)\r\nM08\r\nG40\r\n"
                + "M19\r\nM50\r\nM02\r\n",
            LastContour(text));
    }

    [Fact]
    public void RetractToTransferHeight_EndsCutsWithAClearRapidWithM08Rt()
    {
        var config = ConfigWithRow(p => p.RetractToTransferHeight = true);
        var nest = HolesNest(false, (2, 5, 0.5), (5, 5, 0.5), (8, 5, 0.5));

        var lines = PostText(config, nest).Split("\r\n");
        var plain = PostText(nest).Split("\r\n");

        // The third hole's rapid to the outside crosses the first two holes; the outside is last.
        Assert.Equal(new[] { "M08 RT", "M08 RT", "M08", "M08" },
            lines.Where(l => l.StartsWith("M08")));
        Assert.Contains("G03X.25Y.25I0.J.25\r\nM08 RT\r\nG40\r\nM51 (HS ON)\r\nG00X2.75Y0.\r\n",
            string.Join("\r\n", lines));
        Assert.DoesNotContain("M08 RT", plain);
    }

    [Fact]
    public void RetractToTransferHeight_IsNeverWrittenAfterAnOpenCutOrACutOff()
    {
        var config = ConfigWithRow(p => p.RetractToTransferHeight = true);
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(8, 3)));
        program.Codes.Add(new LinearMove(new Vector(8, 7)));
        AddHole(program, new Vector(5, 5), 0.25, false);
        AddOutside(program, false);
        var nest = NestOfProgram(program);
        var cutOff = new CutOff(new Vector(20, 0), CutOffAxis.Vertical);
        cutOff.Regenerate(nest.Plates[0], new CutOffSettings());
        nest.Plates[0].Parts.Add(new Part(cutOff.Drawing, Vector.Zero));

        var lines = PostText(config, nest).Split("\r\n");

        // Open slit (clear rapid, still plain), hole (RT), outside (next is a cut-off), cut-off.
        Assert.Equal(new[] { "M08", "M08 RT", "M08", "M08" },
            lines.Where(l => l.StartsWith("M08")));
    }

    /// <summary>The shipped settings without the table limit, which these X-long plates exceed.</summary>
    private static PhoenixPostConfig AnyTableSize() => new() { MaxTableX = 0, MaxTableY = 0 };

    /// <summary>
    /// The default config with a copy of its Mild Steel 1/4 row, edited, ahead of it, no Early Off
    /// unless the edit sets one, and no hole feeds or True Hole rows, so holes cut at the row's
    /// own Hole feed.
    /// </summary>
    private static PhoenixPostConfig ConfigWithRow(Action<PhoenixProcess> edit)
    {
        var config = AnyTableSize();
        config.HoleFeedClasses.Clear();
        config.TrueHoles.Clear();
        var row = JsonSerializer.Deserialize<PhoenixProcess>(
            JsonSerializer.Serialize(config.Find("Mild Steel", 0.25)))!;
        row.EarlyOff = null;
        edit(row);
        config.Processes.Insert(0, row);
        return config;
    }

    private static string PostText(PhoenixPostConfig config, Nest nest)
    {
        using var ms = new MemoryStream();
        new PhoenixPostProcessor(config) { Clock = () => Date }.Post(nest, ms);
        return Encoding.ASCII.GetString(ms.ToArray());
    }

    [Fact]
    public void Numbers_RoundHalfAwayFromZero()
    {
        var config = ConfigWithRow(p => p.Thickness = 0.3125);
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1.0625, 1)));
        nest.Thickness = 0.3125;

        var text = PostText(config, nest);

        Assert.Contains("\r\n(THICKNESS = .313)\r\n", text);
        Assert.Contains("\r\nG00X6.063Y6.\r\n", text);
    }

    [Fact]
    public void ThicknessComment_IsTheProcessRowsThickness()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));
        nest.Thickness = 0.2509;

        Assert.Contains("\r\n(THICKNESS = .25)\r\n", PostText(nest));
    }

    [Fact]
    public void Comments_CannotBeClosedEarlyOrCarryNonAscii()
    {
        var config = ConfigWithRow(p => p.MaterialName = "Mild (A36) Steel");
        var nest = NestOf("Mild (A36) Steel", PlateOf(new Vector(1, 1)));
        nest.Name = "JOB (A) \u00e9";

        var text = PostText(config, nest);

        Assert.StartsWith("(JOB [A] -)\r\n", text);
        Assert.Contains("\r\n(MATERIAL = Mild [A36] Steel, 1/4)\r\n", text);
    }

    [Fact]
    public void Feeds_KeepOneDecimal()
    {
        var config = ConfigWithRow(p =>
        {
            p.ExternalFeed = 52.8;
            p.InternalFeed = 79.25;
        });
        config.MarkFeed = 120.25;
        var drawing = MarkedSquare();
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));

        var lines = PostText(config, NestOf("Mild Steel", plate)).Split("\r\n");

        Assert.Contains("F120.3", lines);
        Assert.Contains("F79.3 (Contour 1 Internal Feedrate)", lines);
        Assert.Contains("F52.8 (External Lead-in Feedrate)", lines);
        Assert.Contains("F52.8 (Contour 2 External Feedrate)", lines);
    }

    [Fact]
    public void ReversedWinding_IsCompensatedOnTheOtherSide()
    {
        var drawing = SquareWithHole(reversed: true);
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));

        var lines = PostText(NestOf("Mild Steel", plate)).Split("\r\n");

        Assert.DoesNotContain("G41", lines);
        Assert.Equal(2, lines.Count(l => l == "G42"));
    }

    /// <summary>The square with <paramref name="marker"/> before the rapid to its outside.</summary>
    private static Nest HeadRaisedNest(string marker)
    {
        var program = SquareWithHole().Program;
        var rapid = program.Codes.FindIndex(c => c is RapidMove r && r.EndPoint.X < 0);
        program.Codes.Insert(rapid, new Comment(marker));
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-SQUARE", program), new Vector(1, 1)));
        return NestOf("Mild Steel", plate);
    }

    [Fact]
    public void SafetyHeadRaise_IsRefusedWithThePlanCuttingSetting()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => PostBytes(HeadRaisedNest(HeadRaise.SafetyMarker)));

        Assert.Equal(
            "Part 'SYN-SQUARE' has rapids Plan Cutting marked for the safety head raise "
                + "(longer than \"Safety raise rapids over:\"), but the Hypertherm Phoenix "
                + "post cannot raise the head. In Plan Cutting, click Leads & Tabs\u2026, set "
                + "\"Safety raise rapids over:\" under Head raise to 0, then Replan and Apply.",
            error.Message);
    }

    [Fact]
    public void HeadRaiseOverCutParts_IsRefusedWithThePartOrderRemedy()
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => PostBytes(HeadRaisedNest(HeadRaise.Marker)));

        Assert.Equal(
            "Part 'SYN-SQUARE' has a rapid Plan Cutting marked to raise the head over parts "
                + "already cut, but the Hypertherm Phoenix post cannot raise the head. In Plan "
                + "Cutting, clear \"Keep current part order\" and Replan so the rapids avoid cut "
                + "parts, then Apply.",
            error.Message);
    }

    /// <summary>
    /// Adds a counterclockwise round hole: pierce at the centre, a radial line lead-in to the
    /// right, one full circle and, optionally, a 45-degree 0.125 in lead-out.
    /// </summary>
    private static void AddHole(Program program, Vector center, double radius, bool leadOut)
    {
        var start = new Vector(center.X + radius, center.Y);
        program.Codes.Add(new RapidMove(center));
        program.Codes.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(start, center, RotationType.CCW));
        if (leadOut)
        {
            var end = new Vector(start.X - 0.088, start.Y + 0.088);
            program.Codes.Add(new LinearMove(end) { Layer = LayerType.Leadout });
        }
    }

    /// <summary>Adds the clockwise 10 x 10 outside of <see cref="SquareWithHole"/>.</summary>
    private static void AddOutside(Program program, bool leadOut)
    {
        program.Codes.Add(new RapidMove(new Vector(-0.25, 5)));
        program.Codes.Add(new LinearMove(new Vector(0, 5)) { Layer = LayerType.Leadin });
        var corners = new[]
        {
            new Vector(0, 10), new Vector(10, 10), new Vector(10, 0), Vector.Zero, new Vector(0, 5),
        };
        foreach (var corner in corners)
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        if (leadOut)
            program.Codes.Add(new LinearMove(new Vector(0.088, 5.088)) { Layer = LayerType.Leadout });
    }

    /// <summary>A nest of one part with the given round holes (centre, diameter) and outside.</summary>
    private static Nest HolesNest(bool leadOuts, params (double X, double Y, double D)[] holes)
    {
        var program = new Program(Mode.Absolute);
        foreach (var (x, y, d) in holes)
            AddHole(program, new Vector(x, y), d / 2, leadOuts);
        AddOutside(program, leadOuts);
        return NestOfProgram(program);
    }

    [Fact]
    public void Hole_WithEarlyOffAndLeadOut_FreezesTheHeadBeforeTheLeadOut()
    {
        var config = ConfigWithRow(p => p.EarlyOff = 0.083);
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(5, 5), 0.25, leadOut: true);
        AddOutside(program, leadOut: false);
        var nest = NestOfProgram(program);

        var text = PostText(config, nest);

        var expected =
            "M51 (HEIGHT SENSOR ON)\r\nG00X6.Y6.\r\n" + Process + "G41\r\nM07\r\nM50 (HS OFF)\r\n"
            + "F150 (Contour 1 Internal Feedrate)\r\nG01X.25Y0.\r\n"
            + "G03X-.25Y.25I-.25J0.\r\nG03X-.25Y-.25I0.J-.25\r\n"
            + "G03X.25Y-.25I.25J0.\r\nG03X.25Y.25I0.J.25\r\n"
            + "M50 H-0.083 (Early Off)\r\nM50 (Head Freeze External)\r\nG01X-.088Y.088\r\n"
            + "M08\r\nG40\r\nM51 (HS ON)\r\n"
            + "G00X-5.412Y-.088\r\n" + Process + "G41\r\nM07\r\n"
            + "F150 (External Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
            + "F150 (Contour 2 External Feedrate)\r\n"
            + "G01X0.Y5.\r\nG01X10.Y0.\r\nG01X0.Y-10.\r\nG01X-10.Y0.\r\nG01X0.Y5.\r\n"
            + "M08\r\nG40\r\nM19\r\nM50\r\nM02\r\n";
        Assert.EndsWith(expected, text);
    }

    [Fact]
    public void Hole_WithAnOvercut_StopsEarlyAndFreezesWhereTheContourCloses()
    {
        var config = ConfigWithRow(p => p.EarlyOff = 0.083);
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(5, 5), 0.25, leadOut: false);
        // A quarter-turn overcut past the hole's start, then the lead-out.
        program.Codes.Add(new ArcMove(new Vector(5, 5.25), new Vector(5, 5), RotationType.CCW));
        program.Codes.Add(new LinearMove(new Vector(4.912, 5.162)) { Layer = LayerType.Leadout });
        AddOutside(program, leadOut: false);

        var text = PostText(config, NestOfProgram(program));

        Assert.Contains(
            "G03X.25Y-.25I.25J0.\r\nG03X.25Y.25I0.J.25\r\n"
                + "M50 H-0.083 (Early Off)\r\nM50 (Head Freeze External)\r\n"
                + "G03X-.25Y.25I-.25J0.\r\nG01X-.088Y-.088\r\nM08\r\nG40\r\nM51 (HS ON)\r\n",
            text);
    }

    [Fact]
    public void EarlyOffOfZero_IsOff()
    {
        var config = ConfigWithRow(p => p.EarlyOff = 0);

        var text = PostText(config, HolesNest(true, (5, 5, 0.5)));

        Assert.DoesNotContain("Early Off", text);
        Assert.DoesNotContain("M50 H", text);
        Assert.Equal(2, Regex.Matches(text, @"\r\nM50 \(Head Freeze External\)").Count);
    }

    [Fact]
    public void External_FreezesTheHeadOnlyWhenItHasALeadOutAndTurnsItBackOnAfter()
    {
        var withLeadOut = PostText(HolesNest(true, (5, 5, 0.5)));
        var without = PostText(HolesNest(false, (5, 5, 0.5)));

        // Every M50 is paired with an M51 after the cut's M08 / G40, as ProNest writes it.
        Assert.EndsWith(
            "G01X0.Y5.\r\nG01X10.Y0.\r\nG01X0.Y-10.\r\nG01X-10.Y0.\r\nG01X0.Y5.\r\n"
                + "M50 (Head Freeze External)\r\nG01X.088Y.088\r\nM08\r\nG40\r\nM51 (HS ON)\r\n"
                + "M19\r\nM50\r\nM02\r\n",
            withLeadOut);
        Assert.EndsWith("G01X0.Y5.\r\nM08\r\nG40\r\nM19\r\nM50\r\nM02\r\n", without);
        // No Early Off without a process setting; the hole's lead-out is frozen too.
        Assert.Equal(2, Regex.Matches(withLeadOut, @"\r\nM50 \(Head Freeze External\)").Count);
        Assert.DoesNotContain("Early Off", withLeadOut);
        Assert.DoesNotContain("Head Freeze", without);
    }

    [Fact]
    public void SecondHoleInARow_TurnsTheHeightSensorOffBeforeItsProcessBlock()
    {
        var text = PostText(HolesNest(false, (3, 5, 0.5), (7, 5, 0.5)));

        Assert.Contains("M51 (HEIGHT SENSOR ON)\r\nG00X4.Y6.\r\nG59 V502 F34\r\n", text);
        Assert.Contains("M51 (HS ON)\r\nG00X3.75Y0.\r\nM50 (HS OFF)\r\nG59 V502 F34\r\n", text);
        Assert.Contains("M51 (HS ON)\r\nG00X-7.5Y0.\r\nG59 V502 F34\r\n", text);
        Assert.Single(Regex.Matches(text, @"Y0\.\r\nM50 \(HS OFF\)\r\nG59"));
    }

    [Fact]
    public void HoleFeedClasses_PickTheFirstClassAtOrAboveTheHoleSize()
    {
        var config = ConfigWithRow(p => p.InternalFeed = 99);
        foreach (var (maxSize, factor) in new[] { (0.5, 0.4), (1.0, 0.8) })
        {
            config.HoleFeedClasses.Add(new PhoenixHoleFeedClass
            {
                MaterialName = "Mild Steel",
                Thickness = 0.25,
                Amps = 130,
                MaxSize = maxSize,
                Factor = factor,
            });
        }
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(3, 3), 0.25, false);
        AddHole(program, new Vector(7, 3), 0.251, false);
        // A 1.2 x 0.6 slot: sized by its longer side, above every class.
        program.Codes.Add(new RapidMove(new Vector(4.4, 7)));
        foreach (var corner in new[]
        {
            new Vector(5.6, 7), new Vector(5.6, 7.6), new Vector(4.4, 7.6), new Vector(4.4, 7),
        })
            program.Codes.Add(new LinearMove(corner));
        AddOutside(program, false);

        var lines = PostText(config, NestOfProgram(program)).Split("\r\n");

        Assert.Contains("F60 (Contour 1 Internal Feedrate)", lines);
        Assert.Contains("F120 (Contour 2 Internal Feedrate)", lines);
        Assert.Contains("F150 (Contour 3 Internal Feedrate)", lines);
    }

    [Fact]
    public void WriteFeedsOff_WritesNoFeedEarlyOffOrHeadFreeze()
    {
        var config = ConfigWithRow(p =>
        {
            p.WriteFeeds = false;
            p.EarlyOff = 0.083;
        });

        var text = PostText(config, HolesNest(true, (5, 5, 0.5)));

        Assert.EndsWith(
            "G41\r\nM07\r\nG01X.25Y0.\r\nG01X0.Y5.\r\nG01X10.Y0.\r\nG01X0.Y-10.\r\nG01X-10.Y0.\r\n"
                + "G01X0.Y5.\r\nG01X.088Y.088\r\nM08\r\nG40\r\nM19\r\nM50\r\nM02\r\n",
            text);
        Assert.Contains("M07\r\nM50 (HS OFF)\r\nG01X.25Y0.\r\n", text);
        Assert.DoesNotContain(text.Split("\r\n"), l => l.StartsWith('F'));
        Assert.DoesNotContain("Early Off", text);
        Assert.DoesNotContain("Head Freeze", text);
    }

    [Fact]
    public void FreezeHoles_HoldsTheTorchHeightForTheWholeHole()
    {
        var config = ConfigWithRow(p =>
        {
            p.FreezeHoles = true;
            p.WriteHoleFeeds = false;
            p.EarlyOff = 0.053;
        });
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(5, 5), 0.094, leadOut: false);
        program.Codes.Add(new LinearMove(new Vector(5, 5)) { Layer = LayerType.Leadout });
        AddOutside(program, leadOut: false);

        var text = PostText(config, NestOfProgram(program));

        Assert.Contains(
            "G41\r\nM07\r\nM50 (HS OFF)\r\nM50 N\r\nG01X.094Y0.\r\n"
                + "G03X-.094Y.094I-.094J0.\r\nG03X-.094Y-.094I0.J-.094\r\n"
                + "G03X.094Y-.094I.094J0.\r\nG03X.094Y.094I0.J.094\r\n"
                + "M50 H-0.053 (Early Off)\r\nM50 (Head Freeze External)\r\nG01X-.094Y0.\r\n"
                // One M51 turns height control back on (CFF [FORCE AHCON], l.8157-8168).
                + "M08\r\nG40\r\nM51(FREEZE OFF)\r\nG00",
            text);
        Assert.DoesNotContain("M51 (HS ON)", text);
        // The outside is not frozen.
        Assert.Single(Regex.Matches(text, "\r\nM50 N\r\n"));
        Assert.Single(Regex.Matches(text, @"\r\nM51\(FREEZE OFF\)\r\n"));
    }

    [Fact]
    public void HoleFeedsNotWritten_KeepsOutsideFeedsEarlyOffAndHeadFreeze()
    {
        var config = ConfigWithRow(p =>
        {
            p.WriteHoleFeeds = false;
            p.EarlyOff = 0.083;
        });

        var text = PostText(config, HolesNest(true, (5, 5, 0.5)));

        Assert.DoesNotContain("Internal Feedrate", text);
        Assert.Contains("\r\nF150 (External Lead-in Feedrate)\r\n", text);
        Assert.Contains("\r\nF150 (Contour 2 External Feedrate)\r\n", text);
        Assert.Contains("\r\nM50 H-0.083 (Early Off)\r\nM50 (Head Freeze External)\r\n", text);
        Assert.Equal(2, Regex.Matches(text, @"\r\nM50 \(Head Freeze External\)").Count);
        Assert.DoesNotContain("M50 N", text);
    }

    [Fact]
    public void TrueHole_SwitchesTheProcessForSmallRoundHolesOnly()
    {
        var config = ConfigWithRow(p =>
        {
            p.EarlyOff = 0.083;
            p.UseTrueHole = true;
        });
        config.TrueHoles.Add(new PhoenixTrueHoleRow
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            Amps = 130,
            MaterialCode = "1.99",
            GasCode = 3,
            Kerf = 0.127,
            ArcVoltage = 120,
            PierceTime = 0.2,
            PierceHeightPercent = 250,
            CutHeight = 0.1,
            TransferHeightPercent = 150,
            Feed = 54,
            MaxDiameter = 0.626,
        });

        var text = PostText(config, HolesNest(true, (3, 5, 0.5), (7, 5, 1.0)));

        var trueHole =
            "G59 V502 F34\r\nG59 V503 F1.99\r\nG59 V504 F130\r\nG59 V505 F3\r\nG59 V506 F1\r\n"
            + "G59 V507 F29\r\nG43X0.127 (Kerf)\r\nG59 V600 F120\r\nG59 V601 F0.2\r\n"
            + "G59 V602 F250\r\nG59 V603 F0.1\r\nG59 V604 F150\r\n";
        Assert.Contains(
            "G00X4.Y6.\r\n" + trueHole + "G41\r\nM07\r\nM50 N\r\n"
                + "F54 (Contour 1 Internal Feedrate)\r\nG01X.25Y0.\r\nG03",
            text);
        Assert.Contains(
            "G03X.25Y.25I0.J.25\r\nM50 H-0.083 (Early Off)\r\nM50 (Head Freeze External)\r\n"
                + "G01X-.088Y.088\r\nM08\r\nG40\r\nM51 (HS ON)\r\n"
                + "G00X3.838Y-.088\r\nM50 (HS OFF)\r\n" + Process + "G41\r\nM07\r\n"
                + "M50 (HS OFF)\r\nF150 (Contour 2 Internal Feedrate)\r\nG01X.5Y0.\r\nG03",
            text);
    }

    [Fact]
    public void TrueHoleAfterAHole_WritesM50NOnlyAfterM07()
    {
        var config = ConfigWithRow(p => p.UseTrueHole = true);
        config.TrueHoles.Add(new PhoenixTrueHoleRow
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            Amps = 130,
            MaterialCode = "1.99",
            GasCode = 3,
            Kerf = 0.127,
            ArcVoltage = 120,
            PierceTime = 0.2,
            PierceHeightPercent = 250,
            CutHeight = 0.1,
            TransferHeightPercent = 150,
            Feed = 54,
            MaxDiameter = 0.626,
        });

        var text = PostText(config, HolesNest(true, (3, 5, 0.5), (7, 5, 0.5)));

        // Torch off between holes: the PEP form, never M50 N (ProNest and PEP both write
        // M50 N only after M07).
        Assert.Matches(@"\r\nG00[^\r]*\r\nM50 \(HS OFF\)\r\nG59 V502 F34\r\n", text);
        Assert.DoesNotMatch(@"\r\nG00[^\r]*\r\nM50 N\r\n", text);
        Assert.Equal(2, Regex.Matches(text, @"\r\nM07\r\nM50 N\r\n").Count);
    }

    [Fact]
    public void TrueHoleLeadInFeed_GoesBeforeTheLeadInAndTheHoleFeedAfterIt()
    {
        var config = ConfigWithRow(p => p.UseTrueHole = true);
        config.TrueHoles.Add(new PhoenixTrueHoleRow
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            Amps = 130,
            MaterialCode = "1.99",
            GasCode = 3,
            Kerf = 0.127,
            ArcVoltage = 127,
            PierceTime = 0.3,
            PierceHeightPercent = 200,
            CutHeight = 0.11,
            TransferHeightPercent = 200,
            Feed = 54,
            LeadInFeed = 31,
            MaxDiameter = 0.626,
        });

        var text = PostText(config, HolesNest(false, (3, 5, 0.5), (7, 5, 1.0)));

        // The True Hole: its lead-in feed, the lead-in as drawn, then its feed for the circle.
        Assert.Contains(
            "M07\r\nM50 N\r\nF31 (Internal Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
                + "F54 (Contour 1 Internal Feedrate)\r\nG03X-.25Y.25I-.25J0.\r\n",
            text);
        // A standard hole has one feed, before its lead-in.
        Assert.Contains(
            "M50 (HS OFF)\r\nF150 (Contour 2 Internal Feedrate)\r\nG01X.5Y0.\r\nG03",
            text);
        Assert.Single(Regex.Matches(text, "Internal Lead-in Feedrate"));
    }

    /// <summary>
    /// The shipped 1/2 rows: True Hole holes get the cut chart's feed and Early Off although the
    /// process writes neither on its normal holes.
    /// </summary>
    [Theory]
    [InlineData(260, 44, "0.111", false)]
    [InlineData(130, 38, "0.083", true)]
    public void ShippedHalfInch_TrueHoleGetsItsOwnFeedAndEarlyOff(
        double amps, double feed, string earlyOff, bool normalHoleFeed)
    {
        var config = AnyTableSize();
        config.Processes.RemoveAll(p => p.Thickness == 0.5 && p.Amps != amps);
        var nest = HolesNest(true, (3, 5, 0.75), (7, 5, 2.0));
        nest.Thickness = 0.5;

        var text = PostText(config, nest);

        Assert.Contains($"M07\r\nM50 N\r\nF{feed} (Contour 1 Internal Feedrate)\r\n", text);
        Assert.Contains(
            $"\r\nM50 H-{earlyOff} (Early Off)\r\nM50 (Head Freeze External)\r\n", text);
        // The 2 in hole is a normal hole: no Early Off, and its feed as the process says.
        Assert.Single(Regex.Matches(text, "Early Off"));
        Assert.Equal(normalHoleFeed, text.Contains("(Contour 2 Internal Feedrate)"));
    }

    /// <summary>Sets the feed % of the <paramref name="skip"/>-th lead move on the layer.</summary>
    private static void SetLeadFeed(Program program, LayerType layer, double percent, int skip = 0)
    {
        var move = program.Codes.OfType<LinearMove>().Where(m => m.Layer == layer).ElementAt(skip);
        move.FeedPercent = percent;
    }

    private static PhoenixPostConfig LeadFeedConfig() =>
        ConfigWithRow(p =>
        {
            p.ExternalFeed = 150;
            p.InternalFeed = 80;
        });

    [Fact]
    public void OutsideLeads_BelowFullFeed_RunAtTheirShareOfTheOutsideFeed()
    {
        var program = new Program(Mode.Absolute);
        AddOutside(program, leadOut: true);
        SetLeadFeed(program, LayerType.Leadin, 50);
        SetLeadFeed(program, LayerType.Leadout, 60);

        var text = PostText(LeadFeedConfig(), NestOfProgram(program));

        Assert.Contains(
            "M07\r\nF75 (External Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
                + "F150 (Contour 1 External Feedrate)\r\nG01X0.Y5.\r\n",
            text);
        Assert.Contains(
            "G01X0.Y5.\r\nM50 (Head Freeze External)\r\nF90 (Lead-out Feedrate)\r\n"
                + "G01X.088Y.088\r\nM08\r\nG40\r\nM51 (HS ON)\r\nF150 (Restore Feedrate)\r\n",
            text);
    }

    [Fact]
    public void LeadsAtFullFeed_WriteNoRestoreFeed()
    {
        var program = new Program(Mode.Absolute);
        AddOutside(program, leadOut: true);
        SetLeadFeed(program, LayerType.Leadin, 50);

        var text = PostText(LeadFeedConfig(), NestOfProgram(program));

        Assert.DoesNotContain("Restore Feedrate", text);
    }

    [Fact]
    public void HoleLeads_BelowFullFeed_RunAtTheirShareOfTheHoleFeed()
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(5, 5), 0.25, leadOut: true);
        AddOutside(program, leadOut: false);
        SetLeadFeed(program, LayerType.Leadin, 50);
        SetLeadFeed(program, LayerType.Leadout, 60);

        var text = PostText(LeadFeedConfig(), NestOfProgram(program));

        Assert.Contains(
            "M50 (HS OFF)\r\nF40 (Internal Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
                + "F80 (Contour 1 Internal Feedrate)\r\nG03",
            text);
        Assert.Contains(
            "M50 (Head Freeze External)\r\nF48 (Lead-out Feedrate)\r\nG01X-.088Y.088\r\nM08\r\n",
            text);
        // After a slow lead-out the hole's own feed is put back, so a following cut that
        // writes no feed word (a cut-off, a hole without feed words) never inherits the slow one.
        Assert.Contains("M51 (HS ON)\r\nF80 (Restore Feedrate)\r\n", text);
        // The outside's leads stay at full feed.
        Assert.Contains("M07\r\nF150 (External Lead-in Feedrate)\r\nG01X.25Y0.\r\n", text);
        Assert.Single(Regex.Matches(text, "Lead-out Feedrate"));
    }

    [Fact]
    public void TrueHoleLeadInFeed_WinsOverTheLeadInFeedPercent()
    {
        var config = ConfigWithRow(p => p.UseTrueHole = true);
        config.TrueHoles.Add(new PhoenixTrueHoleRow
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            Amps = 130,
            MaterialCode = "1.99",
            GasCode = 3,
            Kerf = 0.127,
            ArcVoltage = 127,
            PierceTime = 0.3,
            PierceHeightPercent = 200,
            CutHeight = 0.11,
            TransferHeightPercent = 200,
            Feed = 54,
            LeadInFeed = 31,
            MaxDiameter = 0.626,
        });
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(3, 5), 0.25, leadOut: false);
        AddHole(program, new Vector(7, 5), 0.5, leadOut: false);
        AddOutside(program, leadOut: false);
        SetLeadFeed(program, LayerType.Leadin, 50, 0);
        SetLeadFeed(program, LayerType.Leadin, 50, 1);

        var text = PostText(config, NestOfProgram(program));

        Assert.Contains(
            "M07\r\nM50 N\r\nF31 (Internal Lead-in Feedrate)\r\nG01X.25Y0.\r\n"
                + "F54 (Contour 1 Internal Feedrate)\r\n",
            text);
        Assert.DoesNotContain("F27 ", text);
        // The standard hole runs its lead-in at half its own feed.
        Assert.Contains(
            "F75 (Internal Lead-in Feedrate)\r\nG01X.5Y0.\r\n"
                + "F150 (Contour 2 Internal Feedrate)\r\n",
            text);
    }

    [Fact]
    public void LeadFeedPercent_WritesNoFeedWordWhenTheProcessWritesNone()
    {
        var program = new Program(Mode.Absolute);
        AddHole(program, new Vector(5, 5), 0.25, leadOut: true);
        AddOutside(program, leadOut: true);
        foreach (var lead in program.Codes.OfType<LinearMove>().Where(LeadFeed.IsLeadMove))
            lead.FeedPercent = 50;

        var text = PostText(ConfigWithRow(p => p.WriteFeeds = false), NestOfProgram(program));

        Assert.DoesNotContain("Feedrate", text);
    }

    [Theory]
    [InlineData(LayerType.Leadin, 5)]
    [InlineData(LayerType.Leadout, 101)]
    [InlineData(LayerType.Leadin, double.NaN)]
    public void LeadWithAnInvalidFeedPercent_IsRefused(LayerType layer, double percent)
    {
        var program = new Program(Mode.Absolute);
        AddOutside(program, leadOut: true);
        SetLeadFeed(program, layer, percent);

        var error = Assert.Throws<InvalidOperationException>(
            () => PostText(LeadFeedConfig(), NestOfProgram(program)));

        Assert.Contains("10-100 %", error.Message);
    }

    [Fact]
    public void CutProcess_PostsTheChosenAmperage()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));
        nest.Thickness = 0.5;
        Assert.Contains("(AMPERAGE = 260)\r\n", PostText(AnyTableSize(), nest));

        nest.CutProcess = "130/1.97";
        var text = PostText(AnyTableSize(), nest);

        Assert.Contains("(AMPERAGE = 130)\r\n", text);
        Assert.Contains("G59 V504 F130\r\n", text);
        Assert.DoesNotContain("G59 V504 F260", text);
        Assert.Contains("F70 (Contour 2 External Feedrate)", text);
    }

    [Fact]
    public void ProcessRates_AreTheRowsTheNestPostsWith()
    {
        var post = new PhoenixPostProcessor(AnyTableSize());

        Assert.Equal(new PostProcessRates(0.071, 150, 150, 0.3), post.ProcessRates("Mild Steel", 0.25, Units.Inches, ""));
        Assert.Equal(new PostProcessRates(0.068, 110, 110, 0.3), post.ProcessRates("Mild Steel", 0.25, Units.Inches, "80/1"));
        // A row that leaves its feeds to the control gives none.
        Assert.Equal(new PostProcessRates(0.063, null, null, 0.2), post.ProcessRates("Mild Steel", 0.135, Units.Inches, ""));
        Assert.Null(post.ProcessRates("Mild Steel", 0.25, Units.Inches, "120/1"));
        Assert.Null(post.ProcessRates("Mild Steel", 0.25, Units.Millimeters, ""));
    }

    [Fact]
    public void CommonLines_PlacedForAnotherAmperagesKerf_AreRefused()
    {
        var plate = PlateOf(new Vector(1, 1), new Vector(11.071, 1));
        plate.CommonLines.Add(new OpenNest.CommonLines.CommonLineGroup(plate.Parts.ToList(), 0.071));
        plate.CutCommonLinesTwice = true;
        var nest = NestOf("Mild Steel", plate);
        nest.Thickness = 0.25;
        Assert.Contains("(AMPERAGE = 130)", PostText(AnyTableSize(), nest));

        nest.CutProcess = "260/1";
        var error = Assert.Throws<InvalidOperationException>(() => PostText(AnyTableSize(), nest));

        Assert.Contains("0.071 in kerf", error.Message);
        Assert.Contains("260 A", error.Message);
    }

    [Fact]
    public void CutProcess_NotInTheTable_IsRefusedNotReplacedByTheDefault()
    {
        var nest = NestOf("Mild Steel", PlateOf(new Vector(1, 1)));
        nest.Thickness = 0.5;
        nest.CutProcess = "120/1";
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(dir.FullName, "JOB.CNC");
            var error = Assert.Throws<InvalidOperationException>(() =>
                new PhoenixPostProcessor(AnyTableSize()).Post(nest, file));

            Assert.Contains("120/1", error.Message);
            Assert.Contains("Nest > Edit", error.Message);
            Assert.Empty(dir.GetFiles());
        }
        finally
        {
            dir.Delete(true);
        }
    }

    [Fact]
    public void Config_RoundTripsThroughJson()
    {
        var post = new PhoenixPostProcessor(AnyTableSize());
        var json = post.SerializeConfig();

        post.LoadConfig(json);

        Assert.Equal(35, post.Config.Processes.Count);
        var thin = post.Config.Find("mild steel", 0.1875);
        Assert.NotNull(thin);
        Assert.Equal(76, thin!.InternalFeed);
        Assert.Equal(3, thin.InternalFeedClasses.Count);
        Assert.Equal(0.876, post.Config.Find("Mild Steel", 0.5)!.TrueHole!.MaxDiameter);
        Assert.Null(post.Config.Find("Mild Steel", 0.4));
    }
}
