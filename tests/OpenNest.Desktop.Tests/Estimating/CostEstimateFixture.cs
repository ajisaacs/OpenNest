using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Estimating;

/// <summary>A made-up nest, machine and shop rates for the cost estimate's view tests.</summary>
internal static class CostEstimateFixture
{
    public const double SteelDensity = 0.2836; // lb/in^3

    public static readonly CutParameters Feeds = new()
    {
        Feedrate = 100,
        RapidTravelRate = 300,
        PierceTime = TimeSpan.FromSeconds(0.5),
        Units = Units.Inches,
    };

    public static MachineConfig Laser(params string[] sizes) => new()
    {
        Name = "Laser 1",
        Units = UnitSystem.Inches,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Density = SteelDensity,
                Thicknesses = { new ThicknessConfig { Value = 0.25, PlateSizes = sizes.ToList() } },
            },
        },
    };

    public static ShopRates Rates(bool remnantCredit = false) => new()
    {
        Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 100, Efficiency = 0.8 } },
        Materials = { new MaterialPrice { Name = "Mild Steel", PricePerPound = 0.5 } },
        MaterialMarkup = 1.25,
        SetupMinutes = 12,
        RemnantCredit = new RemnantCreditSettings { Enabled = remnantCredit, SalvageRate = 0.5, MinimumDimension = 10 },
    };

    public static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, height);
        program.LineTo(width, height);
        program.LineTo(width, 0);
        program.LineTo(0, 0);
        return program;
    }

    /// <summary>One 60x120 plate (two copies) holding two of "1001 A01 PT01"; three are required.</summary>
    public static Nest Nest(MachineConfig machine)
    {
        var nest = new Nest("N26-0001")
        {
            Thickness = 0.25,
            Material = new Material("Mild Steel", "A36"),
            Units = Units.Inches,
        };
        nest.Machine = new NestMachine(machine.Id, machine.Name);
        nest.PlateDefaults.Size = new Size(60, 120);
        var bracket = new Drawing("1001 A01 PT01", Rectangle(10, 10));
        bracket.Quantity.Required = 5;
        nest.Drawings.Add(bracket);
        var plate = new Plate(60, 120) { Quantity = 2 };
        plate.Parts.Add(new Part(bracket, new Vector(1, 1)));
        plate.Parts.Add(new Part(bracket, new Vector(15, 1)));
        nest.Plates.Add(plate);
        return nest;
    }

    public static Desktop.Estimating.NestEstimate Estimate(Nest nest, MachineConfig machine, ShopRates rates) =>
        Desktop.Estimating.NestEstimator.Estimate(nest, new Desktop.Estimating.NestEstimateOptions
        {
            CutParameters = Feeds,
            PlanUnplanned = false,
            ShopRates = rates,
            Machine = machine,
        });
}
