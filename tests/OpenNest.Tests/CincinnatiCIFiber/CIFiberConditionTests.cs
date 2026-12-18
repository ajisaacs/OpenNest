using System.Linq;
using System.Text.Json;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Posts.CincinnatiCIFiber;

namespace OpenNest.Tests.CincinnatiCIFiber;

/// <summary>
/// The CI Fiber post picks the cutting condition (L4 large, L3 medium, L2 small) by each contour's
/// size, never by whether it is a hole or the outside.
/// </summary>
public class CIFiberConditionTests
{
    private static CIFiberPostConfig ThreeConditions() => new() { SmallUpToSize = 0.1 };

    /// <summary>The condition macro of each contour, in posting order.</summary>
    private static string[] Conditions(Nest nest, CIFiberPostConfig? config = null)
    {
        var lines = CIFiberReplay.Post(nest, config).Split('\n');
        return lines
            .Where((_, i) => i + 1 < lines.Length && lines[i + 1] is "G41" or "G42")
            .ToArray();
    }

    private static Nest NestOf(Program program, Units units = Units.Inches)
    {
        var plate = new Plate(60, 120);
        plate.Parts.Add(new Part(new Drawing("SYN-SIZE", program), new Vector(1, 1)));
        var nest = new Nest("N26-0001") { Thickness = 0.06, Units = units, Material = new Material("Mild Steel") };
        nest.Plates.Add(plate);
        return nest;
    }

