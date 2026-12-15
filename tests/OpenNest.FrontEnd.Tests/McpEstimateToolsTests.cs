using System.Text.Json;
using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>MCP estimate_nest: a JSON estimate of the session's nest that leaves the session as it was.</summary>
public sealed class McpEstimateToolsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-mcp-estimate-" + Guid.NewGuid());

    public McpEstimateToolsTests() => Directory.CreateDirectory(directory);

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
                Thicknesses = { new ThicknessConfig { Value = 0.25, Process = new ProcessConfig { Feedrate = 80 } } },
            },
        },
    };

    private static Program Square()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, 10);
        program.LineTo(10, 10);
        program.LineTo(10, 0);
        program.LineTo(0, 0);
        return program;
    }

    private static NestSession Session(int required = 4)
    {
        var nest = new Nest("Acme estimate")
        {
            Thickness = 0.25,
            Material = new Material("Mild Steel", "A36"),
            Machine = new NestMachine(Laser.Id, Laser.Name),
        };
        var drawing = new Drawing("1001 A01 PT01", Square());
        drawing.Quantity.Required = required;
        nest.Drawings.Add(drawing);
        var plate = new Plate(60, 60) { Quantity = 2 };
        plate.Parts.Add(new Part(drawing, new Vector(1, 1)));
        plate.Parts.Add(new Part(drawing, new Vector(20, 1)));
        nest.Plates.Add(plate);
        return new NestSession { Nest = nest };
    }

    private string Settings()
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
    public void EstimateNest_PlansACopy_AndReportsPerDrawingAndPlate()
    {
        var session = Session();
        var tools = new EstimateTools(session, new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null));

        using var json = JsonDocument.Parse(tools.EstimateNest(cuttingParametersPath: Settings()));
        var root = json.RootElement;

        Assert.True(root.GetProperty("isComplete").GetBoolean());
        Assert.True(root.GetProperty("isPlanned").GetBoolean());
        Assert.Equal(80, root.GetProperty("cutParameters").GetProperty("feedrate").GetDouble());
        Assert.True(root.GetProperty("cutParameters").GetProperty("acceleration").GetBoolean());
        Assert.Equal(2, root.GetProperty("totals").GetProperty("sheets").GetInt32());
        var drawing = Assert.Single(root.GetProperty("drawings").EnumerateArray());
        Assert.Equal("1001 A01 PT01", drawing.GetProperty("name").GetString());
        Assert.Equal(4, drawing.GetProperty("nested").GetInt32());
        Assert.Equal(1, drawing.GetProperty("perPiece").GetProperty("pierces").GetDouble());
        Assert.Equal(2, drawing.GetProperty("sheetEquivalents").GetDouble(), 6);
        var plate = Assert.Single(root.GetProperty("plates").EnumerateArray());
        Assert.Equal("plannedForEstimate", plate.GetProperty("plan").GetString());
        Assert.True(plate.GetProperty("seconds").GetDouble() > 0);
        Assert.Equal(root.GetProperty("totals").GetProperty("seconds").GetDouble(), plate.GetProperty("seconds").GetDouble(), 3);
        // The time by kind, as Calculate Cut Time splits it: the planned copy has leads.
        var breakdown = root.GetProperty("totals").GetProperty("breakdown");
        Assert.True(breakdown.GetProperty("leads").GetDouble() > 0);
        Assert.Equal(4, breakdown.GetProperty("pierceCount").GetInt32());
        var perSheet = plate.GetProperty("perSheet").GetProperty("breakdown");
        Assert.Equal(2, perSheet.GetProperty("pierceCount").GetInt32());
        Assert.True(perSheet.GetProperty("outsideCut").GetDouble() > 0);

        // The session's plate was only copied.
        var original = session.Nest!.Plates[0];
        Assert.Null(original.CuttingPlan);
        Assert.Null(original.CuttingParameters);
        Assert.All(original.Parts, part => Assert.False(part.HasManualLeadIns));
    }

    [Fact]
    public void EstimateNest_ReportsUnplacedPartsAndAMissingMachine()
    {
        var tools = new EstimateTools(Session(required: 6), new MachineLookup(_ => null));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false, feeds: new FeedsInput { Feedrate = 150, PierceSeconds = 1 }));
        var root = json.RootElement;

        Assert.False(root.GetProperty("isComplete").GetBoolean());
        Assert.False(root.GetProperty("isPlanned").GetBoolean());
        Assert.Equal(2, root.GetProperty("totals").GetProperty("unplaced").GetInt32());
        Assert.Equal(150, root.GetProperty("cutParameters").GetProperty("feedrate").GetDouble());
        Assert.Equal(1, root.GetProperty("cutParameters").GetProperty("pierceSeconds").GetDouble());
        Assert.False(root.GetProperty("cutParameters").GetProperty("acceleration").GetBoolean());
        Assert.Equal("unplanned", root.GetProperty("plates")[0].GetProperty("plan").GetString());
        var warnings = root.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToList();
        Assert.Contains(warnings, w => w.Contains("not on file"));
        Assert.Contains(warnings, w => w.Contains("not placed"));
    }

    [Fact]
    public void AnUnplannedPlate_MakesTheEstimateIncomplete()
    {
        var tools = new EstimateTools(Session(), new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(0, root.GetProperty("totals").GetProperty("unplaced").GetInt32());
        Assert.Equal("unplanned", root.GetProperty("plates")[0].GetProperty("plan").GetString());
        Assert.False(root.GetProperty("isPlanned").GetBoolean());
        Assert.False(root.GetProperty("isComplete").GetBoolean());
    }

    [Fact]
    public void TheMachineLookup_WritesNoMachineIntoAnEmptyFolder()
    {
        var machinesDirectory = Path.Combine(directory, "Machines");
        Directory.CreateDirectory(machinesDirectory);
        var source = new OpenNest.Desktop.MachineSettingsSource(
            new OpenNest.Desktop.SharedSettingsSource(() => new NestStorageSettings(),
                _ => throw new InvalidOperationException("File mode never reaches the server.")),
            new OpenNest.Desktop.MachineUserSettingsFile(Path.Combine(directory, "user-settings.json")),
            machinesDirectory, Path.Combine(directory, "defaults.json"), Path.Combine(directory, "clamps.json"),
            Path.Combine(directory, "grid.json"));
        var tools = new EstimateTools(Session(), MachineLookup.From(source));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));

        Assert.Contains(json.RootElement.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("not on file"));
        Assert.Empty(Directory.GetFileSystemEntries(machinesDirectory));
        Assert.Equal(new[] { machinesDirectory }, Directory.GetFileSystemEntries(directory));
    }

    [Fact]
    public void EstimateNest_PricesWithTheShopRates()
    {
        var session = Session();
        session.Nest!.Plates[0].Cost = 120;
        // Made-up rates.
        var rates = new ShopRates
        {
            Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 90 } },
            MaterialMarkup = 1.5,
            SetupMinutes = 10,
        };
        var tools = new EstimateTools(session, new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null),
            new ShopRatesLookup(() => rates));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(90, root.GetProperty("rates").GetProperty("hourlyRate").GetDouble());
        var plate = root.GetProperty("plates")[0].GetProperty("cost");
        Assert.Equal("plateCost", plate.GetProperty("basis").GetString());
        Assert.Equal(120, plate.GetProperty("sheetCost").GetDouble());
        Assert.False(plate.GetProperty("chargeFullSheet").GetBoolean());
        Assert.Equal(120 * 1.5 * 2, plate.GetProperty("material").GetDouble(), 4);
        Assert.Equal(15, plate.GetProperty("setup").GetDouble(), 4);
        var totals = root.GetProperty("totals").GetProperty("cost");
        Assert.Equal(240, totals.GetProperty("sheets").GetDouble(), 4);
        Assert.Equal(plate.GetProperty("total").GetDouble(), totals.GetProperty("total").GetDouble(), 4);
        var drawing = root.GetProperty("drawings")[0].GetProperty("cost");
        Assert.Equal(totals.GetProperty("total").GetDouble(), drawing.GetProperty("total").GetDouble(), 3);
        Assert.Equal(drawing.GetProperty("total").GetDouble() / 4, drawing.GetProperty("perPiece").GetProperty("total").GetDouble(), 3);
    }

    [Fact]
    public void EstimateNest_PricesHandlingAtTheLaborRate()
    {
        var session = Session();
        session.Nest!.Plates[0].Cost = 120;
        session.Nest.Drawings.First().UnloadOverride = UnloadHandling.Crane;
        // Made-up rates.
        var rates = new ShopRates
        {
            Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 90 } },
            LaborRate = 30,
            Handling = new HandlingSettings { LoadMinutesPerSheet = 4, OnePersonMinutes = 1, CraneMinutes = 6, FlimsyRatio = 500 },
        };
        var tools = new EstimateTools(session, new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null),
            new ShopRatesLookup(() => rates));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        var rateJson = root.GetProperty("rates");
        Assert.Equal(30, rateJson.GetProperty("laborRate").GetDouble());
        Assert.Equal(4, rateJson.GetProperty("loadMinutesPerSheet").GetDouble());
        Assert.Equal(6, rateJson.GetProperty("unloadMinutes").GetProperty("crane").GetDouble());
        Assert.Equal(500, rateJson.GetProperty("unloadLimits").GetProperty("flimsyRatio").GetDouble());
        // Two sheets loaded at 4 min; four parts unloaded by crane at 6 min.
        var totals = root.GetProperty("totals");
        Assert.Equal(8, totals.GetProperty("handling").GetProperty("loadMinutes").GetDouble(), 4);
        Assert.Equal(24, totals.GetProperty("handling").GetProperty("unloadMinutes").GetDouble(), 4);
        Assert.Equal(4, totals.GetProperty("cost").GetProperty("load").GetDouble(), 4);
        Assert.Equal(12, totals.GetProperty("cost").GetProperty("unload").GetDouble(), 4);
        Assert.Equal(16, totals.GetProperty("cost").GetProperty("handling").GetDouble(), 4);
        var plate = root.GetProperty("plates")[0].GetProperty("cost");
        Assert.Equal(16, plate.GetProperty("handling").GetDouble(), 4);
        var drawing = root.GetProperty("drawings")[0];
        Assert.Equal("crane", drawing.GetProperty("unload").GetProperty("handling").GetString());
        Assert.True(drawing.GetProperty("unload").GetProperty("overridden").GetBoolean());
        Assert.Equal(40, drawing.GetProperty("unload").GetProperty("lengthRatio").GetDouble(), 4);
        Assert.Equal(4, drawing.GetProperty("cost").GetProperty("perPiece").GetProperty("handling").GetDouble(), 4);
        Assert.Equal(totals.GetProperty("cost").GetProperty("total").GetDouble(), drawing.GetProperty("cost").GetProperty("total").GetDouble(), 3);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EstimateNest_ReportsTheTableTheIdleWasFiguredFor(bool singleTable)
    {
        var session = Session();
        session.Nest!.Plates[0].Cost = 120;
        var machine = new MachineConfig
        {
            Id = Laser.Id,
            Name = Laser.Name,
            Materials = Laser.Materials,
            TableType = singleTable ? Estimating.MachineTableType.SingleTable : Estimating.MachineTableType.TwoPallet,
        };
        // Made-up rates.
        var rates = new ShopRates
        {
            Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 90 } },
            LaborRate = 30,
            Handling = new HandlingSettings { LoadMinutesPerSheet = 4, OnePersonMinutes = 1 },
        };
        var tools = new EstimateTools(session, new MachineLookup(m => m.Id == machine.Id ? machine : null),
            new ShopRatesLookup(() => rates));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(singleTable ? "singleTable" : "twoPallet", root.GetProperty("tableType").GetString());
        var totals = root.GetProperty("totals");
        var idle = totals.GetProperty("idleMinutes").GetDouble();
        // Two sheets loaded at 4 min and four parts unloaded at 1 min: a single table waits all 12;
        // two pallets wait only while loading the second sheet outlasts the first's cut.
        if (singleTable)
            Assert.Equal(12, idle, 4);
        else
            Assert.InRange(idle, 0, 4);
        Assert.Equal(idle / 60 * 90, totals.GetProperty("cost").GetProperty("idle").GetDouble(), 3);
    }

    [Fact]
    public void EstimateNest_AtALaborRateOfZero_ChargesNoHandlingAndSaysSo()
    {
        var session = Session();
        session.Nest!.Plates[0].Cost = 120;
        // Made-up rates: the operators are paid in the hourly rate.
        var rates = new ShopRates
        {
            Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 90 } },
            LaborRate = 0,
            Handling = new HandlingSettings { LoadMinutesPerSheet = 4, OnePersonMinutes = 1 },
        };
        var tools = new EstimateTools(session, new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null),
            new ShopRatesLookup(() => rates));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(0, root.GetProperty("rates").GetProperty("laborRate").GetDouble());
        var totals = root.GetProperty("totals");
        Assert.Equal(8, totals.GetProperty("handling").GetProperty("loadMinutes").GetDouble(), 4);
        Assert.Equal(0, totals.GetProperty("cost").GetProperty("handling").GetDouble());
        Assert.Equal(JsonValueKind.Number, totals.GetProperty("cost").GetProperty("total").ValueKind);
        Assert.Contains(root.GetProperty("warnings").EnumerateArray(),
            w => w.GetString() == "Labor rate is 0: loading and unloading are not charged separately.");
    }

    [Fact]
    public void EstimateNest_WarnsOfAStoredEfficiencyWithoutApplyingIt()
    {
        var session = Session();
        session.Nest!.Plates[0].Cost = 120;
        // Made-up rates as an older version saved them.
        var rates = ShopRates.Parse("""{ "machines": { "Laser 1": { "hourlyRate": 90, "efficiency": 0.75 } } }""", out _);
        var tools = new EstimateTools(session, new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null),
            new ShopRatesLookup(() => rates));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(90, root.GetProperty("rates").GetProperty("hourlyRate").GetDouble());
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        Assert.Contains(root.GetProperty("warnings").EnumerateArray(), w => w.GetString() ==
            $"Shop rates for 'Laser 1' still hold efficiency {0.75.ToString(culture)}, which estimates no longer apply; "
            + "fold it into the hourly rate (90 / " + 0.75.ToString(culture) + " = 120).");
    }

    [Fact]
    public void EstimateNest_WithNoStoredRates_GivesNullMoneyAndWarns()
    {
        var tools = new EstimateTools(Session(), new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));
        var root = json.RootElement;

        Assert.Equal(JsonValueKind.Null, root.GetProperty("totals").GetProperty("cost").GetProperty("total").ValueKind);
        Assert.Equal("none", root.GetProperty("plates")[0].GetProperty("cost").GetProperty("basis").GetString());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("drawings")[0].GetProperty("cost").GetProperty("perPiece")
            .GetProperty("total").ValueKind);
        var warnings = root.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()!).ToList();
        Assert.Contains(warnings, w => w.Contains("no hourly rate"));
        Assert.Contains(warnings, w => w.Contains("no sheet cost"));
    }

    [Fact]
    public void EstimateNest_WithUnreadableStoredRates_Warns()
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNest.FrontEnd.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var ratesPath = Path.Combine(directory, "shop-rates.json");
        File.WriteAllText(ratesPath, "not json");
        using var shared = new OpenNest.Desktop.SharedSettingsSource(() => new NestStorageSettings(),
            _ => throw new InvalidOperationException("File mode never reaches the server."));
        var source = new OpenNest.Desktop.MachineSettingsSource(shared,
            new OpenNest.Desktop.MachineUserSettingsFile(Path.Combine(directory, "user-settings.json")),
            Path.Combine(directory, "Machines"), shopRatesPath: ratesPath);
        var tools = new EstimateTools(Session(), new MachineLookup(machine => machine.Id == Laser.Id ? Laser : null),
            ShopRatesLookup.From(source));

        using var json = JsonDocument.Parse(tools.EstimateNest(planUnplanned: false));

        Assert.Contains(json.RootElement.GetProperty("warnings").EnumerateArray(),
            w => w.GetString()!.Contains("shop rates could not be read"));
        Assert.Equal("not json", File.ReadAllText(ratesPath));
    }

    [Fact]
    public void EstimateNest_RefusesBadInput()
    {
        var tools = new EstimateTools(Session(), new MachineLookup(_ => null));

        Assert.Equal("Error: plate 3 not found", tools.EstimateNest(plateIndex: 3));
        Assert.Equal("Error: feedrate must be a positive number", tools.EstimateNest(feeds: new FeedsInput { Feedrate = 0 }));
        Assert.Equal("Error: holeFeedrate must be a positive number", tools.EstimateNest(feeds: new FeedsInput { HoleFeedrate = -1 }));
        Assert.Equal("Error: etchFeedrate must be a positive number", tools.EstimateNest(feeds: new FeedsInput { EtchFeedrate = double.NaN }));
        Assert.Equal("Error: rapidFeedrate must be a positive number", tools.EstimateNest(feeds: new FeedsInput { RapidFeedrate = 0 }));
        Assert.Equal("Error: pierceSeconds must be zero or more", tools.EstimateNest(feeds: new FeedsInput { PierceSeconds = -1 }));
        Assert.StartsWith("Error: no plate has parts", new EstimateTools(new NestSession(), new MachineLookup(_ => null)).EstimateNest());
    }
}
