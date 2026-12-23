using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>Which settings plan_cutting uses, and a nest set up, nested and planned with no settings file.</summary>
[Collection("FrontEndRegistry")]
public sealed class McpPlanCuttingSettingsTests : IDisposable
{
    private const string MachineSource = "Cutting settings: machine Fiber 1 · Mild Steel A36 0.25 in";

    private readonly McpMachineFolder folder = new();
    private readonly NestSession session = new();

    public void Dispose() => folder.Dispose();

    private CuttingTools Cutting() => new(session, folder.Settings());

    private SessionNestTools Nests() => new(session, folder.Settings());

    private static string FirstLine(string text) => text.Split('\n')[0].TrimEnd('\r');

    // A nest for Fiber 1's quarter-inch plate with one square on it.
    private Plate PlateWithASquare(MachineConfig? machine = null)
    {
        folder.Save(machine ?? McpMachineFolder.Fiber());
        Nests().NewNest("Mild Steel", "A36", 0.25);
        new InputTools(session).CreateDrawing("square", "rectangle", 10, 10);
        new SetupTools(session).CreatePlate(48, 96);
        var plate = session.Nest.Plates[0];
        plate.Parts.Add(new Part(session.Nest.Drawings.Single(), new Vector(10, 20)));
        return plate;
    }

    [Fact]
    public async Task ANestIsSetUpNestedAndPlannedWithoutASettingsFile()
    {
        folder.Save(McpMachineFolder.Fiber());
        folder.Save(new NestDefaults { Size = new Size(48, 96) });
        var files = folder.Files();

        Assert.Contains("Fiber 1", Nests().ListMachines("mild steel"));
        Assert.Contains("Machine cutting settings", Nests().NewNest("Mild Steel", "A36", 0.25, name: "N26-0001"));
        Assert.Contains("Created drawing", new InputTools(session).CreateDrawing("1001 A01 PT01", "rectangle", 10, 20));
        Assert.Contains("Clamps: clamp-1", new SetupTools(session).CreatePlate());
        Assert.Contains("Whole job complete",
            new NestingTools(session).AutoNestJob(0, McpItems.Of(("1001 A01 PT01", 30)), "Rectangles"));
        var report = Cutting().PlanCutting();
        Assert.Equal(MachineSource, FirstLine(report));
        Assert.Contains("Ready to apply", report);
        Assert.StartsWith("Applied cutting plan", Cutting().ApplyCuttingPlan());

        var nested = session.Nest.Plates.Where(plate => plate.Parts.Count > 0).ToList();
        Assert.True(nested.Count > 1);
        Assert.All(nested, plate =>
        {
            Assert.Equal(3, plate.ClampZones.Count);
            Assert.All(plate.Parts, part => Assert.True(part.HasManualLeadIns));
            Assert.Equal(0.2, Assert.IsType<LineLeadIn>(plate.CuttingParameters.ExternalLeadIn).Length);
            Assert.Equal(("Fiber 1", 0.012), (plate.CuttingParameters.MachineName, plate.CuttingParameters.Kerf));
        });
        Assert.Equal(files, folder.Files());

        // The plan and its settings are the nest's, so a saved copy is planned again from the plates' own.
        var path = Path.Combine(folder.Path, "job.nest");
        Assert.StartsWith("Saved nest", new InputTools(session).SaveNest(path));
        await new InputTools(session).LoadNest(path);
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting()));
    }

    [Fact]
    public void ThePlatesOwnSettingsComeFirst_AndEitherSourceCanBeForced()
    {
        var plate = PlateWithASquare();
        Assert.Contains("do not all carry the same", Cutting().PlanCutting(settings: "plate"));

        plate.CuttingParameters = new CuttingParameters
        {
            ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
            PierceClearance = 0.05,
        };

        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting()));
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting(settings: "plate")));
        Assert.Equal(MachineSource, FirstLine(Cutting().PlanCutting(settings: "machine")));
        Assert.StartsWith("Applied", Cutting().ApplyCuttingPlan());
        Assert.Equal(0.2, Assert.IsType<LineLeadIn>(plate.CuttingParameters.ExternalLeadIn).Length);
    }

    [Fact]
    public void PlatesThatDisagreeFallBackToTheMachine()
    {
        var plate = PlateWithASquare();
        plate.CuttingParameters = new CuttingParameters { PierceClearance = 0.05 };
        new SetupTools(session).CreatePlate(48, 96);
        session.Nest.Plates[1].Parts.Add(new Part(session.Nest.Drawings.Single(), new Vector(10, 20)));

        Assert.Equal(MachineSource, FirstLine(Cutting().PlanCutting()));
        // The planned plate alone still has its own.
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting(0)));
    }

    [Fact]
    public void AFileCannotBeCombinedWithSettings_AndUnknownSettingsAreRefused()
    {
        PlateWithASquare();
        var path = Path.Combine(folder.Path, "cutting.json");
        File.WriteAllText(path, CuttingParametersSerializer.Serialize(new CuttingParameters { PierceClearance = 0.05 }));

        Assert.StartsWith("Error: cuttingParametersPath cannot be combined",
            Cutting().PlanCutting(cuttingParametersPath: path, settings: "machine"));
        Assert.StartsWith("Error: unknown settings", Cutting().PlanCutting(settings: "defaults"));
        Assert.Equal($"Cutting settings: {path}", FirstLine(Cutting().PlanCutting(cuttingParametersPath: path)));
    }

    [Fact]
    public void WithoutAMatchingThicknessItIsRefusedWithTheCause()
    {
        PlateWithASquare();
        // Settings saved on this PC are not the machine's, so they never stand in for them.
        folder.Settings().SaveLastCuttingParameters(new CuttingParameters { PierceClearance = 0.05 });

        void Refused(string cause)
        {
            foreach (var settings in new[] { "auto", "machine" })
            {
                var text = Cutting().PlanCutting(settings: settings);
                Assert.StartsWith("Error: no confirmed cutting settings", text);
                Assert.Contains(cause, text);
                Assert.Contains("update_nest", text);
            }
            Assert.StartsWith("Error: no cutting plan", Cutting().ApplyCuttingPlan());
        }

        Nests().UpdateNest(thickness: 0.5);
        Refused("Fiber 1 has no Mild Steel A36 0.5 in.");
        session.Nest.Thickness = 0;
        Refused("the nest has no material and thickness.");
        session.Nest.Machine = new NestMachine(Guid.NewGuid(), "Old Laser");
        Refused("the nest's machine Old Laser is not on file.");
        session.Nest.Machine = null;
        Refused("the nest has no machine.");
    }

    [Fact]
    public void SettingsTheMachineDoesNotGiveAreNamed()
    {
        var machine = McpMachineFolder.Fiber();
        machine.Materials[0].Thicknesses[0].Cutting = null;
        PlateWithASquare(machine);

        var text = Cutting().PlanCutting();
        Assert.Equal(MachineSource, FirstLine(text));
        Assert.Contains("Note: the machine does not set tabs, pierce, labels and lead-in rounding, taken from the built-in defaults.", text);

        folder.Settings().SaveLastCuttingParameters(new CuttingParameters { PierceClearance = 0.05 });
        Assert.Contains("taken from this PC's last cutting settings.", Cutting().PlanCutting());

        // Edits the desktop kept on this PC for this very job, as when the machine could not be saved.
        var kept = folder.Settings().DefaultCuttingParameters(session.Nest);
        folder.Settings().SaveLastCuttingParameters(kept);
        Assert.Contains("as last edited on this PC for this job", Cutting().PlanCutting());
    }
}
