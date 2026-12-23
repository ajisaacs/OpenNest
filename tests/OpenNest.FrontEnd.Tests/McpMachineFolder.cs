using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.FrontEnd.Tests;

/// <summary>
/// File-mode machine settings in a temporary folder of their own, never this user's, with made-up
/// machines to save in it.
/// </summary>
internal sealed class McpMachineFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opennest-mcp-machines-" + Guid.NewGuid());

    public McpMachineFolder() => Directory.CreateDirectory(Path);

    public void Dispose() => Directory.Delete(Path, true);

    public string UserSettingsPath => File("user-settings.json");

    /// <summary>Every file in the folder with its text, to check that a call wrote nothing.</summary>
    public Dictionary<string, string> Files() =>
        Directory.GetFiles(Path, "*", SearchOption.AllDirectories).ToDictionary(file => file, System.IO.File.ReadAllText);

    public MachineSettingsSource Settings() =>
        new(new SharedSettingsSource(() => new NestStorageSettings(),
                _ => throw new InvalidOperationException("File mode never reaches the server.")),
            new MachineUserSettingsFile(UserSettingsPath), File("Machines"), File("defaults.json"),
            File("clamps.json"), File("grid.json"), File("shop-rates.json"));

    public MachineConfig Save(MachineConfig machine)
    {
        new LocalJsonProvider(File("Machines")).SaveMachine(machine);
        return machine;
    }

    public void Save(NestDefaults defaults) => defaults.Save(File("defaults.json"));

    private string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>An inch machine with 0.25 in Mild Steel A36: 0.375 spacing, leads, a clamp rail and a support grid.</summary>
    public static MachineConfig Fiber(string name = "Fiber 1") => new()
    {
        Name = name,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Thicknesses =
                {
                    new ThicknessConfig
                    {
                        Value = 0.25,
                        Name = "1/4 plate",
                        Kerf = 0.012,
                        LeadIn = new LeadConfig { Type = "Line", Length = 0.2, Angle = 90 },
                        LeadOut = new LeadConfig { Type = "None" },
                        PartSpacing = 0.375,
                        EdgeSpacing = new EdgeSpacingConfig { Left = 0.5, Bottom = 0.5, Right = 0.5, Top = 0.5 },
                        PlateSizes = { "48x96", "60x120" },
                        Cutting = MachineCuttingDefaults.ToCuttingConfig(new CuttingParameters { PierceClearance = 0.05 }),
                    },
                },
            },
        },
        Clamps = MachineClamps.FromSettings(new ClampSettings { Enabled = true, Width = 6, Depth = 4, Centers = [12, 48, 84] },
            UnitSystem.Inches),
        SupportGrid = new SupportGridSettings { Enabled = true },
    };

    /// <summary>A machine with 10 ga stainless only, no clamps and no grid.</summary>
    public static MachineConfig Plasma() => new()
    {
        Name = "Plasma 2",
        Materials =
        {
            new MaterialConfig
            {
                Name = "Stainless Steel",
                Grade = "304",
                Thicknesses = { new ThicknessConfig { Value = 0.135, Name = "10 ga", PartSpacing = 0.6 } },
            },
        },
        SupportGrid = new SupportGridSettings { Enabled = false },
    };
}
