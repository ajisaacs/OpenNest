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
    private static CIFiberPostConfig ThreeConditions() => LargeAbove(0.2);

    private static CIFiberPostConfig LargeAbove(double inches) =>
        new() { SmallUpToDiameter = 0.1, LargeAboveDiameter = inches };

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
    [InlineData(0.05, "L2")] // Cincinnati's June 2026 calibration program: 0.05 to 1 in circles
    [InlineData(0.125, "L2")]
    [InlineData(0.15, "L2")] // their August 2026 nest cuts 0.14 to 0.16 in holes with L2
    [InlineData(0.25, "L2")]
    [InlineData(0.3, "L2")] // their May 2026 hole test: 0.1 to 0.3 in with L2, 0.4 to 0.7 in with L3
    [InlineData(0.375, "L2")]
    [InlineData(0.38, "L3")]
    [InlineData(0.4, "L3")]
    [InlineData(0.5, "L3")]
    [InlineData(0.7, "L3")]
    [InlineData(0.832, "L3")] // the area of a rounded cutout in their December 2026 nest
    [InlineData(0.9, "L3")]
    [InlineData(0.905, "L4")]
    [InlineData(1.0, "L4")] // and their October 2026 sample
    public void Defaults_ReproduceCincinnatisCircles(double diameter, string expected)
    {
        var program = new Program(Mode.Absolute);
        AddCircle(program, new Vector(5, 5), diameter);
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { $"/L \"{expected}\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(0.25, 0.25, "L2")]
    [InlineData(0.25, 1.0, "L3")] // as wide as the square above and as long as the 1 in square below
    [InlineData(1.0, 0.25, "L3")]
    [InlineData(1.0, 1.0, "L4")]
    public void Defaults_ReproduceCincinnatisRectangles_WhichGoByArea(double width, double height, string expected)
    {
        var program = new Program(Mode.Absolute);
        AddRectangle(program, new Vector(4, 4), width, height);
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { $"/L \"{expected}\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(0.375, 3, "L2")]
    [InlineData(0.375, 4, "L2")]
    [InlineData(0.9, 3, "L3")]
    [InlineData(0.9, 4, "L3")]
    public void HolesAtALimit_GetOneCondition_WhateverTheRounding(double diameter, int decimals, string expected)
    {
        // The same hole pierced toward 36 angles, as read back from a program with rounded coordinates.
        Vector Rounded(Vector v) => new(System.Math.Round(v.X, decimals), System.Math.Round(v.Y, decimals));
        var program = new Program(Mode.Absolute);
        for (var i = 0; i < 36; i++)
        {
            var center = new Vector(2 + i % 6 * 1.2, 2 + i / 6 * 1.2);
            var angle = OpenNest.Math.Angle.ToRadians(10 * i + 3);
            var start = Rounded(center + new Vector(System.Math.Cos(angle), System.Math.Sin(angle)) * (diameter / 2));
            program.Codes.Add(new RapidMove(center));
            program.Codes.Add(new LinearMove(start) { Layer = LayerType.Leadin });
            program.Codes.Add(new ArcMove(start, center, RotationType.CCW) { Layer = LayerType.Cut });
        }
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.All(Conditions(NestOf(program)).SkipLast(1), condition => Assert.Equal($"/L \"{expected}\"", condition));
    }

    [Theory]
    [InlineData(0.25, 1.0, "L3")]
    [InlineData(0.85, 0.85, "L4")]
    [InlineData(4.0, 4.0, "L4")]
    public void ATab_DoesNotChangeTheCondition(double width, double height, string expected)
    {
        Program Outline(double gap)
        {
            var program = new Program(Mode.Absolute);
            AddPath(program, new Vector(-0.25, height), new Vector(0, height), new Vector(width, height),
                new Vector(width, 0), Vector.Zero, new Vector(0, height - gap));
            program.Codes.Add(new LinearMove(new Vector(-0.1, height - gap - 0.05)) { Layer = LayerType.Leadout });
            return program;
        }

        Assert.Equal(new[] { $"/L \"{expected}\"" }, Conditions(NestOf(Outline(0))));
        Assert.Equal(new[] { $"/L \"{expected}\"" }, Conditions(NestOf(Outline(0.03))));
    }

    [Fact]
    public void ATabAtASixtyDegreeTip_DoesNotDependOnTheRotation()
    {
        // A 0.9 in equilateral triangle, medium by area, tabbed 0.03 in short of a tip.
        var tip = new Vector(0.45, 0.45 * System.Math.Sqrt(3));
        var program = new Program(Mode.Absolute);
        AddPath(program, new Vector(0, -0.2), Vector.Zero, tip, new Vector(0.9, 0), new Vector(0.03, 0));

        for (var degrees = 0; degrees < 360; degrees += 5)
        {
            var nest = NestOf(program);
            nest.Plates[0].Parts[0].Rotate(OpenNest.Math.Angle.ToRadians(degrees));
            Assert.Equal(new[] { "/L \"L3\"" }, Conditions(nest));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HalfOfANarrowCutoutWithTwoTabs_CountsAsItsLength(bool roundEnd)
    {
        // Half of a 0.25 x 3 cutout, cut from a tab in one long side around the end to a tab in the
        // other: the ends are as near as the cutout is wide, but nothing is closed there.
        var program = new Program(Mode.Absolute);
        var start = new Vector(4, 4);
        var end = new Vector(4, 4.25);
        AddPath(program, new Vector(4.1, 4.1), start, new Vector(5.485, 4));
        if (roundEnd)
            program.Codes.Add(new ArcMove(new Vector(5.485, 4.25), new Vector(5.485, 4.125), RotationType.CCW) { Layer = LayerType.Cut });
        else
            program.Codes.Add(new LinearMove(new Vector(5.485, 4.25)) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(end) { Layer = LayerType.Cut });
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(RotationType.CW, 0.0)]
    [InlineData(RotationType.CCW, 0.0)]
    [InlineData(RotationType.CW, 1.45)]
    [InlineData(RotationType.CCW, 1.45)]
    public void ATabInARoundEnd_DoesNotChangeTheCondition(RotationType rotation, double tabAngle)
    {
        // A 0.25 x 1 slot with round ends, medium by area and large by length. Its 0.03 in tab is at
        // the tip of one end (0), or where that end meets the straight side the cut starts on (1.45).
        var side = rotation == RotationType.CCW ? 1 : -1;
        var near = new Vector(4.125, 5);
        var far = new Vector(4.875, 5);
        var radius = new Vector(0, 0.125 * side);
        Vector OnEnd(double angle) =>
            near + new Vector(-0.125 * System.Math.Cos(angle), -0.125 * side * System.Math.Sin(angle));
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(4.3, 5)));
        if (tabAngle == 0)
        {
            program.Codes.Add(new LinearMove(OnEnd(0.12)) { Layer = LayerType.Leadin });
            program.Codes.Add(new ArcMove(near - radius, near, rotation) { Layer = LayerType.Cut });
        }
        else
        {
            program.Codes.Add(new LinearMove(near - radius) { Layer = LayerType.Leadin });
        }
        program.Codes.Add(new LinearMove(far - radius) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(far + radius, far, rotation) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(near + radius) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(OnEnd(tabAngle - 0.12), near, rotation) { Layer = LayerType.Cut });
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L3\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Fact]
    public void ShortFirstMove_AndAnOvercut_DoNotChangeTheSize()
    {
        // A 0.25 x 0.9 cutout whose first corner is within the closing distance of its start, and
        // whose cut runs on past it. Its area is medium; its length would be large.
        var program = new Program(Mode.Absolute);
        AddPath(program, new Vector(4.1, 4.1), new Vector(4, 4), new Vector(4.0005, 4), new Vector(4.9, 4),
            new Vector(4.9, 4.25), new Vector(4, 4.25), new Vector(4, 4), new Vector(4.3, 4));
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L3\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(0.05, "L2")]
    [InlineData(0.1, "L2")]
    [InlineData(0.105, "L3")]
    [InlineData(0.2, "L3")]
    [InlineData(0.205, "L4")]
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
    public void OpenPath_CountsAsItsLength()
    {
        var program = new Program(Mode.Absolute);
        AddPath(program, new Vector(5, 6), new Vector(5, 6.1), new Vector(7, 6.1));
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program), ThreeConditions()));
    }

    [Fact]
    public void OpenPath_StartingWithShortMoves_StillCountsItsWholeLength()
    {
        var program = new Program(Mode.Absolute);
        AddPath(program, new Vector(5, 6), new Vector(5, 6.1), new Vector(5.0005, 6.1),
            new Vector(5.0005, 6.1005), new Vector(7, 6.1));
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Fact]
    public void OpenArc_CountsAsFarAsItReaches()
    {
        // Three quarters of a 0.93 in circle. Closed straight across, its area would be medium.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(5, 5)));
        program.Codes.Add(new LinearMove(new Vector(5.465, 5)) { Layer = LayerType.Leadin });
        program.Codes.Add(new ArcMove(new Vector(5, 4.535), new Vector(5, 5), RotationType.CCW) { Layer = LayerType.Cut });
        AddRectangle(program, Vector.Zero, 10, 10);

        Assert.Equal(new[] { "/L \"L4\"", "/L \"L4\"" }, Conditions(NestOf(program)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(45)]
    [InlineData(90)]
    public void TurningThePart_DoesNotChangeTheCondition(double degrees)
    {
        // A 0.15 x 5.15 slot with round ends, a 0.19 square and a 0.21 x 4 cutout.
        var program = new Program(Mode.Absolute);
        program.Codes.Add(new RapidMove(new Vector(3, 2.075)));
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Leadin });
        program.Codes.Add(new LinearMove(new Vector(7, 2)) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(new Vector(7, 2.15), new Vector(7, 2.075), RotationType.CCW) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(new Vector(2, 2.15)) { Layer = LayerType.Cut });
        program.Codes.Add(new ArcMove(new Vector(2, 2), new Vector(2, 2.075), RotationType.CCW) { Layer = LayerType.Cut });
        program.Codes.Add(new LinearMove(new Vector(3, 2)) { Layer = LayerType.Cut });
        AddRectangle(program, new Vector(7, 7), 0.19, 0.19);
        AddRectangle(program, new Vector(2, 5), 4, 0.21);
        AddRectangle(program, Vector.Zero, 10, 10);
        var nest = NestOf(program);
        nest.Plates[0].Parts[0].Rotate(OpenNest.Math.Angle.ToRadians(degrees));

        Assert.Equal(new[] { "/L \"L4\"", "/L \"L2\"", "/L \"L4\"", "/L \"L4\"" }, Conditions(nest));
    }

    [Theory]
    [InlineData(RotationType.CW)]
    [InlineData(RotationType.CCW)]
    public void ArcsCountByWhatTheyEnclose(RotationType rotation)
    {
        // A 0.3 circle in two halves: its ends alone enclose nothing.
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

        Assert.Equal("/L \"L4\"", Conditions(nest, LargeAbove(0.29))[0]);
        Assert.Equal("/L \"L3\"", Conditions(nest, LargeAbove(0.31))[0]);
    }

    [Theory]
    [InlineData(9.5, "L2")]
    [InlineData(9.6, "L3")]
    [InlineData(22.8, "L3")]
    [InlineData(23.0, "L4")]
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
        var config = ThreeConditions();
        config.LayerSmall = "S";
        config.LayerMedium = "M";
        config.LayerLarge = "F";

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
    public void LimitsSavedForTheNarrowWidth_AreDropped_AndTheMacroNamesKept()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig());
        post.LoadConfig(
            """
            {
              "FastAboveSize": 0.5, "LargeAboveSize": 0.2, "SlowUpToSize": 0.12, "SmallUpToSize": 0.2,
              "LayerFast": "L44", "LayerSlow": "L22"
            }
            """
        );
        var defaults = new CIFiberPostConfig();

        Assert.Equal(defaults.LargeAboveDiameter, post.Config.LargeAboveDiameter);
        Assert.Equal(defaults.SmallUpToDiameter, post.Config.SmallUpToDiameter);
        Assert.Equal("L44", post.Config.LayerLarge);
        Assert.Equal("L22", post.Config.LayerSmall);

        var saved = post.SerializeConfig();
        Assert.DoesNotContain("AboveSize", saved);
        Assert.DoesNotContain("UpToSize", saved);
        Assert.DoesNotContain("LayerFast", saved);
        Assert.DoesNotContain("LayerSlow", saved);
    }

    [Fact]
    public void SavedM50_FromBeforeTheChangePalletCall_BecomesTheCall()
    {
        var old = CIFiberPostConfig.FromJson(OldSettings);
        var chosen = CIFiberPostConfig.FromJson(OldSettings.Replace("\"M50\"", "\"M51\""));
        var blank = CIFiberPostConfig.FromJson(OldSettings.Replace("\"M50\"", "\"\""));

        Assert.Equal("CHANGE_PALLET.NC", old.PalletChangeCode);
        Assert.Equal("M51", chosen.PalletChangeCode);
        Assert.Equal("", blank.PalletChangeCode);
    }

    // An older version sharing the settings writes the saved text as it is, so it has to be the line.
    [Theory]
    [InlineData("CHANGE_PALLET.NC", "L CHANGE_PALLET.NC", "CHANGE_PALLET.NC")]
    [InlineData("L CHANGE_PALLET.NC", "L CHANGE_PALLET.NC", "CHANGE_PALLET.NC")]
    [InlineData("L16", "/L \"L16\"", "L16")]
    [InlineData("/L \"L16\"", "/L \"L16\"", "L16")]
    [InlineData("/L \"RAISE\"", "/L \"RAISE\"", "/L \"RAISE\"")]
    [InlineData("/L SWAP.NC", "/L SWAP.NC", "/L SWAP.NC")]
    [InlineData("M51", "M51", "M51")]
    [InlineData("M47\nG4X1", "M47\nG4X1", "M47\nG4X1")]
    [InlineData("", "", "")]
    [InlineData(null, null, null)]
    public void PalletAndHeadHeightCodes_AreSavedAsTheLine_AndLoadedAsTheName(string entered, string saved, string loaded)
    {
        static string[] Codes(CIFiberPostConfig c) =>
            [c.PalletChangeCode, c.HeadHeightLockCode, c.HeadHeightUnlockCode, c.HeadRaiseCode];
        var post = new CIFiberPostProcessor(new CIFiberPostConfig
        {
            PalletChangeCode = entered,
            HeadHeightLockCode = entered,
            HeadHeightUnlockCode = entered,
            HeadRaiseCode = entered,
        });

        var json = post.SerializeConfig();
        post.LoadConfig(json);

        using var document = System.Text.Json.JsonDocument.Parse(json);
        foreach (var name in new[] { "PalletChangeCode", "HeadHeightLockCode", "HeadHeightUnlockCode", "HeadRaiseCode" })
            Assert.Equal(saved, document.RootElement.GetProperty(name).GetString());
        Assert.All(Codes(post.Config), code => Assert.Equal(loaded, code));
    }

    [Fact]
    public void ALargeLimitSavedAtTheOldDefault_BecomesTheNewOne_UnlessThisVersionSavedIt()
    {
        CIFiberPostConfig Load(double limit) => CIFiberPostConfig.FromJson(
            $$"""{ "PalletChangeCode": "L CHANGE_PALLET.NC", "LargeAboveDiameter": {{limit.ToString(System.Globalization.CultureInfo.InvariantCulture)}} }""");
        var chosen = new CIFiberPostProcessor(new CIFiberPostConfig { LargeAboveDiameter = 0.75 });

        chosen.LoadConfig(chosen.SerializeConfig());

        Assert.Equal(new CIFiberPostConfig().LargeAboveDiameter, Load(0.75).LargeAboveDiameter);
        Assert.Equal(0.8, Load(0.8).LargeAboveDiameter);
        Assert.Equal(0.75, chosen.Config.LargeAboveDiameter);
    }

    [Fact]
    public void M50_ChosenInThisVersion_IsKept()
    {
        var post = new CIFiberPostProcessor(new CIFiberPostConfig { PalletChangeCode = "M50" });

        post.LoadConfig(post.SerializeConfig());

        Assert.Equal("M50", post.Config.PalletChangeCode);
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
