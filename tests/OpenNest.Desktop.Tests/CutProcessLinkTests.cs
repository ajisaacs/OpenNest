using OpenNest.CommonLines;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.Desktop.Tests;

/// <summary>The nest's process (amperage) supplies the kerf, feeds and pierce time everywhere they are read.</summary>
public class CutProcessLinkTests
{
    private sealed class Amperages(params int[] amps) : IPostProcessChoices
    {
        public IReadOnlyList<PostProcessChoice> ProcessChoices(string material, double thickness, Units units) =>
            material == "Mild Steel" ? amps.Select(a => new PostProcessChoice($"{a}/1", $"{a} A")).ToList() : [];

        public PostProcessRates? ProcessRates(string material, double thickness, Units units, string key)
        {
            var amperage = key.Length == 0 ? amps[0] : amps.FirstOrDefault(a => $"{a}/1" == key);
            return amperage == 0 || material != "Mild Steel" ? null
                : new(amperage / 1000.0, amperage == 50 ? null : amperage, amperage == 50 ? null : amperage / 2.0, 0.4);
        }
    }

    private static MachineConfig Plasma(string? post = "Post") => new()
    {
        Name = "Plasma",
        Type = MachineType.Plasma,
        PostProcessor = post,
        Materials =
        [
            new MaterialConfig
            {
                Name = "Mild Steel", Grade = "A36",
                Thicknesses = [Thickness(0.25), Thickness(0.5)],
            },
        ],
    };

    private static ThicknessConfig Thickness(double value) => new()
    {
        Value = value,
        Kerf = 0.01,
        LeadIn = new LeadConfig { Length = 0.3 },
        Process = new ProcessConfig { Feedrate = 11, HoleFeedrate = 12, EtchFeedrate = 13, PierceSeconds = 1 },
    };

    private static Nest NestOn(MachineConfig machine, string process = "", string material = "Mild Steel") => new("N")
    {
        Machine = new NestMachine(machine.Id, machine.Name),
        Units = Units.Inches,
        Thickness = 0.5,
        Material = new Material(material, "A36", 0),
        CutProcess = process,
    };

    [Fact]
    public void Link_GivesTheNestsThicknessItsProcess_AndTheOthersTheDefault()
    {
        var machine = Plasma();

        var linked = MachineProcessRates.Link(machine, NestOn(machine, "130/1"), new Amperages(260, 130));

        var (quarter, half) = (linked.Materials[0].Thicknesses[0], linked.Materials[0].Thicknesses[1]);
        Assert.Equal((0.130, 130d, 65d, 0.4), (half.Kerf, half.Process!.Feedrate, half.Process.HoleFeedrate, half.Process.PierceSeconds));
        Assert.Equal((0.260, 260d), (quarter.Kerf, quarter.Process!.Feedrate));
        // The machine keeps what the process has no value for, and is itself unchanged.
        Assert.Equal((13d, 0.3, machine.Id), (half.Process.EtchFeedrate, half.LeadIn.Length, linked.Id));
        Assert.Equal((0.01, 11d), (machine.Materials[0].Thicknesses[1].Kerf, machine.Materials[0].Thicknesses[1].Process!.Feedrate));
    }

    [Fact]
    public void Link_KeepsTheMachinesValues_WhereTheProcessHasNone()
    {
        var machine = Plasma();

        var toControl = MachineProcessRates.Link(machine, NestOn(machine), new Amperages(50)).Materials[0].Thicknesses[1];
        Assert.Equal((0.05, 11d, 12d), (toControl.Kerf, toControl.Process!.Feedrate, toControl.Process.HoleFeedrate));
        var missing = MachineProcessRates.Link(machine, NestOn(machine, "999/1"), new Amperages(130)).Materials[0].Thicknesses[1];
        Assert.Equal(0.01, missing.Kerf);
        Assert.Same(machine, MachineProcessRates.Link(machine, NestOn(machine), null));
    }

