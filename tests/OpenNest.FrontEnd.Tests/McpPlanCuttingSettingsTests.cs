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

    private Plate Applied(MachineConfig? machine = null)
    {
        var plate = PlateWithASquare(machine);
        Cutting().PlanCutting();
        Assert.StartsWith("Applied", Cutting().ApplyCuttingPlan());
        return plate;
    }

    private static MachineConfig FiberWithHalfInch()
    {
        var machine = McpMachineFolder.Fiber();
        var half = McpMachineFolder.Fiber().Materials[0].Thicknesses[0];
        (half.Value, half.Kerf) = (0.5, 0.02);
        machine.Materials[0].Thicknesses.Add(half);
        return machine;
    }

    [Fact]
    public void SettingsRecordedForAnotherJobAreNotReused()
    {
        var plate = Applied(FiberWithHalfInch());

        var updated = Nests().UpdateNest(thickness: 0.5);
        Assert.Contains("Warning: plate(s) 0 have an applied cutting plan made for the old", updated);

        var text = Cutting().PlanCutting();
        Assert.Equal("Cutting settings: machine Fiber 1 · Mild Steel A36 0.5 in", FirstLine(text));
        Assert.Contains("the plates' own settings were not used: they were recorded for Fiber 1 · Mild Steel A36 0.25", text);
        Assert.StartsWith("Applied", Cutting().ApplyCuttingPlan());
        Assert.Equal((0.5, 0.02), (plate.CuttingParameters.Thickness, plate.CuttingParameters.Kerf));

        // Asked for by name they are still used, with a warning.
        Nests().UpdateNest(thickness: 0.25);
        text = Cutting().PlanCutting(settings: "plate");
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(text));
        Assert.Contains("Warning: they were recorded for Fiber 1 · Mild Steel A36 0.5", text);
    }

    [Fact]
    public void AMachineWithoutTheNewJobRefusesRatherThanReuseTheOldSettings()
    {
        Applied();
        Nests().UpdateNest(thickness: 0.5);

        var text = Cutting().PlanCutting();

        Assert.StartsWith("Error: no confirmed cutting settings", text);
        Assert.Contains("recorded for Fiber 1 · Mild Steel A36 0.25", text);
        Assert.Contains("Fiber 1 has no Mild Steel A36 0.5 in.", text);
        Assert.StartsWith("Error: no cutting plan", Cutting().ApplyCuttingPlan());
    }

    [Fact]
    public void AnotherProcessesKerfIsNotReused()
    {
        var machine = McpMachineFolder.Fiber();
        machine.Type = MachineType.Laser;
        machine.Materials[0].Thicknesses[0].Profiles =
        [
            new CutProfileConfig { AssistGas = "O2", Kerf = 0.012 }, new CutProfileConfig { AssistGas = "N2", Kerf = 0.02 },
        ];
        var plate = Applied(machine);
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting()));

        Assert.Contains("applied cutting plan", Nests().UpdateNest(cutProcess: machine.Materials[0].Thicknesses[0].Profiles[1].Key));
        var text = Cutting().PlanCutting();

        Assert.Equal(MachineSource, FirstLine(text));
        Assert.Contains("kerf 0.012 is not the process's 0.02", text);
        Assert.StartsWith("Applied", Cutting().ApplyCuttingPlan());
        Assert.Equal(0.02, plate.CuttingParameters.Kerf);
    }

    [Fact]
    public void AProcessWithoutAKerfUsesTheMachinesRatherThanTheLastProcesses()
    {
        var machine = McpMachineFolder.Fiber();
        machine.Type = MachineType.Laser;
        machine.Materials[0].Thicknesses[0].Profiles =
        [
            new CutProfileConfig { AssistGas = "O2", Kerf = 0.03 }, new CutProfileConfig { AssistGas = "N2" },
        ];
        var plate = Applied(machine);
        Assert.Equal(0.03, plate.CuttingParameters.Kerf);

        Nests().UpdateNest(cutProcess: machine.Materials[0].Thicknesses[0].Profiles[1].Key);
        var text = Cutting().PlanCutting();

        Assert.Equal(MachineSource, FirstLine(text));
        Assert.Contains("kerf 0.03 is not the machine's 0.012", text);
        Assert.StartsWith("Applied", Cutting().ApplyCuttingPlan());
        Assert.Equal(0.012, plate.CuttingParameters.Kerf);
        // Those now match, so they are the plates' own to use again.
        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting()));
    }

    [Fact]
    public void SettingsWithNoRecordedSourceAreUsedWhenTheMachineHasNone()
    {
        var plate = PlateWithASquare();
        plate.CuttingParameters = new CuttingParameters { PierceClearance = 0.05 };
        Nests().UpdateNest(thickness: 0.5);

        Assert.Equal("Cutting settings: saved with the plates", FirstLine(Cutting().PlanCutting()));
    }

    [Fact]
    public void ANewMaterialOnCreatePlateDropsThePendingPlan()
    {
        PlateWithASquare();
        Assert.Contains("Ready to apply", Cutting().PlanCutting());

        Assert.DoesNotContain("Dropped", new SetupTools(session).CreatePlate(48, 96));
        Assert.Contains("Dropped the pending cutting plan", new SetupTools(session).CreatePlate(48, 96, material: "Aluminum"));
        Assert.StartsWith("Error: no cutting plan", Cutting().ApplyCuttingPlan());
    }

    [Fact]
    public void BuiltInDefaultsAreInTheNestsUnits()
    {
        var machine = McpMachineFolder.Fiber();
        machine.Materials[0].Thicknesses[0].Cutting = null;
        folder.Save(machine);
        Nests().NewNest("Mild Steel", "A36", 6.35, units: "millimeters");

        var metric = folder.Settings().SavedMachineCuttingSettings(session.Nest, out _).Parameters;
        Assert.Equal(0.0625 * 25.4, metric.PierceClearance, 9);
        Assert.Equal(12 * 25.4, metric.LongRapidRaiseDistance, 9);

        // The desktop's defaults for a nest whose machine has nothing on file.
        session.Nest.Machine = null;
        var builtIn = folder.Settings().DefaultCuttingParameters(session.Nest);
        Assert.Equal(0.125 * 25.4, Assert.IsType<LineLeadIn>(builtIn.InternalLeadIn).Length, 9);
        Assert.Equal(0.0625 * 25.4, builtIn.PierceClearance, 9);

        session.Nest.Units = Units.Inches;
        Assert.Equal(CuttingParametersSerializer.Serialize(new CuttingParameters()),
            CuttingParametersSerializer.Serialize(folder.Settings().DefaultCuttingParameters(session.Nest)));
    }
}
