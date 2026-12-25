using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.AmadaAmncF;
using OpenNest.PostSettings;

namespace OpenNest.Tests.AmadaAmncF;

/// <summary>The Amada AMNC-F post: exact program text, kerf sides, refusals and output files.</summary>
public class AmadaPostProcessorTests
{
    private static readonly Vector[] ClockwiseSquare =
    {
        new(0, 5), new(0, 10), new(4, 10), new(6, 10), new(10, 10), new(10, 0), new(0, 0),
    };

    private static void AddLoop(Program program, Vector lead, Vector[] points, params int[] tabs)
    {
        program.Codes.Add(new RapidMove(lead));
        program.Codes.Add(new LinearMove(points[0]) { Layer = LayerType.Leadin });
        for (var i = 0; i < points.Length; i++)
            program.Codes.Add(new LinearMove(points[(i + 1) % points.Length])
            {
                Layer = LayerType.Cut,
                Suppressed = tabs.Contains(i),
            });
    }

    /// <summary>A 1 in hole at (5, 5), then the clockwise 10 x 10 outside.</summary>
    private static Drawing SquareWithHole(params int[] tabs)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.5, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.5, 5), new Vector(5, 5), RotationType.CCW));
        AddLoop(program, new Vector(-0.25, 5), ClockwiseSquare, tabs);
        return new Drawing("1001-88r", program);
    }

    private static Nest NestOf(params Drawing[] drawings)
    {
        var nest = new Nest("N26-0001") { Thickness = 0.078, Material = new Material("Stainless Steel") };
        foreach (var drawing in drawings)
        {
            var plate = new Plate(60, 120);
            plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
            nest.Plates.Add(plate);
        }
        return nest;
    }

    private static string PostText(Nest nest, AmadaPostConfig config = null)
    {
        using var stream = new MemoryStream();
        new AmadaPostProcessor(config ?? new AmadaPostConfig()) { Clock = () => new DateTime(2026, 12, 24) }
            .Post(nest, stream);
        return Encoding.ASCII.GetString(stream.ToArray());
    }

    private static string[] Lines(string text) => text.Split("\r\n");

    private static InvalidOperationException Refused(Nest nest, AmadaPostConfig config = null) =>
        Assert.Throws<InvalidOperationException>(() => PostText(nest, config));

    [Fact]
    public void OnePlate_WritesTheExpectedProgram()
    {
        var expected = string.Join("\r\n",
            "O0001(N26-0001)",
            "(DATE : 12-24-26)",
            "(POST WRITTEN FROM THE MANUAL - NOT RUN ON A MACHINE YET)",
            "(SHEET = 120. X 60. IN)",
            "G20", "G130", "G90", "M100", "M102(SUS0.078)",
            "(PART 1001-88R)",
            "E3", "G00G41X6.Y6.", "M103", "G01X6.5Y6.", "G03X6.5Y6.I-0.5J0.", "M104", "G00G40",
            "E2", "G00G41X0.75Y6.", "M103", "G01X1.Y6.",
            "G01X1.Y11.", "G01X5.Y11.", "G01X7.Y11.", "G01X11.Y11.", "G01X11.Y1.", "G01X1.Y1.", "G01X1.Y6.",
            "M104", "G00G40",
            "M101", "G50", "%", "");

        Assert.Equal(expected,
            PostText(NestOf(SquareWithHole()), new AmadaPostConfig { HoleCondition = 3, OutsideCondition = 2 }));
    }

    [Fact]
    public void ReversedContours_SwitchToG42()
    {
        var program = new Program(Mode.Absolute);
        AddLoop(program, new Vector(-0.25, 5), ClockwiseSquare.Take(1).Concat(ClockwiseSquare.Skip(1).Reverse()).ToArray());

        var lines = Lines(PostText(NestOf(new Drawing("REVERSED", program))));

        Assert.Contains("G00G42X0.75Y6.", lines);
        Assert.DoesNotContain(lines, l => l.Contains("G41"));
    }

    [Fact]
    public void TabbedOutside_KeepsItsSideOnBothPieces()
    {
        var lines = Lines(PostText(NestOf(SquareWithHole(2))));

        // The tab runs from (5, 11) to (7, 11): the beam is off across it.
        var resume = Array.IndexOf(lines, "G00G41X7.Y11.");
        Assert.True(resume > 0);
        Assert.Equal(new[] { "G01X5.Y11.", "M104", "G00G40", "E1" }, lines[(resume - 4)..resume]);
        Assert.Equal("M103", lines[resume + 1]);
        Assert.DoesNotContain("G01X7.Y11.", lines);
    }

    [Fact]
    public void Marks_AreLeftOutUntilTheyHaveACondition()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Scribe });
        AddLoop(program, new Vector(-0.25, 5), ClockwiseSquare);
        var nest = NestOf(new Drawing("MARKED", program));

        Assert.DoesNotContain("X3.Y3.", PostText(nest));
        Assert.Contains("E7\r\nG00X3.Y3.\r\nM103A0\r\nG01X4.Y3.\r\nM104\r\nE1\r\n",
            PostText(nest, new AmadaPostConfig { MarkCondition = 7 }));
    }

    [Fact]
    public void OpenCut_HasNoCompensation()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(3, 0)) { Layer = LayerType.Cut });

        var text = PostText(NestOf(new Drawing("SLIT", program)));

        Assert.Contains("E1\r\nG00X1.Y1.\r\nM103\r\nG01X4.Y1.\r\nM104\r\nM101\r\n", text);
    }

    [Fact]
    public void CutOffOvercut_StopsAtTheNominalEdge()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, 0)));
        program.Codes.Add(new LinearMove(new Vector(0, 59)) { Layer = LayerType.Cut });
        program.Codes.Add(new Comment(HeadHeightLock.Lock));
        program.Codes.Add(new LinearMove(new Vector(0, 61)) { Layer = LayerType.Cut });
        program.Codes.Add(new Comment(HeadHeightLock.Unlock));

        var text = PostText(NestOf(new Drawing("CUT-OFF", program) { IsCutOff = true }));

        Assert.Contains("G00X1.Y1.\r\nM103\r\nG01X1.Y60.\r\nM104\r\nM101\r\n", text);
        Assert.False(new AmadaPostProcessor(new AmadaPostConfig()).WritesHeadHeightLock);
    }

    [Fact]
    public void MarksAndCutsInOnePath_AreRefused()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Scribe });
        program.Codes.Add(new LinearMove(new Vector(4, 2)) { Layer = LayerType.Cut });

        Assert.Contains("etch marks and cuts in one path", Refused(NestOf(new Drawing("MIXED", program))).Message);
    }

    [Fact]
    public void SinglePassCommonLine_IsRefused()
    {
        var program = SquareWithHole().Program;
        program.Codes.Add(new RapidMove(new Vector(12, 0)));
        program.Codes.Add(new LinearMove(new Vector(12, 10)) { Layer = LayerType.CommonLine });

        Assert.Contains("cuts a common line once", Refused(NestOf(new Drawing("COMMON", program))).Message);
    }

    [Fact]
    public void FullCircleWhoseEndsRoundApart_StillEndsWhereItStarts()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.50005, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5.50005 - 1e-9, 5), new Vector(5, 5), RotationType.CCW));

        var lines = Lines(PostText(NestOf(new Drawing("ROUND", program))));

        var circle = Array.FindIndex(lines, l => l.StartsWith("G03"));
        Assert.StartsWith(lines[circle - 1].Replace("G01", "G03") + "I", lines[circle]);
    }

    [Fact]
    public void HomePosition_WritesG92InTheNestsUnits()
    {
        var config = new AmadaPostConfig { HomeX = 100, HomeY = 50 };
        var nest = NestOf(SquareWithHole());

        Assert.Contains("G20\r\nG92X100.Y50.\r\nG90", PostText(nest, config));

        nest.Units = Units.Millimeters;
        nest.Thickness = 2;
        Assert.Contains("G21\r\nG92X2540.Y1270.\r\nG90\r\nM100\r\nM102(SUS0.078)", PostText(nest, config));
    }

    [Fact]
    public void Names_CannotEndTheirComment()
    {
        var nest = NestOf(SquareWithHole());
        nest.Name = "Job (a) \u00e9";

        Assert.StartsWith("O0001(JOB [A] -)\r\n", PostText(nest));
    }

    [Fact]
    public void UnknownMaterial_IsRefusedAndLeavesTheFileAlone()
    {
        var nest = NestOf(SquareWithHole());
        nest.Thickness = 0.25;
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, "KEEP");
            var refusal = Assert.Throws<InvalidOperationException>(
                () => new AmadaPostProcessor(new AmadaPostConfig()).Post(nest, file));
            Assert.Contains("\"Stainless Steel\" at 0.25 in", refusal.Message);
            Assert.Equal("KEEP", File.ReadAllText(file));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("")]
    [InlineData("SUS(1)")]
    public void UnusableTableName_IsRefused(string name)
    {
        var config = new AmadaPostConfig();
        config.Materials[0].AmadaName = name;

        Assert.Contains("Name on the control", Refused(NestOf(SquareWithHole()), config).Message);
    }

    [Fact]
    public void BadSettings_AreRefused()
    {
        var nest = NestOf(SquareWithHole());

        Assert.Contains("Holes (E)", Refused(nest, new AmadaPostConfig { HoleCondition = 11 }).Message);
        Assert.Contains("Home Y", Refused(nest, new AmadaPostConfig { HomeX = 100 }).Message);
        Assert.Contains("First program number", Refused(nest, new AmadaPostConfig { FirstProgramNumber = 9000 }).Message);
        Assert.Contains("maximum table X", Refused(nest, new AmadaPostConfig { MaxTableX = 100 }).Message);
    }

    [Fact]
    public void SeveralPlates_GetNumberedFilesAndPrograms()
    {
        var nest = NestOf(SquareWithHole(), SquareWithHole());
        var post = new AmadaPostProcessor(new AmadaPostConfig { FirstProgramNumber = 41 });
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            post.Post(nest, Path.Combine(dir, "JOB.cnc"));

            Assert.StartsWith("O0041(", File.ReadAllText(Path.Combine(dir, "JOB-1.cnc")));
            Assert.StartsWith("O0042(", File.ReadAllText(Path.Combine(dir, "JOB-2.cnc")));
            Assert.Equal(2, Directory.GetFiles(dir).Length);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
        Assert.Contains("one program per plate", Refused(nest).Message);
    }

    [Fact]
    public void ShippedSettings_AreTheCodeDefaultsAndFitTheSettingsEditor()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(root.FullName, "OpenNest.sln")))
            root = root.Parent;
        var shipped = new AmadaPostProcessor(new AmadaPostConfig { HomeX = 5 });
        shipped.LoadConfig(File.ReadAllText(Path.Combine(root.FullName,
            "src", "Posts", "OpenNest.Posts.AmadaAmncF", "OpenNest.Posts.AmadaAmncF.json")));

        Assert.Equal(new AmadaPostProcessor(new AmadaPostConfig()).SerializeConfig(), shipped.SerializeConfig());
        Assert.NotNull(PostSettingsLayout.TryBuild(typeof(AmadaPostConfig)));
    }
}