    [Fact]
    public void Link_ChangesCutTimesWithTheProcess()
    {
        var machine = Plasma();
        var post = new Amperages(260, 130);

        double? Feed(string process)
        {
            var nest = NestOn(machine, process);
            return CutTimeProcess.For(MachineProcessRates.Link(machine, nest, post), nest).Feedrate;
        }

        Assert.Equal((260d, 130d), (Feed(""), Feed("130/1")));
    }

    [Fact]
    public void Status_ListsTheAmperages_AndHidesThemForALaser()
    {
        var machine = Plasma();

        var status = CutProcessStatus.For(NestOn(machine), machine, new Amperages(260, 130));
        Assert.Equal(("260 A", false), (status.Text, status.NeedsAttention));
        Assert.Equal([("260 A", "260/1", true), ("130 A", "130/1", false)], status.Items.Select(i => (i.Text, i.Key, i.Checked)));
        Assert.Equal("130 A", CutProcessStatus.For(NestOn(machine, "130/1"), machine, new Amperages(260, 130)).Text);

        // One amperage is shown with nothing to pick.
        var only = CutProcessStatus.For(NestOn(machine), machine, new Amperages(130));
        Assert.Equal(("130 A", 0), (only.Text, only.Items.Count));

        // A laser, whose post has no processes, never shows it, even with a choice kept from a plasma.
        var laser = new MachineConfig { Type = MachineType.Laser, PostProcessor = "Laser" };
        Assert.False(CutProcessStatus.For(NestOn(laser, "130/1"), laser, null).IsShown);
        Assert.False(CutProcessStatus.For(NestOn(machine, material: "Brass"), machine, new Amperages(130)).IsShown);
        Assert.False(CutProcessStatus.For(null, null, null).IsShown);
    }

    private static MachineConfig Laser()
    {
        var machine = Plasma();
        machine.Type = MachineType.Laser;
        machine.Materials[0].Thicknesses[1].Profiles =
        [
            new CutProfileConfig { AssistGas = "O2", Lens = "7.5", Kerf = 0.012, Feedrate = 90 },
            new CutProfileConfig { AssistGas = "N2", Lens = "5", Kerf = 0.008, PierceSeconds = 0.2 },
        ];
        machine.Materials.Add(new MaterialConfig
        {
            Name = "Mild Steel",
            Grade = "1018",
            Thicknesses = [Thickness(0.5)],
        });
        machine.Materials[1].Thicknesses[0].Profiles = [new CutProfileConfig { AssistGas = "Air", Kerf = 0.02 }];
        return machine;
    }

    [Fact]
    public void Link_GivesEachGradesThicknessItsOwnCutProfile()
    {
        var machine = Laser();
        var nest = NestOn(machine, "N2, 5 lens");

        var linked = MachineProcessRates.Link(machine, nest, new MachineCutProfiles(machine, "A36"));

        var half = linked.Materials[0].Thicknesses[1];
        Assert.Equal((0.008, 11d, 0.2), (half.Kerf, half.Process!.Feedrate, half.Process.PierceSeconds));
        // The other grade's thickness takes its own default profile, not this grade's.
        Assert.Equal(0.02, linked.Materials[1].Thicknesses[0].Kerf);
        Assert.Equal((0.01, 11d), (linked.Materials[0].Thicknesses[0].Kerf, linked.Materials[0].Thicknesses[0].Process!.Feedrate));
    }

    [Fact]
    public void Link_ACompleteProfilesBlankRate_IsNotTheThicknesss()
    {
        var machine = Laser();
        var half = machine.Materials[0].Thicknesses[1];
        MachineCutProfiles.Complete(half);
        (half.Profiles![1].HoleFeedrate, half.Profiles[1].EtchFeedrate) = (null, 300);

        var linked = MachineProcessRates.Link(machine, NestOn(machine, "N2, 5 lens"), new MachineCutProfiles(machine, "A36"));

        var process = linked.Materials[0].Thicknesses[1].Process!;
        Assert.Equal((11d, null, 300d), (process.Feedrate, process.HoleFeedrate, process.EtchFeedrate));
    }

