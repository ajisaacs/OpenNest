using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The Cut Profiles tab of a machine thickness: every value of the profile a nest can pick.</summary>
public class MachineCutProfilesFormsTests
{
    private static ThicknessConfig Thickness(params CutProfileConfig[] profiles) => new()
    {
        Value = 0.25,
        Kerf = 0.01,
        AssistGas = "N2",
        Process = new ProcessConfig { Feedrate = 200 },
        LeadIn = new LeadConfig { Length = 0.2 },
        Profiles = profiles.Length == 0 ? null : [.. profiles],
    };

    private static CutProfileConfig[] TwoProfiles =>
    [
        new() { AssistGas = "N2", Nozzle = "100" },
        new() { AssistGas = "O2", Nozzle = "060", Kerf = 0.034, Feedrate = 125 },
    ];

    [Fact]
    public void PickingAProfile_ShowsItsValues_AndAnEditReachesOnlyIt() => Run(Thickness(TwoProfiles), MachineType.Laser, (form, shown, _) =>
    {
        var list = List(form);
        Assert.Equal(["N2, 100 nozzle (default)", "O2, 060 nozzle"], list.Items.Cast<string>());
        Assert.Equal((0.01m, "200"), (Kerf(form).Value, FeedText(form)));

        list.SelectedIndex = 1;
        Assert.Equal((0.034m, "125"), (Kerf(form).Value, FeedText(form)));
        Assert.All(shown.Profiles!, profile => Assert.False(profile.IsComplete));

        Kerf(form).Value = 0.04m;
        Profiles(form).SelectedIndex = 1;
        Application.DoEvents();
        LeadLength(form).Value = 0.5m;

        Assert.Equal((0.04, 0.5), (shown.Profiles![1].Kerf, shown.Profiles[1].Leads!.LeadIn.Length));
        Assert.Equal((0.01, 0.2), (shown.Profiles[0].Kerf, shown.Profiles[0].Leads!.LeadIn.Length));

        // The same tab stays open, showing the other profile's leads in place of these.
        list.SelectedIndex = 0;
        Assert.Equal((1, 0.2m), (Profiles(form).SelectedIndex, LeadLength(form).Value));
        Assert.Single(Profiles(form).SelectedTab!.Controls.Cast<Control>());
    });

    [Fact]
    public void Buttons_CopyMakeDefaultAndRemove() => Run(Thickness(TwoProfiles), MachineType.Laser, (form, shown, _) =>
    {
        var list = List(form);
        Assert.False(Find<Button>(form, "profileDefault").Enabled);
        list.SelectedIndex = 1;
        Find<Button>(form, "profileCopy").PerformClick();

        Assert.Equal((3, 2), (list.Items.Count, list.SelectedIndex));
        Assert.Contains("same gas, lens and nozzle", Problem(form));
        TextBoxOf(form, "060").Text = "080";
        Assert.Equal("O2, 080 nozzle", list.Text);
        Assert.Equal("", Problem(form));

        Find<Button>(form, "profileDefault").PerformClick();
        Assert.Equal(["O2, 080 nozzle", "N2, 100 nozzle", "O2, 060 nozzle"], shown.Profiles!.Select(p => p.Key));
        Assert.Equal("O2, 080 nozzle (default)", list.Text);
        Find<Button>(form, "profileRemove").PerformClick();
        Assert.Equal(("N2, 100 nozzle (default)", 0.01m), (list.Text, Kerf(form).Value));
    });

    [Fact]
    public void WithoutProfiles_StandardEditsTheThickness_AndAddKeepsItAsTheDefault() => Run(Thickness(), MachineType.Laser, (form, shown, _) =>
    {
        Assert.Equal("Standard", List(form).Text);
        Assert.False(Find<Button>(form, "profileRemove").Enabled);
        Kerf(form).Value = 0.02m;
        Assert.Equal(0.02, shown.Kerf);
        Assert.Null(shown.Profiles);

        Find<Button>(form, "profileAdd").PerformClick();
        Assert.Equal(["N2 (default)", "Unnamed"], List(form).Items.Cast<string>());
        Assert.Contains("No nest can pick", Problem(form));
        Assert.Equal((0.02, 200d), (shown.Profiles![0].Kerf, shown.Profiles[0].Feedrate));
    });

    [Theory]
    [InlineData("O2, 060 nozzle", true, 1)]
    [InlineData("", true, 0)]
    [InlineData("O2, 060 nozzle", false, 1)]
    public void OpeningForANest_ShowsItsProfile(string process, bool showCutProfile, int expected) =>
        Run(Thickness(TwoProfiles), MachineType.Laser, (_, _, provider) =>
        {
            var machine = provider.GetMachine(provider.GetMachines().Single().Id)!;
            using var form = new MachineConfigForm(provider);
            var node = form.SelectNestMaterial(new Nest
            {
                Machine = new NestMachine(machine.Id, machine.Name),
                Material = new Material("Mild Steel"),
                Thickness = 0.25,
                CutProcess = process,
            }, showCutProfile);
            form.Show();
            Application.DoEvents();

            Assert.Equal(showCutProfile ? "Cut Profiles" : "General", Find<TabControl>(form, "thicknessTabs").SelectedTab!.Text);
            Assert.Equal(expected, List(form).SelectedIndex);
            Assert.All(((ThicknessConfig)node.Tag).Profiles!, profile => Assert.False(profile.IsComplete));
        });

