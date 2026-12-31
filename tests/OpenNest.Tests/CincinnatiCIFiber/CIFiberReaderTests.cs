using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;
using OpenNest.Tests.Cincinnati;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// Reading CI Fiber programs back: what the post writes must read back to the same sheets, parts
/// and cuts the replay oracle sees, and programs from other software (hand-written snippets here)
/// must read without throwing, with warnings for what is not understood.
/// </summary>
public class CIFiberReaderTests
{
    // ----- helpers -----

    private static PostedProgram Read(string program, CIFiberPostConfig? config = null) =>
        new CIFiberPostProcessor(config ?? new CIFiberPostConfig()).Read(new StringReader(program), "test.cnc");

    private static string Post(Nest nest, CIFiberPostConfig? config = null) => CIFiberReplay.Post(nest, config);

    private static Program Square(double size = 10, bool reversed = false, bool leadOut = false)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, -0.5)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        var corners = reversed
            ? new[] { new Vector(size, 0), new Vector(size, size), new Vector(0, size), Vector.Zero }
            : new[] { new Vector(0, size), new Vector(size, size), new Vector(size, 0), Vector.Zero };
        foreach (var corner in corners)
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });
        if (leadOut)
            program.Codes.Add(new LinearMove(new Vector(-0.5, -0.5)) { Layer = LayerType.Leadout });
        return program;
    }

    private static Program SquareWithHole(bool reversed = false)
    {
        var hole = new Program(Mode.Absolute);
        hole.Codes.Add(new RapidMove(new Vector(0, -0.6)));
        hole.Codes.Add(new LinearMove(new Vector(0, -0.5)) { Layer = LayerType.Leadin });
        hole.Codes.Add(new ArcMove(new Vector(0, -0.5), Vector.Zero, reversed ? RotationType.CW : RotationType.CCW)
        {
            Layer = LayerType.Cut,
        });
        hole.Mode = Mode.Incremental;

        var program = Square(reversed: reversed);
        program.Codes.Insert(0, new SubProgramCall { Id = 1, Program = hole, Offset = new Vector(5, 5) });
        return program;
    }

    private static Nest NestOf(params Plate[] plates)
    {
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        foreach (var plate in plates)
            nest.Plates.Add(plate);
        return nest;
    }

    private static Plate PlateOf(Drawing drawing, int parts = 1, int quantity = 1, double width = 60, double length = 120)
    {
        var plate = new Plate(width, length) { Quantity = quantity };
        for (var i = 0; i < parts; i++)
            plate.Parts.Add(new Part(drawing, new Vector(1 + 12 * i, 2)));
        return plate;
    }

    /// <summary>
    /// The read program's cuts, one sheet copy each, must be exactly what the replay oracle sees:
    /// every pierce, every move's end, arc center and direction, and the compensation.
    /// </summary>
    private static void AssertMatchesReplay(string output, PostedProgram read)
    {
        var run = CIFiberReplay.Run(output);
        var cuts = read.Sheets.SelectMany(sheet => Enumerable.Repeat(sheet, sheet.Quantity)).SelectMany(sheet => sheet.Cuts).ToList();

        Assert.Equal(run.Pierces.Count, cuts.Count);
        for (var c = 0; c < cuts.Count; c++)
        {
            Assert.True(CincinnatiReplay.Near(run.Pierces[c], cuts[c].Pierce), $"Cut {c + 1} pierces at {cuts[c].Pierce}, expected {run.Pierces[c]}");
            var moves = run.Moves.Where(move => move.Pierce == c + 1).ToList();
            Assert.Equal(moves.Count, cuts[c].Moves.Count);
            for (var m = 0; m < moves.Count; m++)
            {
                var actual = cuts[c].Moves[m];
                Assert.True(CincinnatiReplay.Near(moves[m].To, actual.EndPoint), $"Cut {c + 1} move {m} ends at {actual.EndPoint}, expected {moves[m].To}");
                if (moves[m].Center is { } center)
                {
                    var arc = Assert.IsType<ArcMove>(actual);
                    Assert.True(CincinnatiReplay.Near(center, arc.CenterPoint));
                    Assert.Equal(moves[m].Clockwise, arc.Rotation == RotationType.CW);
                }
                else
                    Assert.IsType<LinearMove>(actual);

                var compensation = cuts[c].Compensation switch
                {
                    PostedCompensation.Left => "G41",
                    PostedCompensation.Right => "G42",
                    _ => null,
                };
                Assert.Equal(moves[m].Compensation, compensation);
            }
        }
    }

    private static LayerType[] Layers(PostedCut cut) => cut.Moves.Select(PostedCut.LayerOf).ToArray();

    private static LayerType[] Layers(int leadIn, int cut, int leadOut = 0) =>
        Enumerable.Repeat(LayerType.Leadin, leadIn)
            .Concat(Enumerable.Repeat(LayerType.Cut, cut))
            .Concat(Enumerable.Repeat(LayerType.Leadout, leadOut))
            .ToArray();

    // ----- round trips -----

    [Theory]
    [InlineData(false, PostedCompensation.Left)]
    [InlineData(true, PostedCompensation.Right)]
    public void SquareWithHole_ReadsBackItsSheetPartAndCuts(bool reversed, PostedCompensation compensation)
    {
        var nest = NestOf(PlateOf(new Drawing("square-hole", SquareWithHole(reversed))));
        var output = Post(nest);

        var read = Read(output);

        Assert.Empty(read.Warnings);
        Assert.Empty(read.Notes);
        Assert.Equal("N26-0001", read.Name);
        Assert.Equal("test.cnc", read.SourceName);
        Assert.Equal(Units.Inches, read.Units);
        Assert.Equal("Mild Steel", read.MaterialName);
        Assert.Equal("MSN", read.MaterialCode);
        Assert.Equal("", read.AssistGas);
        Assert.Equal(0.06, read.Thickness, 6);

        var sheet = Assert.Single(read.Sheets);
        Assert.Equal(120, sheet.Length);
        Assert.Equal(60, sheet.Width);
        Assert.Equal(1, sheet.Quantity);

        var part = Assert.Single(sheet.Parts);
        Assert.Equal("square-hole", part.Name);
        Assert.Equal(1, part.Number);
        Assert.False(part.IsSheetCuts);
        Assert.Equal(2, part.Cuts.Count);

        var hole = part.Cuts[0];
        Assert.Equal(PostedCutKind.Through, hole.Kind);
        Assert.Equal("L4", hole.Condition); // a 1 in hole is large
        Assert.Equal(compensation, hole.Compensation);
        Assert.Equal(1, hole.RestartLabel);
        Assert.Equal(Layers(1, 1), Layers(hole));

        var perimeter = part.Cuts[1];
        Assert.Equal(PostedCutKind.Through, perimeter.Kind);
        Assert.Equal("L4", perimeter.Condition);
        Assert.Equal(compensation, perimeter.Compensation);
        Assert.Equal(2, perimeter.RestartLabel);
        Assert.Equal(Layers(1, 4), Layers(perimeter));
        Assert.False(perimeter.RaisedBefore);

        var lines = output.Split('\n');
        Assert.Equal("N2:", lines[perimeter.FirstLine - 1]);

        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void SmallHole_ReadsTheSmallCondition()
    {
        var hole = new Program(Mode.Absolute);
        hole.Codes.Add(new RapidMove(new Vector(0, -0.03)));
        hole.Codes.Add(new LinearMove(new Vector(0, -0.05)) { Layer = LayerType.Leadin });
        hole.Codes.Add(new ArcMove(new Vector(0, -0.05), Vector.Zero, RotationType.CCW) { Layer = LayerType.Cut });
        var program = Square();
        program.Codes.Insert(0, new SubProgramCall { Id = 1, Program = hole, Offset = new Vector(5, 5) });
        var output = Post(NestOf(PlateOf(new Drawing("SYN-SMALL", program))));

        var read = Read(output);

        Assert.Equal(new[] { "L2", "L4" }, read.Sheets[0].Cuts.Select(cut => cut.Condition));
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void SeveralParts_ReadInCutOrder_WithTheirNumbers()
    {
        var output = Post(NestOf(PlateOf(new Drawing("SYN-SQUARE", Square(1)), parts: 3)));

        var read = Read(output);

        Assert.Empty(read.Warnings);
        var parts = read.Sheets.Single().Parts;
        Assert.Equal(new[] { "SYN-SQUARE", "SYN-SQUARE", "SYN-SQUARE" }, parts.Select(p => p.Name));
        Assert.Equal(new[] { 1, 2, 3 }, parts.Select(p => p.Number));
        Assert.Equal(new[] { 1, 2, 3 }, parts.Select(p => p.Cuts.Single().RestartLabel));
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void LeadOut_IsTheMovesPastTheClosurePoint()
    {
        var output = Post(NestOf(PlateOf(new Drawing("SYN-OUT", Square(leadOut: true)))));

        var cut = Read(output).Sheets[0].Cuts.Single();

        Assert.Equal(Layers(1, 4, 1), Layers(cut));
        AssertMatchesReplay(output, Read(output));
    }

    [Fact]
    public void SeveralSheets_FoldEachLayoutsCopies_IntoItsQuantity()
    {
        var square = new Drawing("SYN-SQUARE", Square(1));
        var output = Post(
            NestOf(PlateOf(square, parts: 2, quantity: 3), PlateOf(square, parts: 1, width: 50, length: 100)),
            new CIFiberPostConfig { OneProgramPerSheet = false });

        var read = Read(output);

        Assert.Empty(read.Warnings);
        Assert.Equal(2, read.Sheets.Count);
        Assert.Equal((120.0, 60.0, 3, 2), (read.Sheets[0].Length, read.Sheets[0].Width, read.Sheets[0].Quantity, read.Sheets[0].Parts.Count));
        Assert.Equal((100.0, 50.0, 1, 1), (read.Sheets[1].Length, read.Sheets[1].Width, read.Sheets[1].Quantity, read.Sheets[1].Parts.Count));

        // The folded sheet keeps its first copy's restart labels; the next sheet goes on from the last copy.
        Assert.Equal(new[] { 1, 2 }, read.Sheets[0].Cuts.Select(cut => cut.RestartLabel));
        Assert.Equal(7, read.Sheets[1].Cuts.Single().RestartLabel);
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void OneProgramPerSheet_ReadsHowOftenToRunIt()
    {
        var config = new CIFiberPostConfig { OneProgramPerSheet = true };
        var output = Post(NestOf(PlateOf(new Drawing("SYN-SQUARE", Square(1)), quantity: 5)), config);
        Assert.Contains("( RUN THIS PROGRAM 5 TIMES - 5 SHEETS )", output);

        var read = Read(output, config);

        Assert.Equal(5, read.Sheets.Single().Quantity);
        Assert.Empty(read.Warnings);
    }

    [Fact]
    public void EtchMarks_ReadAsMarks_BeforeThePartsCuts()
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(2, 2)));
        program.Codes.Add(new LinearMove(new Vector(4, 2)) { Layer = LayerType.Scribe });
        program.Codes.Add(new LinearMove(new Vector(4, 3)) { Layer = LayerType.Scribe });
        foreach (var code in Square().Codes)
            program.Codes.Add(code);
        var config = new CIFiberPostConfig { SkipScribe = false };
        var output = Post(NestOf(PlateOf(new Drawing("SYN-ETCH", program))), config);

        var read = Read(output, config);

        Assert.Empty(read.Warnings);
        var cuts = read.Sheets[0].Parts.Single().Cuts;
        Assert.Equal(new[] { PostedCutKind.Mark, PostedCutKind.Through }, cuts.Select(cut => cut.Kind));
        Assert.Equal(new[] { LayerType.Scribe, LayerType.Scribe }, Layers(cuts[0]));
        Assert.Equal(PostedCompensation.None, cuts[0].Compensation);
        Assert.Equal("", cuts[0].Condition);
        Assert.True(CincinnatiReplay.Near(new Vector(3, 4), cuts[0].Pierce));
        Assert.Equal(new[] { 1, 2 }, cuts.Select(cut => cut.RestartLabel));
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void CutOff_ReadsAsSheetCuts_OpenAndUncompensated()
    {
        var plate = PlateOf(new Drawing("square-hole", SquareWithHole()));
        var cutOff = new CutOff(new Vector(20, 0), CutOffAxis.Vertical);
        cutOff.Regenerate(plate, new CutOffSettings());
        plate.Parts.Add(new Part(cutOff.Drawing, Vector.Zero));
        var output = Post(NestOf(plate));

        var read = Read(output);

        Assert.Empty(read.Warnings);
        var parts = read.Sheets.Single().Parts;
        Assert.Equal(2, parts.Count);
        Assert.False(parts[0].IsSheetCuts);
        Assert.True(parts[1].IsSheetCuts);
        Assert.Equal("CutOff-V-20.00", parts[1].Name);
        Assert.Equal(2, parts[1].Number);
        Assert.All(parts[1].Cuts, cut =>
        {
            Assert.Equal(PostedCutKind.Open, cut.Kind);
            Assert.Equal(PostedCompensation.None, cut.Compensation);
            Assert.Equal("L4", cut.Condition);
            Assert.All(cut.Moves, move => Assert.Equal(LayerType.Cut, PostedCut.LayerOf(move)));
        });
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void Millimeters_ReadFromTheUnitCode()
    {
        var nest = NestOf(PlateOf(new Drawing("SYN-SQUARE", Square(25)), width: 1500, length: 3000));
        nest.Units = Units.Millimeters;
        nest.Thickness = 3;
        var config = new CIFiberPostConfig { MaxTableX = 0, MaxTableY = 0 };
        var output = Post(nest, config);

        var read = Read(output, config);

        Assert.Empty(read.Warnings);
        Assert.Equal(Units.Millimeters, read.Units);
        Assert.Equal(3, read.Thickness, 6);
        Assert.Equal((3000.0, 1500.0), (read.Sheets[0].Length, read.Sheets[0].Width));
        AssertMatchesReplay(output, read);
    }

    [Fact]
    public void GasRow_GivesTheMaterialAndItsGas()
    {
        var config = new CIFiberPostConfig
        {
            MaterialCodes = new Dictionary<string, string> { ["Mild Steel"] = "MSN", ["Mild Steel, Air"] = "MSA" },
        };
        var nest = NestOf(PlateOf(new Drawing("SYN-SQUARE", Square(1))));
        nest.AssistGas = "Air";
        var output = Post(nest, config);

        var read = Read(output, config);

        Assert.Empty(read.Warnings);
        Assert.Equal(("MSA", "Mild Steel", "Air"), (read.MaterialCode, read.MaterialName, read.AssistGas));
    }

    [Fact]
    public void UnknownMaterialCode_IsKept_WithAWarning()
    {
        var read = Read(Snippet("V.E.MATERIAL = \"XYZ\"", Contour()));

        Assert.Equal(("XYZ", "XYZ"), (read.MaterialCode, read.MaterialName));
        Assert.Contains(read.Warnings, warning => warning.Line == 2 && warning.Message.Contains("XYZ"));
    }

    // ----- other software -----

    /// <summary>A made-up program in the machine's dialect: header lines, then the body, then the tail.</summary>
    private static string Snippet(string header, string body, bool tail = true) =>
        string.Join("\n", new[]
        {
            "( N26-0001 )",
            header,
            "V.E.THICKNESS = 0.250",
            "V.E.X_SIZE = 120.000",
            "V.E.Y_SIZE = 60.000",
            "V.E.UNIT = 1",
            "G90",
            "L PROGRAMSTART.NC",
            body,
        }.Concat(tail ? new[] { "/L \"L0\"", "L PROGRAMEND.NC", "M30", "%" } : Array.Empty<string>()));

    /// <summary>A 1 in square at (x, 1) with a lead-in from below, cut clockwise with G41.</summary>
    private static string Contour(double x = 1, int label = 1) =>
        string.Join("\n",
            $"N{label}:", "/L \"L0\"", $"V.E.R3={label}", $"G0X{x}Y0.5", "/L \"L4\"", "G41", $"G1X{x}Y1", "/L \"L6\"",
            $"G1X{x}Y2", $"G1X{x + 1}Y2", $"G1X{x + 1}Y1", $"G1X{x}Y1", "/L \"ZHSOFF\"");

    private static string Material => "V.E.MATERIAL = \"MSN\"";

    private static PostedCut OnlyCut(PostedProgram read) => read.Sheets.Single().Cuts.Single();

    [Fact]
    public void G141_ModalMoves_LowercaseAndSpaces_ReadAsTheSameSquare()
    {
        var body = string.Join("\n",
            "n1:", "/l \"l0\"", "v.e.r3=1", "g0 x1 y0.5", "/l \"l4\"", "G42", "G141", "g1 x1 y1", "/l \"l6\"",
            "x2", "y2 ; a comment", "X 1", "Y 1 F100", "/l \"zhsoff\"");

        var read = Read(Snippet(Material, body).ToLowerInvariant());

        Assert.Empty(read.Warnings);
        Assert.Contains(read.Notes, note => note.Message.Contains("G141"));
        var cut = OnlyCut(read);
        Assert.Equal(PostedCompensation.Right, cut.Compensation);
        Assert.Equal("L4", cut.Condition);
        Assert.Equal(Layers(1, 4), Layers(cut));
        Assert.Equal(
            new[] { new Vector(1, 1), new Vector(2, 1), new Vector(2, 2), new Vector(1, 2), new Vector(1, 1) },
            cut.Moves.Select(move => move.EndPoint));
        Assert.Equal("Mild Steel", read.MaterialName);
    }

    [Fact]
    public void G91_ReadsIncrementalMoves()
    {
        var body = string.Join("\n",
            "N1:", "/L \"L0\"", "G0X1Y0.5", "/L \"L4\"", "G41", "G91", "G1Y0.5", "/L \"L6\"",
            "G1Y1", "G1X1", "G1Y-1", "G1X-1", "G90", "/L \"ZHSOFF\"");

        var cut = OnlyCut(Read(Snippet(Material, body)));

        Assert.Equal(
            new[] { new Vector(1, 1), new Vector(1, 2), new Vector(2, 2), new Vector(2, 1), new Vector(1, 1) },
            cut.Moves.Select(move => move.EndPoint));
        Assert.Equal(PostedCutKind.Through, cut.Kind);
    }

    [Fact]
    public void Arcs_ReadCentersFromTheArcStart_OrAbsoluteAfterG161()
    {
        var body = string.Join("\n",
            "N1:", "/L \"L0\"", "G0X5Y4.4", "/L \"L4\"", "G41", "G1X5Y4.5", "/L \"L6\"", "G3X5Y4.5I0J0.5", "/L \"ZHSOFF\"",
            "N2:", "/L \"L0\"", "G0X8Y4.4", "/L \"L4\"", "G41", "G1X8Y4.5", "/L \"L6\"", "G161", "G2X8Y4.5I8J5", "/L \"ZHSOFF\"");

        var cuts = Read(Snippet(Material, body)).Sheets.Single().Cuts.ToList();

        var first = Assert.IsType<ArcMove>(cuts[0].Moves[1]);
        Assert.Equal((new Vector(5, 5), RotationType.CCW), (first.CenterPoint, first.Rotation));
        var second = Assert.IsType<ArcMove>(cuts[1].Moves[1]);
        Assert.Equal((new Vector(8, 5), RotationType.CW), (second.CenterPoint, second.Rotation));
        Assert.All(cuts, cut => Assert.Equal(Layers(1, 1), Layers(cut)));
    }

    [Fact]
    public void NoL6_LeadInEndsWhereThePathCloses()
    {
        var body = string.Join("\n",
            "N1:", "/L \"L0\"", "G0X1Y0.5", "/L \"L4\"", "G41", "G1X1Y1",
            "G1X1Y2", "G1X2Y2", "G1X2Y1", "G1X1Y1", "G1X0.5Y0.5", "/L \"ZHSOFF\"");

        var read = Read(Snippet(Material, body));

        Assert.Empty(read.Warnings);
        Assert.Equal(Layers(1, 4, 1), Layers(OnlyCut(read)));
        Assert.Equal(PostedCutKind.Through, OnlyCut(read).Kind);
    }

    [Fact]
    public void MissingZhsoff_EndsTheCutAtTheNextPierce()
    {
        var body = Contour(1, 1).Replace("/L \"ZHSOFF\"", "") + "\n" + Contour(4, 2);

        var read = Read(Snippet(Material, body));

        Assert.Empty(read.Warnings);
        var cuts = read.Sheets.Single().Cuts.ToList();
        Assert.Equal(2, cuts.Count);
        Assert.All(cuts, cut => Assert.Equal(Layers(1, 4), Layers(cut)));
        Assert.Contains(read.Notes, note => note.Message.Contains("ZHSOFF"));
    }

    [Fact]
    public void NoPartMarkers_GroupsCutsByContainment()
    {
        // A part with a hole, a second part with a mark on it, then a line across the sheet.
        var hole = string.Join("\n",
            "N1:", "/L \"L0\"", "G0X5.5Y5", "/L \"L2\"", "G41", "G1X5.5Y5.4", "/L \"L6\"",
            "G3X5.5Y5.4I0J0.1", "/L \"ZHSOFF\"");
        var outside = string.Join("\n",
            "N2:", "/L \"L0\"", "G0X3Y2.5", "/L \"L4\"", "G41", "G1X3Y3", "/L \"L6\"",
            "G1X3Y8", "G1X8Y8", "G1X8Y3", "G1X3Y3", "/L \"ZHSOFF\"");
        var mark = string.Join("\n", "N3:", "/L \"L1\"", "G0X10.2Y1.5", "/L \"L7\"", "G1X10.8Y1.5", "/L \"ZHSOFF\"");
        var line = string.Join("\n", "N5:", "/L \"L0\"", "G0X20Y0", "/L \"L4\"", "/L \"L6\"", "G1X20Y60", "/L \"ZHSOFF\"");

        var read = Read(Snippet(Material, string.Join("\n", hole, outside, mark, Contour(10, 4), line)));

        Assert.Empty(read.Warnings);
        var parts = read.Sheets.Single().Parts;
        Assert.Equal(3, parts.Count);
        Assert.Equal(new[] { 1, 2 }, parts[0].Cuts.Select(cut => cut.RestartLabel));
        Assert.Equal(new[] { 3, 4 }, parts[1].Cuts.Select(cut => cut.RestartLabel));
        Assert.Equal(PostedCutKind.Mark, parts[1].Cuts[0].Kind);
        Assert.True(parts[2].IsSheetCuts);
        Assert.Equal(PostedCutKind.Open, parts[2].Cuts.Single().Kind);
        Assert.All(parts.Take(2), part => Assert.False(part.IsSheetCuts));
    }

    [Fact]
    public void PartNames_DropTheFolderAndExtension()
    {
        var body = string.Join("\n", "( Sheet number - 1 )", "( Part #1 )", @"( PART:C:\Acme\1001 A01 PT01.dxf )", "V.E.R4=1",
            Contour(), "( PART END )");

        var part = Read(Snippet(Material, body)).Sheets.Single().Parts.Single();

        Assert.Equal(("1001 A01 PT01", 1), (part.Name, part.Number));
    }

    [Fact]
    public void UnknownCodes_AreWarnings_WithTheirLineNumbers()
    {
        var program = Snippet(Material, string.Join("\n", "M51", Contour(), "/L \"L9\"", "G4X2", "HELLO"));
        var lines = program.Split('\n');

        var read = Read(program);

        int LineOf(string text) => Array.IndexOf(lines, text) + 1;
        Assert.Contains(read.Warnings, warning => warning.Line == LineOf("M51") && warning.Message.Contains("M51"));
        Assert.Contains(read.Warnings, warning => warning.Line == LineOf("/L \"L9\"") && warning.Message.Contains("L9"));
        Assert.Contains(read.Warnings, warning => warning.Line == LineOf("G4X2") && warning.Message.Contains("G4"));
        Assert.Contains(read.Warnings, warning => warning.Line == LineOf("HELLO"));
        Assert.Single(read.Sheets.Single().Cuts);
    }

    [Theory]
    [InlineData("M50", "L CHANGE_PALLET.NC")]
    [InlineData("N0100 M50", "L CHANGE_PALLET.NC")]
    [InlineData("L CHANGE_PALLET.NC", "M50")]
    [InlineData("/L CHANGE_PALLET.NC", "M50")]
    [InlineData("N0100 L CHANGE_PALLET.NC", "L CHANGE_PALLET.NC")]
    [InlineData("L SWAP.NC", "SWAP.NC")]
    [InlineData("/L \"L30\"", "L30")]
    [InlineData("/M51", "/M51")]
    [InlineData("/L \"SWAP\"", "/L \"SWAP\"")]
    public void EitherPalletChange_StartsTheNextSheet_WhateverTheSettingIs(string change, string setting)
    {
        var program = Snippet(Material, string.Join("\n", Contour(), change, Contour(5, 2)));

        var read = Read(program, new CIFiberPostConfig { PalletChangeCode = setting });

        Assert.Empty(read.Warnings);
        Assert.Equal(new[] { 1, 1 }, read.Sheets.Select(sheet => sheet.Cuts.Count()));
    }

    [Fact]
    public void CincinnatisSeveralSheetMacros_StartTheNextSheet()
    {
        // No sheet comments, so only the macros divide the sheets.
        var change = string.Join("\n", "L PROGRAMEND_2.NC", "V.E.X_SIZE = 96.000", "V.E.Y_SIZE = 48.000", "L PROGRAMSTART_2.NC");
        var program = Snippet(Material, string.Join("\n", Contour(), change, Contour(5, 2)))
            .Replace("L PROGRAMSTART.NC", "L PROGRAMSTART_2.NC");

        var read = Read(program);

        Assert.Empty(read.Warnings);
        Assert.Equal(new[] { 1, 1 }, read.Sheets.Select(sheet => sheet.Cuts.Count()));
        Assert.Equal((96.0, 48.0), (read.Sheets[1].Length, read.Sheets[1].Width));
        Assert.Equal(1, new CIFiberProgramReader(new CIFiberPostConfig()).Recognize(program));
    }

    private static string PalletChange(string after) => string.Join("\n",
        "M00", "#FLUSH WAIT", "$IF V.E.TOP_TABLE_IN == 0", "#MSG SYN HMI [\"NO PALLET\"]", "M71", "M30", "$ENDIF",
        "P60=V.E.TOP_TABLE_IN", "G90 G71", "L CHANGE_PALLET.NC", "#FLUSH WAIT", "G04 0.5",
        "V.E.PART_NO=0", "V.P.PART_NO=0", after);

    [Theory]
    [InlineData("G90 G70")]
    [InlineData("M01")] // left in metric, but the pierce macro puts the units back before the first rapid
    public void APalletChange_StartsTheNextSheet_WithoutWarnings(string after)
    {
        var read = Read(Snippet(Material, string.Join("\n", Contour(), PalletChange(after), Contour(5, 2))));

        Assert.Empty(read.Warnings);
        Assert.Equal(2, read.Sheets.Count);
        var alone = Read(Snippet(Material, Contour(5, 2))).Sheets[0].Cuts.First();
        Assert.Equal(alone.Pierce, read.Sheets[1].Cuts.First().Pierce);
    }

    [Theory]
    [InlineData("/L \"L6\"", false)] // the cool point leaves the units alone
    [InlineData("/L \"L4\"", true)]
    public void MacrosThatSetTheUnits_PutThemBack(string macro, bool putsBack)
    {
        var body = string.Join("\n", "N1:", "/L \"L0\"", "V.E.R3=1", "G71", "G0X25.4Y25.4", macro, "G1X50.8Y25.4", "/L \"ZHSOFF\"");

        var cut = Read(Snippet(Material, body)).Sheets[0].Cuts.Single();

        Assert.Equal(1, cut.Pierce.X, 6);
        Assert.Equal(putsBack ? 50.8 : 2, cut.Moves.Single().EndPoint.X, 6);
    }

    [Fact]
    public void TheStartMacro_PutsTheUnitsBack()
    {
        var program = Snippet(Material, Contour()).Replace("G90\n", "G90 G71\n").Replace("/L \"L0\"\n", "");

        Assert.Equal(Read(Snippet(Material, Contour())).Sheets[0].Cuts.First().Pierce, Read(program).Sheets[0].Cuts.First().Pierce);
    }

    [Theory]
    [InlineData("V.E.UNIT = 1", 1)] // one code for both units
    [InlineData("", 0)] // no unit code at all
    public void WhenTheProgramsUnitsAreNotKnown_CoordinatesAreReadAsWritten(string unit, int metricCode)
    {
        var body = string.Join("\n", "N1:", "/L \"L0\"", "V.E.R3=1", "G71", "N0010 G04 0.5", "G0X5Y6", "G1X7Y6", "/L \"ZHSOFF\"");
        var program = Snippet(Material, body).Replace("V.E.UNIT = 1", unit);

        var read = Read(program, new CIFiberPostConfig { MetricUnitCode = metricCode });

        Assert.Equal(new Vector(5, 6), read.Sheets[0].Cuts.Single().Pierce);
        Assert.DoesNotContain(read.Warnings, w => w.ToString()!.Contains("G04"));
    }

    [Theory]
    [InlineData(1, "G71", 1 / 25.4)]
    [InlineData(0, "G70", 25.4)]
    [InlineData(1, "G70", 1.0)]
    public void CoordinatesInTheOtherUnits_AreConverted(int unit, string code, double scale)
    {
        // No macro runs between the unit code and these moves, so nothing puts the units back.
        var body = string.Join("\n", "N1:", "/L \"L0\"", "V.E.R3=1", code, "G0X10Y20", "G1X12Y20", "G3X12Y20I4J2", "/L \"ZHSOFF\"");
        var program = Snippet(Material, body).Replace("V.E.UNIT = 1", $"V.E.UNIT = {unit}");

        var cut = Read(program).Sheets[0].Cuts.Single();

        Assert.Equal(10 * scale, cut.Pierce.X, 6);
        Assert.Equal(20 * scale, cut.Pierce.Y, 6);
        var arc = cut.Moves.OfType<ArcMove>().Single();
        Assert.Equal(16 * scale, arc.CenterPoint.X, 6);
        Assert.Equal(22 * scale, arc.CenterPoint.Y, 6);
    }

    [Fact]
    public void HeadRaise_MarksTheNextCut()
    {
        var body = Contour(1, 1) + "\n" + Contour(4, 2).Replace("G0X4", "M104 Z2.0\nG0X4");

        var read = Read(Snippet(Material, body));

        Assert.Empty(read.Warnings);
        Assert.Equal(new[] { false, true }, read.Sheets.Single().Cuts.Select(cut => cut.RaisedBefore));
    }

    [Fact]
    public void ConfiguredHeadRaise_MarksTheNextCut()
    {
        var config = new CIFiberPostConfig { HeadRaiseCode = "/L \"RAISE\"" };
        var body = Contour(1, 1) + "\n" + Contour(4, 2).Replace("G0X4", "/L \"RAISE\"\nG0X4");

        var read = Read(Snippet(Material, body), config);

        Assert.Empty(read.Warnings);
        Assert.Equal(new[] { false, true }, read.Sheets.Single().Cuts.Select(cut => cut.RaisedBefore));
    }

    [Fact]
    public void G32AndG33_MarkTheCutTheyTouch()
    {
        var body = Contour(1, 1) + "\nG32\n" + Contour(4, 2) + "\nG33\n" + Contour(7, 3);

        var read = Read(Snippet(Material, body));

        Assert.Equal(new[] { false, true, false }, read.Sheets.Single().Cuts.Select(cut => cut.HeadHeightLocked));
    }

    [Fact]
    public void TruncatedFile_KeepsWhatItHolds_AndWarns()
    {
        var program = Snippet(Material, Contour(1, 1) + "\n" + string.Join("\n", Contour(4, 2).Split('\n').Take(9)), tail: false);

        var read = Read(program);

        var cuts = read.Sheets.Single().Cuts.ToList();
        Assert.Equal(2, cuts.Count);
        Assert.Equal(2, cuts[1].Moves.Count);
        Assert.Contains(read.Warnings, warning => warning.Message.Contains("M30"));
    }

    [Fact]
    public void CommonLinePair_OwnerClosesItsPerimeter_PartnersRemainderIsAnOpenThroughCut()
    {
        // The post's common-line form: the owner's perimeter starts on the shared edge and closes;
        // the partner's remainder is compensated like its perimeter but never closes.
        const string body = """
            ( Sheet number - 1 )
            ( Part #1 )
            ( PART:SYN-PAIR )
            V.E.R4=1
            N1:
            /L "L0"
            V.E.R3=1
            G0X8Y2.13
            /L "L4"
            G42
            G1X8Y2.38
            /L "L6"
            G1X8Y14.06
            G1X7.62Y14.44
            G1X2.38Y14.44
            G1X2Y14.06
            G1X2Y2.38
            G1X2.38Y2
            G1X7.62Y2
            G1X8Y2.38
            /L "ZHSOFF"
            ( PART END )
            ( Part #2 )
            ( PART:SYN-PAIR )
            V.E.R4=2
            N2:
            /L "L0"
            V.E.R3=2
            G0X8.006Y2.63
            /L "L4"
            G42
            G1X8.012Y2.38
            /L "L6"
            G1X8.392Y2
            G1X13.632Y2
            G1X14.012Y2.38
            G1X14.012Y14.06
            G1X13.632Y14.44
            G1X8.392Y14.44
            G1X8.012Y14.06
            /L "ZHSOFF"
            ( PART END )
            """;

        var read = Read(Snippet(Material, body.ReplaceLineEndings("\n")));

        Assert.Empty(read.Warnings);
        var parts = read.Sheets.Single().Parts;
        Assert.Equal(2, parts.Count);
        var owner = parts[0].Cuts.Single();
        var remainder = parts[1].Cuts.Single();
        Assert.Equal((PostedCutKind.Through, PostedCompensation.Right), (owner.Kind, owner.Compensation));
        Assert.Equal(Layers(1, 8), Layers(owner));
        Assert.Equal((PostedCutKind.Through, PostedCompensation.Right), (remainder.Kind, remainder.Compensation));
        Assert.Equal(Layers(1, 7), Layers(remainder));
        Assert.All(parts, part => Assert.False(part.IsSheetCuts));
    }

    [Fact]
    public void DottedPartNames_KeepTheirDots()
    {
        var output = Post(NestOf(PlateOf(new Drawing("SYN.PART2", Square(1)))));

        Assert.Equal("SYN.PART2", Read(output).Sheets[0].Parts.Single().Name);
    }

    [Fact]
    public void HugeNumbers_AreWarnings_NotExceptions()
    {
        var body = string.Join("\n", "( Part #99999999999 )", "N99999999999:", Contour().Replace("N1:\n", ""), "( PART END )");

        var read = Read(Snippet(Material, body));

        Assert.Contains(read.Warnings, warning => warning.Message.Contains("99999999999"));
        Assert.Single(read.Sheets.Single().Cuts);
    }

    [Fact]
    public void RapidBeforeThePierceMacro_KeepsItsLabelAndRaise()
    {
        var body = string.Join("\n", "N1:", "M104 Z2.0", "G0X1Y0.5", "/L \"L0\"", "/L \"L4\"", "G41", "G1X1Y1", "/L \"L6\"",
            "G1X1Y2", "G1X2Y2", "G1X2Y1", "G1X1Y1", "/L \"ZHSOFF\"");

        var cut = OnlyCut(Read(Snippet(Material, body)));

        Assert.Equal((1, true), (cut.RestartLabel, cut.RaisedBefore));
        Assert.True(CincinnatiReplay.Near(new Vector(1, 0.5), cut.Pierce));
        Assert.Equal(Layers(1, 4), Layers(cut));
    }

    [Fact]
    public void EtchStrokesSeparatedByRapids_AreAllMarks()
    {
        var body = string.Join("\n", "( Part #1 )", "N1:", "/L \"L1\"", "G0X1Y1", "/L \"L7\"", "G1X2Y1", "G0X3Y1", "G1X4Y1",
            "/L \"ZHSOFF\"", "( PART END )");

        var part = Read(Snippet(Material, body)).Sheets.Single().Parts.Single();

        Assert.False(part.IsSheetCuts);
        Assert.Equal(2, part.Cuts.Count);
        Assert.All(part.Cuts, cut => Assert.Equal(PostedCutKind.Mark, cut.Kind));
        Assert.All(part.Cuts.SelectMany(cut => cut.Moves), move => Assert.Equal(LayerType.Scribe, PostedCut.LayerOf(move)));
    }

    [Fact]
    public void CommentsBesideCode_AndSemicolonsInComments_AreRead()
    {
        var body = string.Join("\n", "( Sheet number - 1 )", "( Part #1 )", "( PART:SYN;A )", "N1:", "/L \"L0\"",
            "( pierce ) G0X1Y0.5 ( here )", "/L \"L4\"", "G41", "G1X1Y1", "/L \"L6\"",
            "G1X1Y2", "G1X2Y2", "G1X2Y1", "G1X1Y1", "/L \"ZHSOFF\"", "( PART END )");

        var read = Read(Snippet(Material, body));

        Assert.Empty(read.Warnings);
        var part = read.Sheets.Single().Parts.Single();
        Assert.Equal("SYN;A", part.Name);
        Assert.True(CincinnatiReplay.Near(new Vector(1, 0.5), part.Cuts.Single().Pierce));
    }

    [Fact]
    public void MotionInsideAnIfBlock_IsAWarning()
    {
        var program = Snippet(Material, string.Join("\n", "$IF V.E.R3 >= 5", "V.E.X_SIZE = 100.000", "G0X5Y5", "$ENDIF", Contour()));

        var read = Read(program);

        Assert.Equal(120, read.Sheets.Single().Length);
        var warning = Assert.Single(read.Warnings);
        Assert.Equal(Array.IndexOf(program.Split('\n'), "G0X5Y5") + 1, warning.Line);
    }

    [Fact]
    public void BlockNumbers_OnMacroAndValueLines_AreRead()
    {
        var body = string.Join("\n", Contour().Split('\n').Select((line, i) => line.StartsWith('N') ? line : $"N{10 * (i + 1)} {line}"));

        var read = Read(Snippet(Material, body));

        Assert.Empty(read.Warnings);
        var cut = OnlyCut(read);
        Assert.Equal(("L4", PostedCompensation.Left), (cut.Condition, cut.Compensation));
        Assert.Equal(Layers(1, 4), Layers(cut));
    }

    [Fact]
    public void NozzleCoolingBeforeTheLeadIn_StillFindsTheClosure()
    {
        var body = string.Join("\n", "N1:", "/L \"L0\"", "G0X1Y0.5", "/L \"L4\"", "/L \"L6\"", "G41", "G1X1Y1",
            "G1X1Y2", "G1X2Y2", "G1X2Y1", "G1X1Y1", "/L \"ZHSOFF\"");

        var cut = OnlyCut(Read(Snippet(Material, body)));

        Assert.Equal(PostedCutKind.Through, cut.Kind);
        Assert.Equal(Layers(1, 4), Layers(cut));
    }

    [Fact]
    public void NoUnits_IsAWarning_AndReadsInches()
    {
        var program = Snippet(Material, Contour()).Replace("V.E.UNIT = 1\n", "");

        var read = Read(program);

        Assert.Equal(Units.Inches, read.Units);
        Assert.Contains(read.Warnings, warning => warning.Message.Contains("V.E.UNIT"));
    }

    [Fact]
    public void AMarkerAsTheFirstComment_IsStillAMarker()
    {
        var program = string.Join("\n", "( Sheet number - 1 )", "( Part #1 )", "( PART:SYN-1 )", Contour(), "( PART END )", "M30");

        var part = Read(program).Sheets.Single().Parts.Single();

        Assert.Equal(("SYN-1", 1), (part.Name, part.Number));
    }

    [Theory]
    [InlineData("")]
    [InlineData("( only a comment )\n%")]
    [InlineData("V.E.MATERIAL = \"MSN\"\nL PROGRAMSTART.NC\nM30")]
    public void NoMotion_CannotBeRead(string program)
    {
        Assert.Throws<PostedProgramReadException>(() => Read(program));
    }

    [Fact]
    public void Recognize_ScoresTheDialectsMarks()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        var output = Post(NestOf(PlateOf(new Drawing("SYN-SQUARE", Square(1)))));

        Assert.Equal(1.0, post.Recognize(output));
        Assert.InRange(post.Recognize("G0X1Y1\n/L \"L0\"\nG1X2Y2"), 0.01, 0.5);
        Assert.InRange(post.Recognize("V.E.MATERIAL = \"MSN\"\nG1X2Y2"), 0.01, 0.5);
        Assert.Equal(0, post.Recognize("G0X1Y1\nG1X2Y2\nM30"));
        Assert.Equal(0, post.Recognize(""));
        Assert.Equal(new[] { ".cnc", ".nc" }, post.ReadableExtensions);
    }

    [Fact]
    public void ProgramsAreSavedAsNc_WhichTheReaderOpens()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());

        Assert.Equal(".nc", PostFileExtension.Of(post));
        Assert.Contains(PostFileExtension.Of(post), post.ReadableExtensions);
    }

    [Fact]
    public void Recognize_GivesNoScoreToAStartItCannotScoreInTime()
    {
        // No real file start: a start macro under so many blank lines that looking for the
        // dialect's other marks would take minutes.
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());

        Assert.Equal(0, post.Recognize(new string('\n', 400_000) + "L PROGRAMSTART.NC"));
    }

    [Fact]
    public void AMatchThatTimesOutDuringTheRead_IsAProgramThatCannotBeRead_AndSaysWhere()
    {
        var reader = new CIFiberProgramReader(new CIFiberPostConfig());

        var thrown = Assert.Throws<PostedProgramReadException>(
            () => reader.Read(new TimedOutReader(), "N26-0001.cnc"));

        Assert.Equal(
            "N26-0001.cnc could not be read: it took longer than 1 s to match \"N10 G1X1Y1\" "
                + @"against the pattern ^N(\d+)\s*:$, in "
                + "OpenNest.Tests.CincinnatiCIFiber.CIFiberReaderTests.TimedOutReader.ReadLine.",
            thrown.Message);
        Assert.IsType<RegexMatchTimeoutException>(thrown.InnerException);
    }

    /// <summary>
    /// Ends the read the way a match that runs out of time does. No line is known to be that
    /// slow for this reader, so the timeout is raised directly.
    /// </summary>
    private sealed class TimedOutReader : TextReader
    {
        public override string ReadLine() =>
            throw new RegexMatchTimeoutException(
                "N10 G1X1Y1", @"^N(\d+)\s*:$", TimeSpan.FromSeconds(1));
    }

    // ----- the machine sample -----

    [SkippableFact]
    public void CincinnatiSample_ReadsItsPartsAndCuts()
    {
        var path = TestConfig.GetExistingPath("CIFiberSampleNcPath");
        Skip.If(path == null, "CIFiberSampleNcPath not configured in test-config.json");

        using var text = new StreamReader(path!, Encoding.UTF8);
        var read = new CIFiberPostProcessor(new CIFiberPostConfig()).Read(text, Path.GetFileName(path!));

        Assert.Empty(read.Warnings);
        var sheet = Assert.Single(read.Sheets);
        Assert.Equal(109, sheet.Parts.Count(part => !part.IsSheetCuts));
        var cuts = sheet.Cuts.ToList();
        Assert.Equal(2071, cuts.Count);
        Assert.Equal(1962, cuts.Count(cut => cut.Condition == "L2"));
        Assert.Equal(109, cuts.Count(cut => cut.Condition == "L4"));
    }
}