    [Fact]
    public void Status_ListsALasersCutProfiles()
    {
        var machine = Laser();

        var status = CutProcessStatus.For(NestOn(machine), machine, new MachineCutProfiles(machine, "A36"));

        Assert.Equal(("O2, 7.5 lens", false), (status.Text, status.NeedsAttention));
        Assert.Equal(["O2, 7.5 lens", "N2, 5 lens"], status.Items.Select(item => item.Key));
        // A choice the machine does not have (kept from a plasma) is shown as a warning to pick another.
        var kept = CutProcessStatus.For(NestOn(machine, "130/1"), machine, new MachineCutProfiles(machine, "A36"));
        Assert.Equal(("130/1", true), (kept.Text, kept.NeedsAttention));
        Assert.True(status.IsCutProfile && kept.IsCutProfile);
        Assert.False(CutProcessStatus.For(NestOn(machine), machine, new Amperages(130)).IsCutProfile);
    }

    [Fact]
    public void Status_WarnsOfAPlasmaWithoutAPost_AndOfAProcessThePostLacks()
    {
        var machine = Plasma(post: null);
        var noPost = CutProcessStatus.For(NestOn(machine), machine, null);
        Assert.Equal(("No post", true), (noPost.Text, noPost.NeedsAttention));
        Assert.Contains("Tools > Machine Configuration", noPost.ToolTip);

        var missing = CutProcessStatus.For(NestOn(machine, "999/1"), machine, new Amperages(130));
        Assert.Equal(("999/1", true, 1), (missing.Text, missing.NeedsAttention, missing.Items.Count));
        Assert.DoesNotContain(missing.Items, item => item.Checked);
    }

    [Fact]
    public void Apply_IsOneUndoableStep_AndNothingWhenUnchanged()
    {
        var machine = Plasma();
        var nest = NestOn(machine);
        var steps = new List<string>();
        ChangeScope Begin(string label) => ChangeScope.Root(label, null, scope => steps.Add($"{scope.Label} {scope.IsChanged}"));

        Assert.True(CutProcessSwitch.Apply(nest, "130/1", Begin));
        Assert.False(CutProcessSwitch.Apply(nest, "130/1", Begin));

        Assert.Equal("130/1", nest.CutProcess);
        Assert.Equal(["Process True"], steps);
    }

    [Fact]
    public void Problem_NamesCommonLinesAndSpacingTheKerfNoLongerFits()
    {
        var nest = NestOn(Plasma());
        var plate = new Plate(60, 120) { PartSpacing = 0.1 };
        nest.Plates.Add(plate);
        plate.Parts.Add(new Part(Square()));
        plate.Parts.Add(new Part(Square(), new Vector(1.083, 0)));

        Assert.Null(CutProcessSwitch.Problem(nest, new(0.09, null, null, null)));
        Assert.Null(CutProcessSwitch.Problem(nest, null));
        Assert.Contains("Plate 1: the part spacing", CutProcessSwitch.Problem(nest, new(0.11, null, null, null)));

        plate.PartSpacing = 0.5;
        plate.CommonLines.Add(new CommonLineGroup(plate.Parts.ToList(), 0.083));
        Assert.Null(CutProcessSwitch.Problem(nest, new(0.083, null, null, null)));
        Assert.Contains("Plate 1: the common lines", CutProcessSwitch.Problem(nest, new(0.11, null, null, null)));
    }

    private static Drawing Square()
    {
        var program = new CNC.Program(CNC.Mode.Absolute);
        program.Codes.Add(new CNC.RapidMove(new Vector(0, 0)));
        foreach (var corner in new[] { new Vector(1, 0), new Vector(1, 1), new Vector(0, 1), new Vector(0, 0) })
            program.Codes.Add(new CNC.LinearMove(corner));
        return new Drawing("square", program);
    }
}
