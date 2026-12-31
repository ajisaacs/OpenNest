using System;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// Several sheets in one CI Fiber program: every repeat of every plate is cut, with a pallet change
/// between sheets, restart labels that name one cut each, and refusals for what one program
/// cannot hold.
/// </summary>
public class CIFiberMultiSheetTests
{
    /// <summary>Squares along a sheet; each is one contour.</summary>
    private static Plate Sheet(int parts, int quantity, double width = 60, double length = 120)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, -0.25)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 1), new Vector(1, 1), new Vector(1, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var drawing = new Drawing("SYN-SQUARE", program);
        var plate = new Plate(width, length) { Quantity = quantity };
        for (var i = 0; i < parts; i++)
            plate.Parts.Add(new Part(drawing, new Vector(1 + 2 * i, 1)));
        return plate;
    }

    private static Nest NestOf(params Plate[] plates)
    {
        var nest = new Nest("N26-0001") { Thickness = 0.06, Material = new Material("Mild Steel") };
        foreach (var plate in plates)
            nest.Plates.Add(plate);
        return nest;
    }

    private static CIFiberPostConfig OneProgram() =>
        new() { ConfigurationName = "CI FIBER 8K", OneProgramPerSheet = false };

    private static string[] Post(Nest nest, CIFiberPostConfig? config = null) =>
        CIFiberReplay.Post(nest, config ?? OneProgram()).Split('\n');

    private static int[] Labels(string[] lines) =>
        lines.Where(l => l.StartsWith('N') && l.EndsWith(':') && l != "N0:").Select(l => int.Parse(l[1..^1])).ToArray();

    /// <summary>The lines between one sheet's last part and the next sheet's comment.</summary>
    private static string[] SheetChange(string[] lines, int nextSheet)
    {
        var end = Array.IndexOf(lines, $"( Sheet number - {nextSheet} )");
        var start = Array.LastIndexOf(lines, "( PART END )", end) + 1;
        return lines[start..end];
    }

    [Fact]
    public void Default_WritesOneProgramPerLayout()
    {
        var nest = NestOf(Sheet(2, 5), Sheet(1, 1), Sheet(0, 3));
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());

        Assert.Equal(new[] { "JOB-1.nc", "JOB-2.nc" }, post.GetOutputFiles(nest, "JOB.nc"));
    }

    [Fact]
    public void OneProgramForEverySheet_CutsEveryRepeatOfEveryPlate()
    {
        var nest = NestOf(Sheet(2, 5), Sheet(1, 1), Sheet(0, 3));
        var post = new CIFiberPostProcessor(OneProgram());

        var lines = Post(nest);

        Assert.Equal(new[] { "JOB.cnc" }, post.GetOutputFiles(nest, "JOB.cnc"));
        Assert.Equal(
            new[]
            {
                "( Sheet number - 1 )", "( Layout 1 - 1 of 5 )",
                "( Sheet number - 2 )", "( Layout 1 - 2 of 5 )",
                "( Sheet number - 3 )", "( Layout 1 - 3 of 5 )",
                "( Sheet number - 4 )", "( Layout 1 - 4 of 5 )",
                "( Sheet number - 5 )", "( Layout 1 - 5 of 5 )",
                "( Sheet number - 6 )",
            },
            lines.Where(l => l.StartsWith("( Sheet number") || l.StartsWith("( Layout")));
        Assert.Equal(5, lines.Count(l => l == "L CHANGE_PALLET.NC"));
        Assert.Equal(5, lines.Count(l => l == "M00"));
        Assert.Equal(1 + 5 * 3, lines.Count(l => l == "M30")); // the end, and three pallet checks a change
        Assert.Contains("( 6 SHEETS - SHEET CHANGE NOT YET TRIED ON THE MACHINE )", lines);

        // Part numbers start over on each sheet, and are set in each of the five changes.
        Assert.Equal(6 + 5, lines.Count(l => l == "V.E.R4=1"));
        Assert.Equal(5, lines.Count(l => l == "V.E.R4=2"));
    }

    [Fact]
    public void RestartLabels_AreUniqueAndCountUpThroughTheProgram()
    {
        var lines = Post(NestOf(Sheet(3, 4), Sheet(2, 2)));

        Assert.Equal(Enumerable.Range(1, 16), Labels(lines));
        foreach (var label in Labels(lines))
        {
            // Each label is followed by its own V.E.R3, so a restart jumps back to the same cut.
            var at = Array.IndexOf(lines, $"N{label}:");
            Assert.Equal($"V.E.R3={label}", lines[at + 2]);
        }
    }

    private static readonly string[] StopWithoutAPallet =
    {
        "#FLUSH WAIT",
        "$IF V.E.TOP_TABLE_IN == 0",
        "$IF V.E.BOTTOM_TABLE_IN == 0",
        "#MSG SYN HMI [\"NO PALLET DETECTED IN THE MACHINE - PROGRAM STOPPED\"]",
        "M71",
        "M30",
        "$ENDIF",
        "$ENDIF",
        "P60=V.E.TOP_TABLE_IN",
        "P61=V.E.BOTTOM_TABLE_IN",
    };

    // Each table flag must now hold what the other one held before the swap.
    private static readonly string[] StopUnlessSwapped =
    {
        "#FLUSH WAIT",
        "G04 0.5",
        "#FLUSH WAIT",
        "$IF V.E.TOP_TABLE_IN != P61",
        "#MSG SYN HMI [\"PALLETS DID NOT SWAP - CHECK WHICH SHEET IS IN THE MACHINE\"]",
        "M71",
        "M30",
        "$ENDIF",
        "$IF V.E.BOTTOM_TABLE_IN != P60",
        "#MSG SYN HMI [\"PALLETS DID NOT SWAP - CHECK WHICH SHEET IS IN THE MACHINE\"]",
        "M71",
        "M30",
        "$ENDIF",
    };

    [Fact]
    public void BetweenSheets_StopsForTheOperator_SwapsInMetric_AndPointsRestartAtTheNewSheet()
    {
        var lines = Post(NestOf(Sheet(2, 2)));

        Assert.Equal(
            new[] { "M00" }.Concat(StopWithoutAPallet).Concat(new[] { "G90 G71", "L CHANGE_PALLET.NC" })
                .Concat(StopUnlessSwapped).Concat(new[]
                {
                    "G90 G70", "V.E.PART_NO=0", "V.P.PART_NO=0", "V.E.R3=3", "V.E.R4=1",
                }),
            SheetChange(lines, 2));
        Assert.Contains("N3:", lines.Skip(Array.IndexOf(lines, "( Sheet number - 2 )")));
    }

    [Fact]
    public void SeveralSheets_StartAndEndTheProgramOnce_SoEverySheetKeepsTheFirstZero()
    {
        var lines = Post(NestOf(Sheet(1, 3), Sheet(2, 1, 48, 96)));

        Assert.Single(lines, "L PROGRAMSTART.NC");
        Assert.Single(lines, "L PROGRAMEND.NC");
        Assert.Equal(3, lines.Count(l => l == "L CHANGE_PALLET.NC"));
        // The end macro swaps the last sheet out itself when the control is set to.
        Assert.Equal(new[] { "( PART END )", "/L \"L0\"", "L PROGRAMEND.NC", "M30", "%", "" }, lines.TakeLast(6));
    }

    [Fact]
    public void MillimeterNest_StaysMetricAfterThePalletChange()
    {
        var nest = NestOf(Sheet(2, 2, 50, 100));
        nest.Units = Units.Millimeters;

        var change = SheetChange(Post(nest), 2);

        Assert.DoesNotContain(change, l => l.Contains("G70"));
        Assert.Equal(2, change.Count(l => l == "G90 G71"));
    }

    [Fact]
    public void TheStopAndTheNote_CanBeTurnedOff_ButNotThePalletChecks()
    {
        var config = new CIFiberPostConfig
        {
            OneProgramPerSheet = false,
            PauseBeforePalletChange = false,
            NoteUntriedSheetChange = false,
            PalletChangeCode = " M51 ",
        };

        var lines = Post(NestOf(Sheet(1, 2)), config);

        Assert.Equal(
            StopWithoutAPallet.Concat(new[] { "G90 G71", "M51" }).Concat(StopUnlessSwapped)
                .Concat(new[] { "G90 G70", "V.E.PART_NO=0", "V.P.PART_NO=0", "V.E.R3=2", "V.E.R4=1" }),
            SheetChange(lines, 2));
        Assert.Contains("( 2 SHEETS )", lines);
    }

    [Fact]
    public void MillimeterNest_WithOneUnitCodeForBoth_StillPosts()
    {
        var nest = NestOf(Sheet(2, 2, 50, 100));
        nest.Units = Units.Millimeters;

        var config = OneProgram();
        config.MetricUnitCode = config.InchUnitCode = 1;

        Assert.Contains("( Sheet number - 2 )", Post(nest, config));
    }

    [Theory]
    [InlineData("CHANGE_PALLET.NC", "L CHANGE_PALLET.NC")]
    [InlineData("L CHANGE_PALLET.NC", "L CHANGE_PALLET.NC")]
    [InlineData("L30", "/L \"L30\"")]
    [InlineData("M51", "M51")]
    public void ThePalletChange_IsCalledByName_AndOtherCodesAreWrittenAsTyped(string code, string written)
    {
        var config = OneProgram();
        config.PalletChangeCode = code;

        var change = SheetChange(Post(NestOf(Sheet(1, 2)), config), 2).ToList();

        Assert.Equal(written, change[change.IndexOf("G90 G71") + 1]);
    }

    [Fact]
    public void AMacroNameTypedWithItsL_IsCalledOnce()
    {
        var config = OneProgram();
        config.ProgramStartMacro = " l  PROGRAMSTART.NC ";
        config.ProgramEndMacro = "/L PROGRAMEND.NC";

        Assert.Equal(Post(NestOf(Sheet(2, 2))), Post(NestOf(Sheet(2, 2)), config));
    }

    [Fact]
    public void DifferentSheetSizes_ShareAProgram_AndARestartGetsItsSheetsSize()
    {
        var lines = Post(NestOf(Sheet(2, 2), Sheet(1, 1, 48, 96)));

        Assert.DoesNotContain(SheetChange(lines, 2), l => l.Contains("SIZE")); // the same layout again
        Assert.Contains("V.E.X_SIZE = 96.000", SheetChange(lines, 3));
        Assert.Contains("V.E.Y_SIZE = 48.000", SheetChange(lines, 3));

        // Sheet 3 starts at label 5; the check sits before the first start macro.
        var check = Array.IndexOf(lines, "$IF V.E.R3 >= 5");
        Assert.Equal(
            new[]
            {
                "$IF V.E.R3 >= 5", "V.E.X_SIZE = 96.000", "V.E.Y_SIZE = 48.000", "$ENDIF",
                "G90", "L PROGRAMSTART.NC", "P3=V.E.R3", "$GOTO NP3:", "N0:",
            },
            lines.Skip(check).Take(9));
        Assert.Single(lines, l => l.StartsWith("$IF V.E.R3"));
    }

    [Fact]
    public void SeveralSheets_WithoutAPalletChange_AreRefused()
    {
        var config = new CIFiberPostConfig { OneProgramPerSheet = false, PalletChangeCode = " " };

        var ex = Assert.Throws<InvalidOperationException>(() => Post(NestOf(Sheet(1, 2)), config));

        Assert.Contains("on top of the last", ex.Message);
        Post(NestOf(Sheet(1, 1)), config); // one sheet needs none
    }

    [Fact]
    public void RestartNumbers_StopAt9999_WritingNothing()
    {
        // 3 cuts a sheet: 3333 sheets use 9999 restart numbers, one more sheet goes past.
        var full = Post(NestOf(Sheet(3, 3333)));
        Assert.Equal(9999, Labels(full).Max());

        var path = Path.Combine(Path.GetTempPath(), $"cifiber-{Guid.NewGuid():N}.cnc");
        var ex = Assert.Throws<InvalidOperationException>(() =>
            new CIFiberPostProcessor(OneProgram()).Post(NestOf(Sheet(3, 3334)), path));
        Assert.Contains("10002", ex.Message);
        Assert.Contains("9999", ex.Message);
        Assert.Contains("One program per sheet", ex.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void OneProgramPerSheet_SaysHowOftenToRunARepeatedLayout()
    {
        var lines = Post(NestOf(Sheet(1, 5)), new CIFiberPostConfig { OneProgramPerSheet = true });

        Assert.Contains("( RUN THIS PROGRAM 5 TIMES - 5 SHEETS )", lines);
        Assert.Single(lines, l => l.StartsWith("( Sheet number"));
        Assert.DoesNotContain("L CHANGE_PALLET.NC", lines);

        Assert.DoesNotContain(
            Post(NestOf(Sheet(1, 1)), new CIFiberPostConfig { OneProgramPerSheet = true }),
            l => l.StartsWith("( RUN"));
    }

    private static readonly string[] MoveToLastZero =
    {
        "$IF V.E.R3 == 0",
        "#ROTATION OFF",
        "G90 G71 G53",
        "G00 Z0",
        "G00 X V.E.X_WORK_OFFSET Y V.E.Y_WORK_OFFSET",
        "$ENDIF",
    };

    [Fact]
    public void StartAtLastZero_MovesThereOnceBeforeTheStartMacro_ExceptOnARestart()
    {
        var config = OneProgram();
        config.StartAtLastZero = true;

        var lines = Post(NestOf(Sheet(1, 2)), config);

        var start = Array.IndexOf(lines, "L PROGRAMSTART.NC");
        Assert.Equal(new[] { "G90" }.Concat(MoveToLastZero), lines[(start - 7)..start]);
        Assert.Single(lines, "G90 G71 G53");
        Assert.Single(lines, "$IF V.E.R3 == 0");
    }

    [Fact]
    public void StartAtLastZero_IsOffUnlessSet_AndLeavesTheCutsAlone()
    {
        var nest = NestOf(Sheet(2, 1));
        var plain = Post(nest);
        var config = OneProgram();
        config.StartAtLastZero = true;
        var moved = Post(nest, config);

        Assert.DoesNotContain(plain, l => l.Contains("WORK_OFFSET") || l.Contains("G53"));
        var block = Array.IndexOf(moved, MoveToLastZero[0]);
        Assert.Equal(MoveToLastZero, moved[block..(block + MoveToLastZero.Length)]);
        Assert.Equal(plain, moved[..block].Concat(moved[(block + MoveToLastZero.Length)..]));
    }

    [Fact]
    public void StartAtLastZero_ReadsBackWithoutWarnings_AndAsTheSameCuts()
    {
        var nest = NestOf(Sheet(2, 2));
        var config = new CIFiberPostConfig { OneProgramPerSheet = false, StartAtLastZero = true };
        var post = new CIFiberPostProcessor(config);

        var read = post.Read(new StringReader(CIFiberReplay.Post(nest, config)), "N26-0001.nc");
        var plain = post.Read(new StringReader(CIFiberReplay.Post(nest, new CIFiberPostConfig())), "N26-0001.nc");

        Assert.Empty(read.Warnings);
        Assert.Equal(plain.Sheets.Count, read.Sheets.Count);
        Assert.Equal(
            plain.Sheets.SelectMany(s => s.Parts).Select(part => part.Cuts.Count),
            read.Sheets.SelectMany(s => s.Parts).Select(part => part.Cuts.Count));
    }

    [Fact]
    public void OneSheet_HasNoSheetChangeLines()
    {
        var lines = Post(NestOf(Sheet(1, 1)));

        Assert.DoesNotContain(lines, l => l.Contains("SHEETS"));
        Assert.Single(lines, "L PROGRAMSTART.NC");
        Assert.Equal(new[] { "/L \"L0\"", "L PROGRAMEND.NC", "M30", "%", "" }, lines.TakeLast(5));
    }
}