    [Fact]
    public void Plasma_HasNoProfileList() => Run(Thickness(TwoProfiles), MachineType.Plasma, (form, shown, _) =>
    {
        var tabs = All<TabControl>(form).Single();
        Assert.Equal(["General", "Cutting", "Outside Cuts", "Inside Cuts"],
            tabs.TabPages.Cast<TabPage>().Take(4).Select(page => page.Text));
        Assert.Empty(form.Controls.Find("profileList", true));
        Assert.DoesNotContain(All<Label>(CuttingPage(form)), label => label.Text == "Nozzle:");
        Kerf(form).Value = 0.09m;
        Assert.Equal((0.09, null), (shown.Kerf, shown.Profiles![0].Kerf));
    });

    [Fact]
    public void Saving_AsksBeforeRenamingAProfileNestsMayHavePicked() => Run(Thickness(TwoProfiles), MachineType.Laser, (form, _, provider) =>
    {
        string? asked = null;
        form.ConfirmLostProfiles = message =>
        {
            asked = message;
            return false;
        };
        TextBoxOf(form, "100").Text = "120";

        Assert.False(Call(form, "SaveAll"));
        Assert.Contains("Laser, Mild Steel 0.25: N2, 100 nozzle", asked);
        var onFile = provider.GetMachine(provider.GetMachines().Single().Id)!;
        Assert.Equal("100", onFile.Materials[0].Thicknesses[0].Profiles![0].Nozzle);

        TextBoxOf(form, "120").Text = "100";
        asked = null;
        Assert.True(Call(form, "ConfirmProfilesLostBySaving"));
        Assert.Null(asked);
    });

    [Fact]
    public void TheProfileList_FitsAtTheSmallestSize() => Run(Thickness(TwoProfiles), MachineType.Laser, (form, _, _) =>
    {
        form.Size = form.MinimumSize;
        Application.DoEvents();
        foreach (var name in new[] { "profileList", "profileAdd", "profileCopy", "profileRemove", "profileDefault" })
        {
            var control = form.Controls.Find(name, true).Single();
            var bounds = form.RectangleToClient(control.RectangleToScreen(control.ClientRectangle));
            Assert.True(control.Visible && new Rectangle(Point.Empty, form.ClientSize).Contains(bounds), $"{name} {bounds}");
        }
    });

    private static void Run(ThicknessConfig thickness, MachineType type, Action<MachineConfigForm, ThicknessConfig, LocalJsonProvider> test) =>
        StaTestThread.Run(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directory);
            try
            {
                var provider = new LocalJsonProvider(directory);
                provider.SaveMachine(new MachineConfig
                {
                    Name = "Laser",
                    Type = type,
                    Materials = { new MaterialConfig { Name = "Mild Steel", Thicknesses = { thickness } } },
                });
                using var form = new MachineConfigForm(provider);
                form.Show();
                var tree = Find<TreeView>(form, "_tree");
                var node = Descendants(tree.Nodes).Single(n => n.Tag is ThicknessConfig);
                tree.SelectedNode = node;
                // Buttons click only while their tab is showing.
                All<TabControl>(form).Single(tabs => tabs.Name == "thicknessTabs").SelectedIndex = 1;
                Application.DoEvents();
                test(form, (ThicknessConfig)node.Tag, provider);
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }, TimeSpan.FromSeconds(60), "The machine Cut Profiles tab test did not complete.");

    private static bool Call(MachineConfigForm form, string method) =>
        (bool)typeof(MachineConfigForm).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(form, null)!;

    private static ComboBox List(Control form) => Find<ComboBox>(form, "profileList");

    private static TabControl Profiles(Control form) => Find<TabControl>(form, "profileTabs");

    private static string Problem(Control form) => Find<Label>(form, "profileProblem").Text;

    private static TabPage CuttingPage(Control form) =>
        All<TabControl>(form).SelectMany(tabs => tabs.TabPages.Cast<TabPage>()).Single(page => page.Text == "Cutting");

    private static NumericUpDown Kerf(Control form) => All<NumericUpDown>(CuttingPage(form)).Single();

    private static string FeedText(Control form) =>
        All<TextBox>(CuttingPage(form)).First(box => box.PlaceholderText == "Not set").Text;

    private static NumericUpDown LeadLength(Control form) => All<NumericUpDown>(Profiles(form).SelectedTab!).First();

    private static TextBox TextBoxOf(Control form, string text) =>
        All<TextBox>(CuttingPage(form)).Single(box => box.Text == text);

    private static IEnumerable<TreeNode> Descendants(TreeNodeCollection nodes) =>
        nodes.Cast<TreeNode>().SelectMany(n => Descendants(n.Nodes).Prepend(n));

    private static T Find<T>(Control root, string name) where T : Control =>
        Assert.IsType<T>(root.Controls.Find(name, true).Single());
}
