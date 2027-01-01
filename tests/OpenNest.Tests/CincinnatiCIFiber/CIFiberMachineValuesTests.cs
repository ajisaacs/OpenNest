using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// What the CI Fiber post takes from the nest's machine, handed over by the front end: the assist
/// gas, which picks the V.E.MATERIAL code when the table has a row for the material and gas, and
/// the material's density, which gives V.E.SHEET_WEIGHT when the nest's material has none.
/// </summary>
public class CIFiberMachineValuesTests
{
    private const double SteelDensity = 0.2836;

    private static Plate Sheet(double width = 60, double length = 120, int quantity = 1)
    {
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(0, -0.25)));
        program.Codes.Add(new LinearMove(Vector.Zero) { Layer = LayerType.Leadin });
        foreach (var corner in new[] { new Vector(0, 1), new Vector(1, 1), new Vector(1, 0), Vector.Zero })
            program.Codes.Add(new LinearMove(corner) { Layer = LayerType.Cut });

        var plate = new Plate(width, length) { Quantity = quantity };
        plate.Parts.Add(new Part(new Drawing("SYN-SQUARE", program), new Vector(1, 1)));
        return plate;
    }

    private static Nest NestOf(double density = 0, string gas = "", Units units = Units.Inches, params Plate[] plates)
    {
        var nest = new Nest("N26-0001")
        {
            Units = units,
            Thickness = units == Units.Millimeters ? 3 : 0.25,
            Material = new Material("Mild Steel", "", density),
            AssistGas = gas,
        };
        foreach (var plate in plates.Length > 0 ? plates : new[] { Sheet() })
            nest.Plates.Add(plate);
        return nest;
    }

    private static string[] Post(Nest nest, PostMachineValues? machine = null, CIFiberPostConfig? config = null)
    {
        var post = new CIFiberPostProcessor(config ?? new CIFiberPostConfig());
        if (machine != null)
            post.UseMachineValues(nest, machine);
        using var stream = new MemoryStream();
        post.Post(nest, stream);
        return Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", "").Split('\n');
    }

    private static string Material(string[] lines) => lines.Single(l => l.StartsWith("V.E.MATERIAL"));

    private static string[] Weights(string[] lines) => lines.Where(l => l.StartsWith("V.E.SHEET_WEIGHT")).ToArray();

    private static CIFiberPostConfig WithCodes(params (string Name, string Code)[] rows) =>
        new() { MaterialCodes = rows.ToDictionary(r => r.Name, r => r.Code) };

    // ----- assist gas -----

    [Theory]
    [InlineData("")]
    [InlineData("N2")]
    [InlineData("Air")]
    [InlineData("O2")]
    public void ATableThatNamesNoGas_GivesTheSameCodeForEveryGas(string gas)
    {
        var lines = Post(NestOf(), new PostMachineValues(gas, 0), WithCodes(("Mild Steel", "MSN")));

        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(lines));
    }

    [Fact]
    public void TheRowForTheMachinesGas_WinsOverTheMaterialsOwnRow()
    {
        var config = WithCodes(("Mild Steel", "MSN"), ("Mild Steel, Air", "MSA"));

        Assert.Equal("V.E.MATERIAL = \"MSA\"", Material(Post(NestOf(), new PostMachineValues("Air", 0), config)));
        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(Post(NestOf(), new PostMachineValues("N2", 0), config)));
        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(Post(NestOf(), null, config)));
    }

    [Fact]
    public void TheNestsOwnGas_WinsOverTheMachines()
    {
        var config = WithCodes(("Mild Steel", "MSN"), ("Mild Steel, Air", "MSA"), ("Mild Steel, O2", "MSO"));

        var lines = Post(NestOf(gas: " O2 "), new PostMachineValues("Air", 0), config);

        Assert.Equal("V.E.MATERIAL = \"MSO\"", Material(lines));
    }

    [Theory]
    [InlineData("mild steel,air")]
    [InlineData("  Mild Steel ,  AIR ")]
    public void AGasRow_MatchesWhateverItsCaseAndSpacing(string key)
    {
        var config = WithCodes(("Mild Steel", "MSN"), (key, "MSA"));

        Assert.Equal("V.E.MATERIAL = \"MSA\"", Material(Post(NestOf(), new PostMachineValues("Air", 0), config)));
    }

    [Fact]
    public void WithOnlyGasRows_AGasWithoutOneIsRefused()
    {
        var config = WithCodes(("Mild Steel, N2", "MSN"));

        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(Post(NestOf(), new PostMachineValues("N2", 0), config)));
        var refused = Assert.Throws<InvalidOperationException>(() => Post(NestOf(), new PostMachineValues("Air", 0), config));
        Assert.Contains("\"Mild Steel\" cut with Air", refused.Message);
        Assert.Contains("\"Mild Steel, Air\"", refused.Message);

        // No gas known at all: nothing says which row to take.
        Assert.Throws<InvalidOperationException>(() => Post(NestOf(), null, config));
    }

    [Fact]
    public void ABlankGasRow_FallsBackToTheMaterialsOwnRow()
    {
        var config = WithCodes(("Mild Steel", "MSN"), ("Mild Steel, Air", " "));

        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(Post(NestOf(), new PostMachineValues("Air", 0), config)));
    }

    [Fact]
    public void ValuesHandedOverForOneNest_AreNotUsedForAnother()
    {
        var config = WithCodes(("Mild Steel", "MSN"), ("Mild Steel, Air", "MSA"));
        var post = new CIFiberPostProcessor(config);
        post.UseMachineValues(NestOf(), new PostMachineValues("Air", SteelDensity));

        using var stream = new MemoryStream();
        post.Post(NestOf(), stream);
        var lines = Encoding.UTF8.GetString(stream.ToArray()).Replace("\r", "").Split('\n');

        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(lines));
        Assert.Empty(Weights(lines));
    }

    // ----- sheet weight -----

    [Fact]
    public void TheSheetWeight_IsWrittenInPoundsBetweenTheSizeAndTheUnit()
    {
        var lines = Post(NestOf(), new PostMachineValues("", SteelDensity)).ToList();

        // 60 x 120 x 0.25 in at 0.2836 lb/in3.
        var at = lines.IndexOf("V.E.SHEET_WEIGHT = 510.48");
        Assert.True(at > 0, string.Join("\n", lines.Take(12)));
        Assert.Equal("V.E.Y_SIZE = 60.000", lines[at - 1]);
        Assert.Equal("V.E.UNIT = 1", lines[at + 1]);
    }

    [Fact]
    public void TheNestMaterialsDensity_WinsOverTheMachines()
    {
        var lines = Post(NestOf(density: 0.1), new PostMachineValues("", SteelDensity));

        Assert.Equal(new[] { "V.E.SHEET_WEIGHT = 180.00" }, Weights(lines));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void WithNoDensity_TheWeightIsLeftOut(double density)
    {
        Assert.Empty(Weights(Post(NestOf(), new PostMachineValues("", density))));
        Assert.Empty(Weights(Post(NestOf())));
    }

    [Fact]
    public void WithNoThickness_TheWeightIsLeftOut()
    {
        var nest = NestOf(density: SteelDensity);
        nest.Thickness = 0;

        Assert.Empty(Weights(Post(nest)));
    }

    [Fact]
    public void TurnedOff_TheWeightIsLeftOut()
    {
        var config = new CIFiberPostConfig { WriteSheetWeight = false };

        Assert.Empty(Weights(Post(NestOf(density: SteelDensity), null, config)));
    }

    [Fact]
    public void AMillimeterNest_WritesKilograms()
    {
        // 1500 x 3000 x 3 mm of steel at 0.2836 lb/in3 (7.85 g/cm3) weighs about 106 kg.
        var nest = NestOf(density: SteelDensity, units: Units.Millimeters, plates: Sheet(1500, 3000));

        var weight = Assert.Single(Weights(Post(nest, null, new CIFiberPostConfig { MaxTableX = 4100, MaxTableY = 2100 })));

        Assert.Equal("V.E.SHEET_WEIGHT = 105.98", weight);
    }

    [Fact]
    public void SheetsOfDifferentSizes_EachGetTheirOwnWeight()
    {
        var nest = NestOf(density: SteelDensity, plates: new[] { Sheet(60, 120), Sheet(48, 96) });

        var lines = Post(nest, config: new CIFiberPostConfig { OneProgramPerSheet = false });

        // The header, the restart correction for the second sheet, and the sheet change.
        Assert.Equal(
            new[] { "V.E.SHEET_WEIGHT = 510.48", "V.E.SHEET_WEIGHT = 326.71", "V.E.SHEET_WEIGHT = 326.71" },
            Weights(lines));
        var restart = Array.IndexOf(lines, "$IF V.E.R3 >= 2");
        Assert.Equal(
            new[] { "V.E.X_SIZE = 96.000", "V.E.Y_SIZE = 48.000", "V.E.SHEET_WEIGHT = 326.71", "$ENDIF" },
            lines[(restart + 1)..(restart + 5)]);
    }

    [Fact]
    public void OneProgramPerSheet_WritesEachSheetsWeight()
    {
        var nest = NestOf(density: SteelDensity, plates: new[] { Sheet(60, 120), Sheet(48, 96) });
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { OneProgramPerSheet = true });
        var directory = Path.Combine(Path.GetTempPath(), "opennest-cif-weight-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            post.Post(nest, Path.Combine(directory, "N26-0001.nc"));

            var weights = Directory.GetFiles(directory).OrderBy(f => f, StringComparer.Ordinal)
                .Select(f => Assert.Single(Weights(File.ReadAllLines(f)))).ToList();
            Assert.Equal(new List<string> { "V.E.SHEET_WEIGHT = 510.48", "V.E.SHEET_WEIGHT = 326.71" }, weights);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void SettingsSavedWithTheOldWeightSwitchOff_StillWriteTheWeight()
    {
        // "EmitSheetWeight" wrote a weight of 0 and shipped off; it must not turn the real weight off.
        var config = CIFiberPostConfig.FromJson("""{ "ConfigurationName": "CI FIBER 8K", "EmitSheetWeight": false }""");

        Assert.True(config.WriteSheetWeight);
        Assert.Equal(new[] { "V.E.SHEET_WEIGHT = 510.48" }, Weights(Post(NestOf(density: SteelDensity), null, config)));
    }

    // ----- cut profiles -----

    [Fact]
    public void TheCutProfilesGas_PicksTheCode_AndItsLoadIsNoted()
    {
        var profile = new PostCutProfile("N2, 5 lens, 1.5 nozzle", "5", "1.5", "N2", "");
        var config = WithCodes(("Mild Steel", "MSO"), ("Mild Steel, N2", "MSN"));

        var lines = Post(NestOf(gas: "O2"), new PostMachineValues("N2", 0) { CutProfile = profile }, config);

        Assert.Equal("V.E.MATERIAL = \"MSN\"", Material(lines));
        Assert.Contains("( LENS 5 NOZZLE 1.5 GAS N2 )", lines);
        Assert.DoesNotContain(Post(NestOf(gas: "O2"), new PostMachineValues("N2", 0), config), l => l.Contains("LENS"));
    }

    [Fact]
    public void ACutProfileTheMachineLacks_IsRefused_BeforeAnythingIsWritten()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        var nest = NestOf();
        post.UseMachineValues(nest, new PostMachineValues("O2", 0) { MissingCutProfile = "Ar, 5 lens" });
        using var stream = new MemoryStream();

        var refusal = Assert.Throws<InvalidOperationException>(() => post.Post(nest, stream));

        Assert.Contains("\"Ar, 5 lens\"", refusal.Message);
        Assert.Equal(0, stream.Length);
    }
}
