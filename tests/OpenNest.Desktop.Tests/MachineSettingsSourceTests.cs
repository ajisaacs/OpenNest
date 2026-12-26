using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>
/// The shared machine entry points: the legacy clamps moving onto a machine once, cutting
/// settings saved onto the nest's machine thickness or this PC, and the nest defaults.
/// </summary>
public sealed class MachineSettingsSourceTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "OpenNestDesktopTests", Guid.NewGuid().ToString("N"));
    private readonly FakeSettingsServer server = new();
    private readonly MemoryUserSettings user = new();

    public MachineSettingsSourceTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }

    private string MachinesDirectory => Path.Combine(directory, "Machines");

    private string DefaultsPath => Path.Combine(directory, "defaults.json");

    private string ClampsPath => Path.Combine(directory, "clamps.json");

    private static SharedSettingsSource FileMode() =>
        new(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode never reaches the server."));

    private MachineSettingsSource Machines(SharedSettingsSource? shared = null) =>
        new(shared ?? FileMode(), user, MachinesDirectory, DefaultsPath, ClampsPath, Path.Combine(directory, "grid.json"));

    private MachineConfig SaveLocalMachine(string name)
    {
        var machine = new MachineConfig { Name = name };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        return machine;
    }

    private MachineConfig Reload(MachineConfig machine) => new LocalJsonProvider(MachinesDirectory).GetMachine(machine.Id)!;

    private static ClampSettings Legacy() => new()
    {
        Enabled = true,
        Units = Units.Inches,
        Width = 2,
        Depth = 0.5,
        RemovalMinutes = 4,
        Centers = [12, 24],
    };

    // The built-in machine a PC with no machines is given (Data's Defaults/Generic-Laser.json).
    private static readonly NestMachine BuiltIn = new(Guid.Parse("76974005-5de9-4de6-8ef0-4e4fa1ac6e98"), "Generic Laser");

    [Fact]
    public void FindSavedMachine_WritesNothing_WhereFindMachineSeedsTheBuiltInOne()
    {
        var machines = Machines();

        // No Machines folder, then an empty one: neither is created nor given the built-in machine.
        Assert.Null(machines.FindSavedMachine(BuiltIn));
        Assert.False(Directory.Exists(MachinesDirectory));
        Directory.CreateDirectory(MachinesDirectory);
        Assert.Null(machines.FindSavedMachine(BuiltIn));
        Assert.Empty(Directory.GetFileSystemEntries(MachinesDirectory));

        var saved = SaveLocalMachine("Laser 1");
        Assert.Equal("Laser 1", machines.FindSavedMachine(new NestMachine(saved.Id, saved.Name))?.Name);
        Assert.Null(machines.FindSavedMachine(null!));

        // The desktop's lookup seeds an empty folder: the behavior FindSavedMachine avoids.
        File.Delete(Path.Combine(MachinesDirectory, $"{saved.Id}.json"));
        Assert.NotNull(machines.FindMachine(BuiltIn));
        Assert.Single(Directory.GetFiles(MachinesDirectory, "*.json"));
    }

    [Fact]
    public void LoadSavedMachines_WritesNothing_AndReadsWhatIsSaved()
    {
        var machines = Machines();

        Assert.Empty(machines.LoadSavedMachines());
        Assert.False(Directory.Exists(MachinesDirectory));
        Directory.CreateDirectory(MachinesDirectory);
        Assert.Empty(machines.LoadSavedMachines());
        Assert.Empty(Directory.GetFileSystemEntries(MachinesDirectory));

        SaveLocalMachine("Laser 1");
        Assert.Equal(["Laser 1"], machines.LoadSavedMachines().Select(m => m.Name));
    }

    [Fact]
    public void DefaultCuttingParameters_TakeTheKerfOfTheNestsProcess_AndKeepTheUsersLeads()
    {
        var post = new SharedSettingsSourceTests.JsonPost { Kerfs = { [""] = 0.1, ["80"] = 0.068 } };
        var machine = new MachineConfig
        {
            Name = "Plasma",
            PostProcessor = SharedSettingsSource.PostKey(post),
            Materials = [new MaterialConfig { Name = "Mild Steel", Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.01 }] }],
        };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        var machines = Machines();
        machines.Posts = [post];
        var nest = new Nest("N")
        {
            Machine = new NestMachine(machine.Id, machine.Name),
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Mild Steel"),
        };
        Assert.Equal(0.1, machines.DefaultCuttingParameters(nest).Kerf);

        // Settings last used for this machine and thickness keep the user's leads, not their kerf.
        var edited = machines.DefaultCuttingParameters(nest);
        edited.ExternalLeadIn = new CNC.CuttingStrategy.LineLeadIn { Length = 0.77 };
        user.CuttingParametersJson = OpenNest.IO.CuttingParametersSerializer.Serialize(edited);
        nest.CutProcess = "80";
        var parameters = machines.DefaultCuttingParameters(nest);
        Assert.Equal(0.068, parameters.Kerf);
        Assert.Equal(0.77, Assert.IsType<CNC.CuttingStrategy.LineLeadIn>(parameters.ExternalLeadIn).Length);
        Assert.Equal(0.01, Reload(machine).Materials[0].Thicknesses[0].Kerf);
    }

    [Fact]
    public void AnAmperageWithoutAKerf_TakesTheMachines_NotTheLastAmperages()
    {
        var post = new SharedSettingsSourceTests.JsonPost { Kerfs = { [""] = 0.1, ["80"] = 0.068 } };
        var machine = new MachineConfig
        {
            Name = "Plasma",
            Type = MachineType.Plasma,
            PostProcessor = SharedSettingsSource.PostKey(post),
            Materials = [new MaterialConfig { Name = "Mild Steel", Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.05 }] }],
        };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        var machines = Machines();
        machines.Posts = [post];
        var nest = new Nest("N")
        {
            Machine = new NestMachine(machine.Id, machine.Name),
            Units = Units.Millimeters,
            Thickness = 6.35,
            Material = new Material("Mild Steel"),
            CutProcess = "80",
        };
        var used = machines.DefaultCuttingParameters(nest);
        used.ExternalLeadIn = new LineLeadIn { Length = 0.77 };
        user.CuttingParametersJson = OpenNest.IO.CuttingParametersSerializer.Serialize(used);
        Assert.Equal(0.068 * 25.4, used.Kerf, 9);
        Assert.Null(machines.CuttingSettingsMismatch(used, nest));

        nest.CutProcess = "130";

        Assert.Contains("kerf 1.7272 is not the machine's 1.27", machines.CuttingSettingsMismatch(used, nest));
        var parameters = machines.DefaultCuttingParameters(nest);
        Assert.Equal(0.05 * 25.4, parameters.Kerf, 9);
        Assert.Equal(0.77, Assert.IsType<LineLeadIn>(parameters.ExternalLeadIn).Length);
        Assert.Null(machines.CuttingSettingsMismatch(parameters, nest));
        Assert.Null(machines.CuttingSettingsMismatch(new CuttingParameters { Kerf = 3 }, nest));
    }

    [Fact]
    public void ProcessPostFor_OffersTheProcessesOfTheServersPostSettings()
    {
        var post = new SharedSettingsSourceTests.JsonPost();
        var machine = new MachineConfig { Name = "Plasma", PostProcessor = SharedSettingsSource.PostKey(post) };
        server.Hold(SharedSettingKinds.Machine, machine.Id.ToString("D"), SharedMachineProvider.Serialize(machine));
        server.Hold(SharedSettingKinds.Post, SharedSettingsSource.PostKey(post), "{\"rows\":2}");
        using var shared = server.Source(Path.Combine(directory, "cache.json"));
        var machines = Machines(shared);
        var nest = new Nest("N") { Machine = new NestMachine(machine.Id, machine.Name) };

        var offered = machines.ProcessPostFor(nest, [post]);
        Assert.Equal("{\"rows\":2}", offered!.ProcessChoices("", 0, Units.Inches).Single().Key);

        // Settings that cannot be read offer nothing, and neither does another post (this machine
        // lists no cut profiles) or no machine.
        post.Refuse = true;
        Assert.Null(machines.ProcessPostFor(nest, [post]));
        Assert.Null(machines.ProcessPostFor(nest, [new PostProcessorLoaderTests.MaterialPost()]));
        Assert.Null(machines.ProcessPostFor(new Nest("N"), [post]));
    }

    [Fact]
    public void ProcessPostFor_OffersALasersCutProfiles_ButNotForAPlasmaWithoutAPost()
    {
        var laser = new MachineConfig
        {
            Name = "Laser",
            Materials =
            [
                new MaterialConfig
                {
                    Name = "Mild Steel", Grade = "A36",
                    Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.01, Profiles = [new() { AssistGas = "N2", Kerf = 0.008 }] }],
                },
            ],
        };
        var plasma = laser.Copy("Plasma");
        plasma.Type = MachineType.Plasma;
        new LocalJsonProvider(MachinesDirectory).SaveMachine(laser);
        new LocalJsonProvider(MachinesDirectory).SaveMachine(plasma);
        var machines = Machines();
        Nest NestOn(MachineConfig machine) => new("N")
        {
            Machine = new NestMachine(machine.Id, machine.Name),
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Mild Steel", "A36", 0),
        };

        var offered = machines.ProcessPostFor(NestOn(laser), []);
        Assert.Equal("N2", offered!.ProcessChoices("Mild Steel", 0.25, Units.Inches).Single().Key);
        Assert.Null(machines.ProcessPostFor(NestOn(plasma), []));
        // Cut times and planning read the profile's kerf, with or without installed posts.
        Assert.Equal(0.008, machines.LinkedMachine(laser, NestOn(laser)).Materials[0].Thicknesses[0].Kerf);
        Assert.Equal(0.008, machines.DefaultCuttingParameters(NestOn(laser)).Kerf);
    }

    [Fact]
    public void SwitchingTheProcess_TakesItsOwnLeads_AndNamesPlatesPlannedForAnother()
    {
        var laser = new MachineConfig
        {
            Name = "Laser",
            Materials =
            [
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Thicknesses =
                    [
                        new ThicknessConfig
                        {
                            Value = 0.25, Kerf = 0.01, LeadIn = new LeadConfig { Length = 0.05 },
                            Profiles =
                            [
                                new() { AssistGas = "O2" },
                                new() { AssistGas = "N2", Leads = new LeadSetConfig { LeadIn = new LeadConfig { Length = 0.2 } } },
                            ],
                        },
                    ],
                },
            ],
        };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(laser);
        var machines = Machines();
        var nest = new Nest("N")
        {
            Machine = new NestMachine(laser.Id, laser.Name),
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Mild Steel"),
        };
        var oxygen = machines.DefaultCuttingParameters(nest);
        user.CuttingParametersJson = OpenNest.IO.CuttingParametersSerializer.Serialize(oxygen);
        var plate = nest.CreatePlate();
        plate.CuttingParameters = oxygen;
        plate.Parts.Add(new Part(new Drawing("P", new OpenNest.CNC.Program())) { HasManualLeadIns = true });
        Assert.Equal(0.05, Assert.IsType<LineLeadIn>(oxygen.ExternalLeadIn).Length);
        Assert.Null(machines.ProcessProblem(nest));

        nest.CutProcess = "N2";

        var nitrogen = machines.DefaultCuttingParameters(nest);
        Assert.Equal(0.2, Assert.IsType<LineLeadIn>(nitrogen.ExternalLeadIn).Length);
        Assert.Contains("lead-ins are for O2, not N2", machines.CuttingSettingsMismatch(oxygen, nest));
        Assert.Contains("Plate 1: the lead-ins are not for this process", machines.ProcessProblem(nest));
        Assert.EndsWith("0.25 in · N2", machines.DescribeCuttingSource(nest));

        // A PC with no last-used settings plans with the new process's leads, not the plate's.
        user.CuttingParametersJson = null;
        var replanned = machines.CuttingParametersFor(nest.Plates[0], nest);
        Assert.Equal((0.2, "N2"), (Assert.IsType<LineLeadIn>(replanned.ExternalLeadIn).Length, replanned.CutProcess));
        Assert.Equal(0.05, Assert.IsType<LineLeadIn>(oxygen.ExternalLeadIn).Length);

        // Settings opened before the switch are not stored on the new process, and the user is told.
        string warning = null!;
        Assert.False(machines.SaveCuttingParameters(nest, oxygen, text => warning = text));
        Assert.Contains("were not saved to Laser", warning);
        user.CuttingParametersJson = null;

        // Edits go to the process's own leads, and the other process keeps its.
        ((LineLeadIn)nitrogen.ExternalLeadIn).Length = 0.3;
        Assert.True(machines.SaveCuttingParameters(nest, nitrogen, null));
        Assert.Equal(0.3, Assert.IsType<LineLeadIn>(machines.DefaultCuttingParameters(nest).ExternalLeadIn).Length);
        nest.CutProcess = "";
        Assert.Equal(0.05, Assert.IsType<LineLeadIn>(machines.DefaultCuttingParameters(nest).ExternalLeadIn).Length);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SavingLeads_ProfilesThatSharedThem_RecordsThemForTheNestsProfile_OnlyOnceSaved(bool online)
    {
        var laser = CuttingMachine();
        laser.Materials[0].Thicknesses[0].Profiles = [new() { AssistGas = "O2" }, new() { AssistGas = "N2" }];
        server.Hold(SharedSettingKinds.Machine, laser.Id.ToString("D"), SharedMachineProvider.Serialize(laser));
        var shared = server.Source(Path.Combine(directory, "shared.json"));
        shared.Current(refresh: true);
        server.Online = online;
        var machines = Machines(shared);
        var nest = NestFor(laser, 0.25);
        nest.CutProcess = "N2";
        var parameters = machines.DefaultCuttingParameters(nest);
        parameters.ExternalLeadIn = new LineLeadIn { Length = 0.3 };
        Assert.Null(parameters.CutProcess);

        Assert.Equal(online, machines.SaveCuttingParameters(nest, parameters, _ => { }));

        // Either way a plate planned with them now, and the next one, fit what the machine has on file.
        Assert.Equal(online ? "N2" : null, parameters.CutProcess);
        Assert.Null(machines.CuttingSettingsMismatch(parameters, nest));
        Assert.Equal(0.3, Assert.IsType<LineLeadIn>(machines.DefaultCuttingParameters(nest).ExternalLeadIn).Length);
        nest.CutProcess = "O2";
        Assert.Equal(!online, machines.CuttingSettingsMismatch(parameters, nest) == null);
    }

    [Fact]
    public void ALaserWithoutProfiles_IsNotLinked_AndKeepsTheUsersKerf()
    {
        var laser = new MachineConfig
        {
            Name = "Laser",
            Materials = [new MaterialConfig { Name = "Mild Steel", Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.01 }] }],
        };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(laser);
        var machines = Machines();
        var nest = new Nest("N")
        {
            Machine = new NestMachine(laser.Id, laser.Name),
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Mild Steel"),
        };
        var edited = machines.DefaultCuttingParameters(nest);
        edited.Kerf = 0.033;
        user.CuttingParametersJson = OpenNest.IO.CuttingParametersSerializer.Serialize(edited);

        Assert.Equal(0.033, machines.DefaultCuttingParameters(nest).Kerf);
        Assert.Null(machines.CuttingSettingsMismatch(edited, nest));
        Assert.Same(laser, machines.LinkedMachine(laser, nest));
        Assert.Null(machines.ProcessPostFor(nest, []));
    }

    [Fact]
    public void AThicknessWithoutProfiles_KeepsTheUsersKerf_AlthoughAnotherHasSome()
    {
        var laser = new MachineConfig
        {
            Name = "Laser",
            Materials =
            [
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Thicknesses =
                    [
                        new ThicknessConfig { Value = 0.25, Kerf = 0.01 },
                        new ThicknessConfig { Value = 0.5, Kerf = 0.02, Profiles = [new() { AssistGas = "O2", Kerf = 0.03 }] },
                    ],
                },
            ],
        };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(laser);
        var machines = Machines();
        var nest = new Nest("N")
        {
            Machine = new NestMachine(laser.Id, laser.Name),
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Mild Steel"),
        };
        var edited = machines.DefaultCuttingParameters(nest);
        edited.Kerf = 0.033;
        user.CuttingParametersJson = OpenNest.IO.CuttingParametersSerializer.Serialize(edited);

        Assert.Equal(0.033, machines.DefaultCuttingParameters(nest).Kerf);
        Assert.Null(machines.CuttingSettingsMismatch(edited, nest));
    }

    [Fact]
    public void LegacyClamps_GoOntoTheOnlyMachineOnce()
    {
        var only = SaveLocalMachine("Only");
        Legacy().Save(ClampsPath);
        var machines = Machines();

        Assert.Null(machines.MigrateLegacyClamps(_ => throw new InvalidOperationException("Nothing to ask.")));

        Assert.Equal([12.0, 24.0], Reload(only).Clamps!.Centers);
        // Once a machine has clamps the legacy file is never read again.
        File.Delete(ClampsPath);
        new ClampSettings { Enabled = true, Units = Units.Inches, Width = 1, Depth = 1, Centers = [99] }.Save(ClampsPath);
        Assert.Null(machines.MigrateLegacyClamps(null!));
        Assert.Equal([12.0, 24.0], Reload(only).Clamps!.Centers);
    }

    [Fact]
    public void LegacyClamps_GoOntoTheNestDefaultsMachine()
    {
        var a = SaveLocalMachine("A");
        var b = SaveLocalMachine("B");
        new NestDefaults { MachineId = b.Id }.Save(DefaultsPath);
        Legacy().Save(ClampsPath);

        Assert.Null(Machines().MigrateLegacyClamps(_ => throw new InvalidOperationException("Nothing to ask.")));

        Assert.Null(Reload(a).Clamps);
        Assert.NotNull(Reload(b).Clamps);
    }

    [Fact]
    public void LegacyClamps_WithSeveralMachinesAndNoDefault_AskOncePerSession()
    {
        var a = SaveLocalMachine("A");
        var b = SaveLocalMachine("B");
        Legacy().Save(ClampsPath);
        var machines = Machines();
        var asked = new List<IReadOnlyList<string>>();

        machines.MigrateLegacyClamps(choices => { asked.Add(choices.Select(m => m.Name).ToList()); return null; });
        machines.MigrateLegacyClamps(choices => { asked.Add(choices.Select(m => m.Name).ToList()); return choices[1]; });

        Assert.Equal([["A", "B"]], asked);
        Assert.Null(Reload(a).Clamps);
        Assert.Null(Reload(b).Clamps);

        // The next session asks again, and the machine picked gets the clamps.
        Assert.Null(Machines().MigrateLegacyClamps(choices => choices[1]));
        Assert.Null(Reload(a).Clamps);
        Assert.NotNull(Reload(b).Clamps);
    }

    [Fact]
    public void LegacyClamps_ComeFromTheServersCopyInDatabaseMode()
    {
        var only = new MachineConfig { Name = "Shared Laser" };
        server.Hold(SharedSettingKinds.Machine, only.Id.ToString("D"), SharedMachineProvider.Serialize(only));
        server.Hold(SharedSettingKinds.Clamps, SharedSettingKinds.DefaultKey, Legacy().ToJson());
        var machines = Machines(server.Source(Path.Combine(directory, "shared.json")));

        Assert.Null(machines.MigrateLegacyClamps(null!));

        var stored = server.Records.Single(r => r.Kind == SharedSettingKinds.Machine);
        Assert.Equal(2, stored.Revision);
        Assert.NotNull(machines.LoadMachines().Single().Clamps);
    }

    [Fact]
    public void LegacyClamps_ThatCannotBeSavedAreReported()
    {
        var only = new MachineConfig { Name = "Shared Laser" };
        server.Hold(SharedSettingKinds.Machine, only.Id.ToString("D"), SharedMachineProvider.Serialize(only));
        Legacy().Save(ClampsPath);
        var shared = server.Source(Path.Combine(directory, "shared.json"));
        var machines = Machines(shared);
        shared.Current(refresh: true);
        server.Online = false;

        var warning = machines.MigrateLegacyClamps(null!);

        Assert.Contains("could not be copied to a machine", warning);
        Assert.Equal(1, server.Records.Single().Revision);
    }

    private static MachineConfig CuttingMachine() => new()
    {
        Name = "Fiber 1",
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Thicknesses = { new ThicknessConfig { Value = 0.25, LeadIn = new LeadConfig { Type = "Line", Length = 0.1, Angle = 60 } } },
            },
        },
    };

    private static Nest NestFor(MachineConfig machine, double thickness) => new()
    {
        Thickness = thickness,
        Material = new Material("Mild Steel", "A36", 0.2836),
        Machine = new NestMachine(machine.Id, machine.Name),
    };

    private static CuttingParameters Edited() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.2, ApproachAngle = 45 },
        SupportTabs = true,
        TabBySize = true,
        TabSizeMaxWidth = 2,
        TabConfig = new NormalTab { Size = 0.03 },
    };

    [Fact]
    public void CuttingSettings_SaveOntoTheMachinesThicknessAndDropThisPcsCopyForThatJob()
    {
        var machine = CuttingMachine();
        var provider = new LocalJsonProvider(MachinesDirectory);
        provider.SaveMachine(machine);
        var machines = Machines();
        var nest = NestFor(machine, 0.25);
        var stale = new CuttingParameters();
        MachineCuttingDefaults.ApplyTo(stale, machine, nest);
        machines.SaveLastCuttingParameters(stale);
        var warnings = new List<string>();

        Assert.True(machines.SaveCuttingParameters(nest, Edited(), warnings.Add));

        Assert.Empty(warnings);
        var thickness = Reload(machine).Materials[0].Thicknesses[0];
        Assert.Equal(0.2, thickness.LeadIn.Length);
        Assert.True(thickness.Cutting!.TabBySize);
        Assert.Equal(2, thickness.Cutting.TabSizeMaxWidth);
        Assert.False(MachineCuttingDefaults.IsRecordedFor(machines.LastCuttingParameters(), machine, nest));
        Assert.True(machines.HasMachineThickness(nest));
        Assert.Equal("Saved for Fiber 1 · Mild Steel A36 0.25 in", machines.DescribeCuttingSource(nest));
        // The machine's thickness is what the next plate starts from.
        Assert.Equal(0.2, ((LineLeadIn)machines.DefaultCuttingParameters(nest).ExternalLeadIn).Length);
    }

    [Fact]
    public void CuttingSettings_SaveOnThisPcWhenTheMachineHasNoSuchThickness()
    {
        var machine = CuttingMachine();
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        var machines = Machines();
        var nest = NestFor(machine, 0.5);

        Assert.False(machines.SaveCuttingParameters(nest, Edited(), _ => Assert.Fail("No warning expected.")));

        Assert.Null(Reload(machine).Materials[0].Thicknesses[0].Cutting);
        Assert.True(machines.LastCuttingParameters().TabBySize);
        Assert.Null(machines.LastCuttingParameters().MachineName);
        Assert.Equal("This PC's settings: Fiber 1 has no Mild Steel A36 0.5 in.", machines.DescribeCuttingSource(nest));
    }

    [Fact]
    public void CuttingSettings_SaveOnThisPcWhenTheNestHasNoMachine()
    {
        var machines = Machines();
        var nest = new Nest { Thickness = 0.25, Material = new Material("Mild Steel", "A36", 0.2836) };

        Assert.False(machines.SaveCuttingParameters(nest, Edited(), _ => Assert.Fail("No warning expected.")));

        Assert.True(machines.LastCuttingParameters().TabBySize);
        Assert.Equal("This PC's settings: the nest has no machine.", machines.DescribeCuttingSource(nest));
    }

    [Fact]
    public void CuttingSettings_KeptOnThisPcForThatJobWhenTheServerIsOffline()
    {
        var machine = CuttingMachine();
        server.Hold(SharedSettingKinds.Machine, machine.Id.ToString("D"), SharedMachineProvider.Serialize(machine));
        var shared = server.Source(Path.Combine(directory, "shared.json"));
        var machines = Machines(shared);
        var nest = NestFor(machine, 0.25);
        shared.Current(refresh: true);
        server.Online = false;
        var warnings = new List<string>();

        Assert.False(machines.SaveCuttingParameters(nest, Edited(), warnings.Add));

        Assert.Contains("could not be saved to Fiber 1", Assert.Single(warnings));
        Assert.Equal(1, server.Records.Single().Revision);
        var last = machines.LastCuttingParameters();
        Assert.True(MachineCuttingDefaults.IsRecordedFor(last, machine, nest));
        Assert.True(last.TabBySize);
        // Recorded for the job, so the machine's settings do not replace the edit here.
        Assert.Equal(0.2, ((LineLeadIn)machines.DefaultCuttingParameters(nest).ExternalLeadIn).Length);
    }

    [Fact]
    public void CuttingParametersFor_UsesThePlatesOwnOnlyWhenNoneAreSaved()
    {
        var machines = Machines();
        var plate = new Plate { CuttingParameters = new CuttingParameters { TabBySize = true } };
        var nest = new Nest();

        Assert.Same(plate.CuttingParameters, machines.CuttingParametersFor(plate, nest));

        machines.SaveLastCuttingParameters(new CuttingParameters());
        Assert.NotSame(plate.CuttingParameters, machines.CuttingParametersFor(plate, nest));
    }

    [Fact]
    public void NestDefaults_FallBackToTheDefaultUnitAndAnUnreadableFileWarnsOnce()
    {
        user.DefaultUnit = Units.Millimeters;
        var machines = Machines();

        Assert.Equal(Units.Millimeters, machines.LoadNestDefaults(out var none).Units);
        Assert.Null(none);

        File.WriteAllText(DefaultsPath, "{ not json");
        machines.LoadNestDefaults(out var first);
        machines.LoadNestDefaults(out var second);

        Assert.Contains(DefaultsPath, first);
        Assert.Null(second);
    }

    [Fact]
    public void DefaultMachine_IsTheDefaultsMachineElseTheFirstByName()
    {
        var b = new MachineConfig { Name = "b" };
        var a = new MachineConfig { Name = "A" };

        Assert.Same(a, MachineSettingsSource.DefaultMachine(new NestDefaults(), [b, a]));
        Assert.Same(b, MachineSettingsSource.DefaultMachine(new NestDefaults { MachineId = b.Id }, [b, a]));
        Assert.Null(MachineSettingsSource.DefaultMachine(null!, []));
    }

    [Fact]
    public void LocalMachines_StartWithTheBuiltInMachine()
    {
        var loaded = Machines().LoadMachines();

        Assert.NotEmpty(loaded);
        Assert.True(Directory.GetFiles(MachinesDirectory, "*.json").Length > 0);
    }

    [Fact]
    public void UserSettingsFile_KeepsBothSettingsUnderTheWinFormsNames()
    {
        var path = Path.Combine(directory, "user-settings.json");
        UserSettingsFile.Write(path, new Dictionary<string, string> { ["DefaultUnit"] = "Millimeters", ["Other"] = "kept" });
        var settings = new MachineUserSettingsFile(path);

        Assert.Equal(Units.Millimeters, settings.DefaultUnit);
        Assert.Equal("", settings.CuttingParametersJson);

        settings.CuttingParametersJson = "{\"a\":1}";

        var values = UserSettingsFile.Read(path);
        Assert.Equal("{\"a\":1}", values["CuttingParametersJson"]);
        Assert.Equal("kept", values["Other"]);
        Assert.Equal("{\"a\":1}", settings.CuttingParametersJson);

        UserSettingsFile.Write(path, new Dictionary<string, string> { ["DefaultUnit"] = "Furlongs" });
        Assert.Equal(Units.Inches, settings.DefaultUnit);
        UserSettingsFile.Write(path, new Dictionary<string, string> { ["DefaultUnit"] = "7" });
        Assert.Equal(Units.Inches, settings.DefaultUnit);
    }

    [Fact]
    public void CutOffDefaults_ComeFromTheNestsMachineThickness()
    {
        var machine = CuttingMachine();
        machine.Materials[0].Thicknesses[0].CutOff = new CutOffConfig { PartClearance = 0.75 };
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        var settings = new CutOffSettings { PartClearance = 0.1 };

        Machines().ApplyCutOffDefaults(settings, NestFor(machine, 0.25));

        Assert.Equal(0.75, settings.PartClearance);
    }

    [Fact]
    public void ApplyMachine_AssignsItAndGivesTheViewsAndTheUntouchedSheetItsDefaults()
    {
        var machine = CuttingMachine();
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.CutOff = new CutOffConfig { PartClearance = 0.75 };
        thickness.PartSpacing = 0.3;
        new LocalJsonProvider(MachinesDirectory).SaveMachine(machine);
        var nest = NestFor(machine, 0.25);
        nest.Machine = null;
        var used = nest.CreatePlate();
        used.PartSpacing = 0.1;
        used.Parts.Add(new Part(new Drawing("square", new CNC.Program())));
        using var plates = new PlateManager(nest);
        plates.EnsureSentinel();
        var sentinel = nest.Plates[^1];
        var views = new[] { new CutOffSettings { PartClearance = 0.1 }, new CutOffSettings { PartClearance = 0.2 } };

        Machines().ApplyMachine(nest, machine, plates, views);

        Assert.Equal(machine.Id, nest.Machine!.Id);
        Assert.Equal("Fiber 1", nest.Machine.Name);
        Assert.All(views, settings => Assert.Equal(0.75, settings.PartClearance));
        Assert.Equal(0.3, nest.PlateDefaults.PartSpacing);
        Assert.Equal(0.3, sentinel.PartSpacing);
        // A sheet in use keeps its own spacing.
        Assert.Equal(0.1, used.PartSpacing);
    }
}
