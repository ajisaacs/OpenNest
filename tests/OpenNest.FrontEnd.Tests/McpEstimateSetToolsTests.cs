using System.Text.Json;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>MCP estimate_set: a JSON quote of session drawings that saves nothing and leaves the session as it was.</summary>
public sealed class McpEstimateSetToolsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-estimate-set-" + Guid.NewGuid());

    public McpEstimateSetToolsTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly MachineConfig Laser = new()
    {
        Name = "Laser 1",
        Units = UnitSystem.Inches,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Density = 0.2836,
                Thicknesses = { new ThicknessConfig { Value = 0.25, PlateSizes = ["48x96"] } },
            },
            new MaterialConfig { Name = "Aluminum", Grade = "5052", Density = 0.097, Thicknesses = { new ThicknessConfig { Value = 0.125 } } },
        },
    };

    // Made-up rates.
    private static readonly ShopRates Rates = new()
    {
        Machines =
        {
            ["Laser 1"] = new MachineRate { HourlyRate = 90 },
            ["Laser 2"] = new MachineRate { HourlyRate = 45, PackingPerPound = 3, SetupMinutes = 30 },
        },
        Materials =
        {
            new MaterialPrice { Name = "Mild Steel", PricePerPound = 0.5 },
            new MaterialPrice { Name = "Aluminum", PricePerPound = 2 },
        },
        SetupMinutes = 10,
        LaborRate = 30,
        Handling = new HandlingSettings { LoadMinutesPerSheet = 2, OnePersonMinutes = 0.5, TwoPeopleMinutes = 1.5 },
    };

    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, height);
        program.LineTo(width, height);
        program.LineTo(width, 0);
        program.LineTo(0, 0);
        return program;
    }

    // A loaded steel nest with one drawing and no plates, and a drawing added to it in the session.
    private static NestSession Session()
    {
        var nest = new Nest("Acme quote") { Thickness = 0.25, Material = new Material("Mild Steel", "A36") };
        nest.Drawings.Add(new Drawing("1001 A01 PT01", Rectangle(10, 10)) { UnloadOverride = UnloadHandling.TwoPeople });
        var session = new NestSession { Nest = nest };
        Assert.True(session.TryAddDrawing(new Drawing("1001 A01 PT02", Rectangle(12, 6))));
        return session;
    }

    // A second machine, not the default, that cuts steel slower and costs less an hour.
    private static readonly MachineConfig SlowLaser = new()
    {
        Name = "Laser 2",
        Units = UnitSystem.Inches,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Density = 0.2836,
                Thicknesses =
                {
                    new ThicknessConfig
                    {
                        Value = 0.25,
                        PlateSizes = ["48x96"],
                        Process = new ProcessConfig { Feedrate = 20, PierceSeconds = 2 },
                    },
                },
            },
        },
    };

    private MachineSettingsSource Settings()
    {
        var machines = Path.Combine(directory, "Machines");
        new LocalJsonProvider(machines).SaveMachine(Laser);
        new LocalJsonProvider(machines).SaveMachine(SlowLaser);
        var defaults = Path.Combine(directory, "defaults.json");
        new NestDefaults { Size = new Size(48, 96), PartSpacing = 0.25, MachineId = Laser.Id }.Save(defaults);
        return new MachineSettingsSource(
            new SharedSettingsSource(() => new NestStorageSettings(),
                _ => throw new InvalidOperationException("File mode never reaches the server.")),
            new MachineUserSettingsFile(Path.Combine(directory, "user-settings.json")),
            machines, defaults, Path.Combine(directory, "clamps.json"), Path.Combine(directory, "grid.json"));
    }

    private string Leads()
    {
        var path = Path.Combine(directory, "settings.json");
        File.WriteAllText(path, CuttingParametersSerializer.Serialize(new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            ExternalLeadOut = new NoLeadOut(),
            InternalLeadOut = new NoLeadOut(),
            PierceClearance = 0.05,
        }));
        return path;
    }

    [Fact]
    public async Task EstimateSet_GroupsNestsAndPricesSessionDrawings_AndChangesNothing()
    {
        var session = Session();
        var tools = new EstimateSetTools(session, Settings(), new ShopRatesLookup(() => Rates));
        var leads = Leads();
        var before = Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order().ToList();

        using var json = JsonDocument.Parse(await tools.EstimateSet(
            drawings:
            [
                new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 6 },
                new SetDrawingInput { Drawing = "1001 A01 PT02", Quantity = 3, Material = "Aluminum", Grade = "5052", Thickness = 0.125 },
            ],
            engine: "Rectangles", timeLimitSeconds: 20, cuttingParametersPath: leads));
        var root = json.RootElement;

        Assert.True(root.GetProperty("isComplete").GetBoolean(), root.ToString());
        var groups = root.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(["Aluminum", "Mild Steel"], groups.Select(g => g.GetProperty("material").GetString()));
        Assert.All(groups, g => Assert.Equal("Rectangles", g.GetProperty("engine").GetString()));
        Assert.All(groups, g => Assert.Equal("twoPallet", g.GetProperty("estimate").GetProperty("tableType").GetString()));
        Assert.All(groups, g => Assert.Equal("plannedForEstimate",
            g.GetProperty("estimate").GetProperty("plates")[0].GetProperty("plan").GetString()));
        var drawings = root.GetProperty("drawings").EnumerateArray().ToList();
        Assert.Equal(["1001 A01 PT01", "1001 A01 PT02"], drawings.Select(d => d.GetProperty("name").GetString()));
        Assert.Equal(groups[1].GetProperty("key").GetString(), drawings[0].GetProperty("group").GetString());
        Assert.Equal((6, 6, 0), (drawings[0].GetProperty("requested").GetInt32(), drawings[0].GetProperty("placed").GetInt32(),
            drawings[0].GetProperty("unplaced").GetInt32()));
        Assert.All(drawings, d => Assert.True(d.GetProperty("perPiece").GetProperty("seconds").GetDouble() > 0));

        var total = root.GetProperty("totals").GetProperty("cost").GetProperty("total").GetDouble();
        Assert.Equal(groups.Sum(g => g.GetProperty("estimate").GetProperty("totals").GetProperty("cost").GetProperty("total").GetDouble()),
            total, 3);
        Assert.Equal(drawings.Sum(d => d.GetProperty("perPiece").GetProperty("cost").GetDouble() * d.GetProperty("placed").GetInt32()),
            total, 2);
        Assert.Equal(groups.Sum(g => g.GetProperty("sheets").GetInt32()), root.GetProperty("totals").GetProperty("sheets").GetInt32());
        // Handling: every sheet loaded and every part unloaded at the labor rate, the drawing's own class kept.
        var handling = root.GetProperty("totals").GetProperty("cost").GetProperty("handling").GetDouble();
        Assert.True(handling > 0);
        Assert.Equal(groups.Sum(g => g.GetProperty("estimate").GetProperty("totals").GetProperty("cost").GetProperty("handling").GetDouble()),
            handling, 3);
        Assert.True(root.GetProperty("totals").GetProperty("handlingSeconds").GetDouble() > 0);
        var steel = groups[1].GetProperty("estimate").GetProperty("drawings")[0];
        Assert.Equal("twoPeople", steel.GetProperty("unload").GetProperty("handling").GetString());
        Assert.True(steel.GetProperty("unload").GetProperty("overridden").GetBoolean());

        // Nothing in the session or the settings changed.
        Assert.Empty(session.Nest.Plates);
        Assert.Equal(2, session.Nest.Drawings.Count);
        Assert.All(session.AllDrawings(), d => Assert.Equal((0, 0), (d.Quantity.Required, d.Quantity.Nested)));
        Assert.Equal(before, Directory.GetFileSystemEntries(directory, "*", SearchOption.AllDirectories).Order());
    }

    [Fact]
    public async Task EstimateSet_ReportsUnplacedParts_AndRefusesBadInput()
    {
        var session = Session();
        session.Nest.Drawings.Add(new Drawing("1001 A01 PT03", Rectangle(80, 80)));
        var tools = new EstimateSetTools(session, Settings(), new ShopRatesLookup(() => Rates));

        using var json = JsonDocument.Parse(await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT03", Quantity = 2 }],
            engine: "Rectangles", cuttingParametersPath: Leads()));
        var root = json.RootElement;
        Assert.False(root.GetProperty("isComplete").GetBoolean());
        Assert.Equal(2, root.GetProperty("totals").GetProperty("unplaced").GetInt32());
        // Nothing fits, so Auto Nest keeps no layout: the group is not nested and shows no price.
        var group = Assert.Single(root.GetProperty("groups").EnumerateArray());
        Assert.False(group.GetProperty("nested").GetBoolean());
        Assert.Equal(JsonValueKind.Null, group.GetProperty("estimate").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("totals").GetProperty("cost").GetProperty("total").ValueKind);
        Assert.Contains(root.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("could not keep a layout"));

        Assert.StartsWith("Error: no session drawing is named 'SYN-Z'",
            await tools.EstimateSet(drawings: [new SetDrawingInput { Drawing = "SYN-Z" }]));
        Assert.StartsWith("Error: Library sets and drawings need Database mode",
            await tools.EstimateSet(sets: [new OpenNest.Mcp.Database.ReleaseSetInput { Set = "Synthetic kit" }]));
        Assert.StartsWith("Error:", await tools.EstimateSet());
        Assert.StartsWith("Error: Unknown engine", await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT01" }], engine: "No such engine"));
        Assert.StartsWith("Error: cut type", await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT01", CutType = "saw" }]));
        Assert.StartsWith("Error:", await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 0 }], engine: "Rectangles"));
    }

    [Fact]
    public async Task EstimateSet_OnAnotherMachine_UsesItsRatesAndLeavesTheDefaultsAlone()
    {
        var session = Session();
        var settings = Settings();
        var tools = new EstimateSetTools(session, settings, new ShopRatesLookup(() => Rates));
        var steel = new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 4 };

        static (double Seconds, double HourlyRate) Steel(JsonElement root)
        {
            var estimate = Assert.Single(root.GetProperty("groups").EnumerateArray()).GetProperty("estimate");
            return (estimate.GetProperty("totals").GetProperty("seconds").GetDouble(),
                estimate.GetProperty("rates").GetProperty("hourlyRate").GetDouble());
        }

        using var byDefault = JsonDocument.Parse(await tools.EstimateSet(drawings: [steel], engine: "Rectangles",
            cuttingParametersPath: Leads()));
        using var byName = JsonDocument.Parse(await tools.EstimateSet(drawings: [steel], engine: "Rectangles",
            machine: "laser 2", cuttingParametersPath: Leads()));
        using var byId = JsonDocument.Parse(await tools.EstimateSet(drawings: [steel], engine: "Rectangles",
            machine: SlowLaser.Id.ToString(), cuttingParametersPath: Leads()));

        var standard = Steel(byDefault.RootElement);
        var slow = Steel(byName.RootElement);
        Assert.Equal(90, standard.HourlyRate);
        Assert.Equal(45, slow.HourlyRate);
        Assert.True(slow.Seconds > standard.Seconds, $"{slow.Seconds} should exceed {standard.Seconds}");
        Assert.Equal(slow, Steel(byId.RootElement));

        // Only the second machine packs: its parts' weight at 3 a pound, inside handling.
        static double Packing(JsonElement root) => root.GetProperty("totals").GetProperty("cost").GetProperty("packing").GetDouble();
        Assert.Equal(0, Packing(byDefault.RootElement));
        var group = Assert.Single(byName.RootElement.GetProperty("groups").EnumerateArray()).GetProperty("estimate");
        var drawing = Assert.Single(group.GetProperty("drawings").EnumerateArray());
        var pounds = drawing.GetProperty("unload").GetProperty("pounds").GetDouble();
        Assert.Equal(3 * pounds * 4, Packing(byName.RootElement), 2);
        Assert.Equal(3, group.GetProperty("rates").GetProperty("packingPerPound").GetDouble());
        Assert.Equal(Packing(byName.RootElement), drawing.GetProperty("cost").GetProperty("packing").GetDouble(), 3);

        // The second machine's own setup minutes, once for the group at its hourly rate; the first
        // machine uses the shop's.
        static double Setup(JsonElement root) => root.GetProperty("totals").GetProperty("cost").GetProperty("setup").GetDouble();
        var defaultGroup = Assert.Single(byDefault.RootElement.GetProperty("groups").EnumerateArray()).GetProperty("estimate");
        Assert.Equal(10, defaultGroup.GetProperty("rates").GetProperty("setupMinutes").GetDouble());
        Assert.Equal(10.0 / 60 * 90, Setup(byDefault.RootElement), 2);
        Assert.Equal(30, group.GetProperty("rates").GetProperty("setupMinutes").GetDouble());
        Assert.Equal(30.0 / 60 * 45, Setup(byName.RootElement), 2);

        Assert.StartsWith("Error: no machine is named 'Laser 9'", await tools.EstimateSet(drawings: [steel], machine: "Laser 9"));
        // The stored defaults still name the first machine.
        Assert.Equal(Laser.Id, settings.LoadSavedNestDefaults(out _).MachineId);
    }

    [Fact]
    public async Task EstimateSet_RefusesFeedsAndLeadsOnlyWhenTheGroupsToNestMixUnits()
    {
        // No session material or thickness: a millimeter library drawing with none is refused, so not nested.
        var nest = new Nest("Acme quote");
        nest.Drawings.Add(new Drawing("1001 A01 PT01", Rectangle(10, 10)));
        var session = new NestSession { Nest = nest };
        var metric = new Drawing("1001 A01 PT02", Rectangle(100, 50))
        {
            Library = new DrawingLibraryLink("http://nest-server.test", Guid.NewGuid(), 1, CutType.Laser, 0, "", "",
                Units.Millimeters, "", ""),
        };
        session.Nest.Drawings.Add(metric);
        var tools = new EstimateSetTools(session, Settings(), new ShopRatesLookup(() => Rates));
        var inch = new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 2, Material = "Mild Steel", Grade = "A36", Thickness = 0.25 };

        using var json = JsonDocument.Parse(await tools.EstimateSet(
            drawings: [inch, new SetDrawingInput { Drawing = "1001 A01 PT02" }],
            engine: "Rectangles", feeds: new FeedsInput { Feedrate = 100 }, cuttingParametersPath: Leads()));
        var root = json.RootElement;
        var groups = root.GetProperty("groups").EnumerateArray().ToList();
        Assert.True(groups[0].GetProperty("nested").GetBoolean());
        Assert.False(groups[1].GetProperty("nested").GetBoolean());
        Assert.Equal(JsonValueKind.Null, groups[1].GetProperty("estimate").ValueKind);
        Assert.False(root.GetProperty("isComplete").GetBoolean());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("totals").GetProperty("seconds").ValueKind);
        Assert.Equal(JsonValueKind.Null, root.GetProperty("totals").GetProperty("cost").GetProperty("total").ValueKind);

        // Given a material and thickness, the millimeter drawing is nested beside the inch one.
        var nested = new SetDrawingInput { Drawing = "1001 A01 PT02", Material = "Aluminum", Grade = "5052", Thickness = 3 };
        Assert.StartsWith("Error: the cutting settings file has no units", await tools.EstimateSet(
            drawings: [inch, nested], engine: "Rectangles", cuttingParametersPath: Leads()));
        Assert.StartsWith("Error: feeds are in one unit system", await tools.EstimateSet(
            drawings: [inch, nested], engine: "Rectangles", feeds: new FeedsInput { Feedrate = 100 }));
        Assert.StartsWith("Error: feeds are in one unit system", await tools.EstimateSet(
            drawings: [inch, nested], engine: "Rectangles", feeds: new FeedsInput { PierceSeconds = 1 }));

        // A feeds object that sets nothing is no feeds, and a bad feed is named as estimate_nest names it.
        using var bare = JsonDocument.Parse(await tools.EstimateSet(
            drawings: [inch, nested], engine: "Rectangles", feeds: new FeedsInput()));
        Assert.Equal(2, bare.RootElement.GetProperty("groups").EnumerateArray().Count(g => g.GetProperty("nested").GetBoolean()));
        Assert.Equal("Error: etchFeedrate must be a positive number", await tools.EstimateSet(
            drawings: [inch], engine: "Rectangles", feeds: new FeedsInput { EtchFeedrate = 0 }));
    }

    [Fact]
    public async Task EstimateSet_OnASessionWithNothingLoaded_TakesNoGroupValuesFromItsEmptyNest()
    {
        // The session's nest was never loaded or given a material: it names none and has no
        // thickness, so a drawing without its own is unassigned and refused, as with no nest at all.
        var session = new NestSession();
        Assert.StartsWith("Created drawing", new InputTools(session).CreateDrawing("1001 A01 PT01", "rectangle", 10, 10));
        var tools = new EstimateSetTools(session, Settings(), new ShopRatesLookup(() => Rates));

        using var bare = JsonDocument.Parse(await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 2 }], engine: "Rectangles"));
        var refused = Assert.Single(bare.RootElement.GetProperty("groups").EnumerateArray());
        Assert.False(refused.GetProperty("nested").GetBoolean());
        Assert.NotEqual(JsonValueKind.Null, refused.GetProperty("refusal").ValueKind);
        Assert.True(string.IsNullOrEmpty(refused.GetProperty("material").GetString()));
        Assert.Equal(0, refused.GetProperty("thickness").GetDouble());
        Assert.Equal("in", refused.GetProperty("units").GetString());

        // Given a material and thickness it nests, in inches.
        using var given = JsonDocument.Parse(await tools.EstimateSet(
            drawings: [new SetDrawingInput { Drawing = "1001 A01 PT01", Quantity = 2, Material = "Mild Steel", Grade = "A36", Thickness = 0.25 }],
            engine: "Rectangles", cuttingParametersPath: Leads()));
        var group = Assert.Single(given.RootElement.GetProperty("groups").EnumerateArray());
        Assert.True(group.GetProperty("nested").GetBoolean(), given.RootElement.ToString());
        Assert.Equal("in", group.GetProperty("units").GetString());
        Assert.Empty(session.Nest.Plates);
    }
}