    private static void AddCircle(Program program, Vector center, double diameter)
    {
        var start = center + new Vector(0, -diameter / 2);
        program.Codes.Add(new RapidMove(center));
        program.Codes.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(start, center, RotationType.CCW) { Layer = LayerType.Cut });
    }

    private static void AddPath(Program program, Vector pierce, params Vector[] points)
    {
        program.Codes.Add(new RapidMove(pierce));
        program.Codes.Add(new LinearMove(points[0]) { Layer = LayerType.Leadin });
        foreach (var point in points.Skip(1))
            program.Codes.Add(new LinearMove(point) { Layer = LayerType.Cut });
    }

    private static void AddRectangle(Program program, Vector corner, double width, double height) =>
        AddPath(program, corner + new Vector(width / 2, height / 2),
            corner, corner + new Vector(width, 0), corner + new Vector(width, height), corner + new Vector(0, height), corner);

    [Theory]
    [InlineData(0.14, "L2")] // Cincinnati's own program cuts 0.14 to 0.16 in holes with L2
    [InlineData(0.15, "L2")]
    [InlineData(0.16, "L2")]
    [InlineData(0.2, "L2")]
    [InlineData(0.201, "L4")]
    [InlineData(1.0, "L4")] // Cincinnati's October 2026 sample
    public void Defaults_ReproduceCincinnatisPrograms(double diameter, string expected)
    {
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(5, 5), diameter);
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { $"/L \"{expected}\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(0.05, "L2")]
    [InlineData(0.1, "L2")]
    [InlineData(0.101, "L3")]
    [InlineData(0.2, "L3")]
    [InlineData(0.201, "L4")]
    public void Limits_BelongToTheSmallerCondition(double diameter, string expected)
    {
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(5, 5), diameter);
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal($"/L \"{expected}\"", Conditions(NestOf(program), ThreeConditions())[0]);
    }

    [Fact]
    public void SmallOutside_GoesBySizeToo()
    {
        var program = new Program(Mode.Absolute);
        AddRectangle(program, Vector.Zero, 0.15, 0.15);

        Assert.Equal(new[] { "/L \"L3\"" }, Conditions(NestOf(program), ThreeConditions()));
    }

    [Fact]
    public void Slot_CountsAsItsWidth_AndAnOpenPathAsItsLength()
    {
        var program = new Program(Mode.Absolute);
        AddRectangle(program, new Vector(2, 2), 3, 0.15);
        AddPath(program, new Vector(5, 6), new Vector(5, 6.1), new Vector(7, 6.1));
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L3\"", "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program), ThreeConditions()));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(90)]
    public void TurningThePart_DoesNotChangeTheCondition(double degrees)
    {
        // A 0.15 slot with round ends, a 0.19 square and a long cut slightly wider than the limit.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(3, 2.075)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(new Vector(5, 2)) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(new Vector(5, 2.15), new Vector(5, 2.075), RotationType.CCW) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(new Vector(2, 2.15)) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(new Vector(2, 2), new Vector(2, 2.075), RotationType.CCW) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Cut });
        AddRectangle(program, new Vector(7, 7), 0.19, 0.19);
        AddRectangle(program, new Vector(2, 5), 3, 0.21);
        AddRectangle(program, Vector.Zero, 10, 10);
        var nest = NestOf(program);
        nest.Plates[0].Parts[0].Rotate(OpenNest.Math.Angle.ToRadians(degrees));

        Assert.Equal(new[] { "/L \"L2\"", "/L \"L2\"", "/L \"L4\"", "/L \"L4\"" }, Conditions(nest));
    }

    [Theory]
    [InlineData(RotationType.CW)]
    [InlineData(RotationType.CCW)]
    public void ArcsCountByHowFarTheyReach(RotationType rotation)
    {
        // A 0.3 circle in two halves starting off the axes: its ends alone span less.
        var program = new Program(Mode.Absolute);
        var center = new Vector(5, 5);
        var offset = new Vector(0.15 * System.Math.Cos(0.1), 0.15 * System.Math.Sin(0.1));
        var start = center + offset;
        var across = center - offset;
        program.Codes.Add(new RapidMove(center));
        program.Codes.Add(new LinearMove(start) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(across, center, rotation) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(start, center, rotation) { Layer = LayerType.Cut });
        // A lead-out does not make it larger.
        program.Codes.Add(new LinearMove(center) { Layer = LayerType.Leadout });
        AddRectangle(program, Vector.Zero, 10, 10);
        var nest = NestOf(program);

        Assert.Equal("/L \"L4\"", Conditions(nest, new CIFiberPostConfig { LargeAboveSize = 0.299 })[0]);
        Assert.Equal("/L \"L3\"", Conditions(nest, new CIFiberPostConfig { LargeAboveSize = 0.301 })[0]);
    }

    [Theory]
    [InlineData(5.0, "L2")]
    [InlineData(5.2, "L4")]
    public void MillimeterNest_ComparesInInches(double diameter, string expected)
    {
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(20, 20), diameter);
        AddRectangle(program, Vector.Zero, 50, 50);

        Assert.Equal($"/L \"{expected}\"", Conditions(NestOf(program, Units.Millimeters))[0]);
    }

    [Fact]
    public void MacroNames_AreConfigurable()
    {
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(5, 5), 0.05);
        AddCircle(program, new Vector(6, 5), 0.15);
        AddRectangle(program, Vector.Zero, 10, 10);
        var config = new CIFiberPostConfig { SmallUpToSize = 0.1, LayerSmall = "S", LayerMedium = "M", LayerLarge = "F" };

        Assert.Equal(new[] { "/L \"S\"", "/L \"M\"", "/L \"F\"" }, Conditions(NestOf(program), config));
    }

    // Settings as an older version saved them: L2 for every hole, L4 for every outside.
    private const string OldSettings = """
        {
          "ConfigurationName": "OLD",
          "SkipScribe": true,
          "OneProgramPerSheet": true,
          "PalletChangeCode": "M50",
          "LayerCancel": "L0",
          "LayerInteriorLeadin": "L2",
          "LayerExteriorLeadin": "L4",
          "LayerCut": "L6"
        }
        """;

    [Fact]
    public void OldSettings_LoadWithoutKeepingL2OnEveryHole()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        post.LoadConfig(OldSettings);

        Assert.Equal("OLD", post.Config.ConfigurationName);
        Assert.True(post.Config.OneProgramPerSheet); // a saved choice stays
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(5, 5), 1.0);
        AddRectangle(program, Vector.Zero, 10, 10);
        Assert.Equal(new[] { "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program), post.Config));

        // The retired names are not written back.
        var saved = post.SerializeConfig();
        Assert.DoesNotContain("LayerInteriorLeadin", saved);
        Assert.DoesNotContain("LayerExteriorLeadin", saved);
    }

    [Fact]
    public void Defaults_NeverWriteTheMediumCondition()
    {
        var config = new CIFiberPostConfig();

        Assert.Equal(config.LargeAboveSize, config.SmallUpToSize);
        Assert.All(new[] { 0.01, 0.15, 0.2, 0.2001, 0.5, 1.0, 40.0 }, size => Assert.NotEqual("L3", config.ConditionFor(size)));
    }

    [Fact]
    public void FastAndSlowSettings_LoadAsLargeAndSmall()
    {
        var config = CIFiberPostConfig.FromJson(
            """{ "FastAboveSize": 0.5, "SlowUpToSize": 0.12, "LayerFast": "L44", "LayerSlow": "L22", "LayerExteriorLeadin": "X" }"""
        );
        var both = CIFiberPostConfig.FromJson(
            """{ "FastAboveSize": 0.5, "LargeAboveSize": 0.3, "SlowUpToSize": 0.12, "SmallUpToSize": 0.1, "LayerFast": "L44", "LayerLarge": "L4" }"""
        );

        Assert.Equal(0.5, config.LargeAboveSize);
        Assert.Equal(0.12, config.SmallUpToSize);
        Assert.Equal("L44", config.LayerLarge);
        Assert.Equal("L22", config.LayerSmall);
        Assert.Equal("L3", config.ConditionFor(0.3));
        Assert.Equal(0.3, both.LargeAboveSize);
        Assert.Equal(0.1, both.SmallUpToSize);
        Assert.Equal("L4", both.LayerLarge);

        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        post.LoadConfig("""{ "FastAboveSize": 0.5, "LayerSlow": "L22" }""");
        var saved = post.SerializeConfig();
        Assert.DoesNotContain("FastAboveSize", saved);
        Assert.DoesNotContain("LayerSlow", saved);
        Assert.Contains("\"LargeAboveSize\": 0.5", saved);
    }

    [Fact]
    public void OldSettings_MacrosTheShopChangedAreKept_UnlessTheNewNamesAreSaved()
    {
        var changed = OldSettings.Replace("\"L4\"", "\"L44\"").Replace("\"L2\"", "\"L22\"");

        var config = CIFiberPostConfig.FromJson(changed);
        var both = CIFiberPostConfig.FromJson("""{ "LayerExteriorLeadin": "L44", "LayerInteriorLeadin": "L22", "LayerFast": "L5", "LayerSlow": "L6" }""");

        Assert.Equal("L44", config.LayerLarge);
        Assert.Equal("L22", config.LayerSmall);
        Assert.Equal("L5", both.LayerLarge);
        Assert.Equal("L6", both.LayerSmall);
        Assert.Throws<JsonException>(() => new CIFiberPostProcessor(new CIFiberPostConfig()).LoadConfig("null"));
    }
}
