using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The Process tab of a machine thickness: optional feeds and pierce time for cut-time estimates.</summary>
public class MachineProcessFormsTests
{
    [Fact]
    public void RapidSpeed_IsStoredOnTheMachine_AndLeavesThePlaceholderLimitsAlone() => RunSta(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            var provider = new LocalJsonProvider(directory);
            provider.SaveMachine(new MachineConfig { Name = "Laser", Units = UnitSystem.Millimeters });
            using var form = new MachineConfigForm(provider);
            var node = Descendants(Find<TreeView>(form, "_tree").Nodes).Single(n => n.Tag is MachineConfig);
            typeof(MachineConfigForm)
                .GetMethod("Tree_AfterSelect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(form, new object[] { null, new TreeViewEventArgs(node) });
            var machine = (MachineConfig)node.Tag;
            var treadUp = All<CheckBox>(form).Single(b => b.Text == "Cuts tread side up");
            Assert.False(treadUp.Checked);
            Assert.Null(machine.CutsTreadUp);
            treadUp.Checked = true;
            Assert.True(machine.CutsTreadUp);
            var group = All<GroupBox>(form).Single(g => g.Text.StartsWith("Motion"));
            var boxes = All<TextBox>(group).Where(t => t.PlaceholderText == "Not set").ToList();
            Assert.Equal(2, boxes.Count);
            var (box, raise) = (boxes[0], boxes[1]);
            Assert.Single(All<Label>(group), l => l.Text == "mm/s");

            box.Text = "2500";
            Assert.Equal(2500, machine.RapidFeedrate);
            Assert.Null(machine.Motion);

            box.Text = "";
            Assert.Null(machine.RapidFeedrate);

            raise.Text = "1.5";
            Assert.Equal(1.5, machine.HeadRaiseSeconds);
            raise.Text = "-1"; // out of range: the last valid value stays
            Assert.Equal(1.5, machine.HeadRaiseSeconds);
            raise.Text = "";
            Assert.Null(machine.HeadRaiseSeconds);
            Assert.Null(machine.Motion);

            // Placeholder limits follow the units and stay placeholders. The prompt is the handler
            // after the one that sets the units, so the group is built here with its own units box.
            var units = new ComboBox { Items = { "Inches", "Millimeters" }, SelectedIndex = 1 };
            units.SelectedIndexChanged += (_, _) => machine.Units = (UnitSystem)Enum.Parse(typeof(UnitSystem), units.Text);
            using var motion = (GroupBox)typeof(MachineConfigForm)
                .GetMethod("BuildMotionGroup", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(form, new object[] { machine, units })!;
            Assert.Equal([4900m, 9800m, 0.025m], All<System.Windows.Forms.NumericUpDown>(motion).Select(n => n.Value));
            units.SelectedIndex = 0;
            Assert.Equal([193m, 386m, 0.001m], All<System.Windows.Forms.NumericUpDown>(motion).Select(n => n.Value));
            Assert.Single(All<Label>(motion), l => l.Text == "in/min");
            Assert.Null(machine.Motion);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    });

    [Theory]
    [InlineData(UnitSystem.Inches, "in/min")]
    [InlineData(UnitSystem.Millimeters, "mm/s")]
    public void CuttingTab_StoresTypedRatesAndNullWhenEveryBoxIsBlank(UnitSystem units, string rate)
    {
        RunSta(() =>
        {
            var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
            Directory.CreateDirectory(directory);
            try
            {
                var provider = new LocalJsonProvider(directory);
                provider.SaveMachine(new MachineConfig
                {
                    Name = "Laser",
                    Units = units,
                    Materials =
                    {
                        new MaterialConfig
                        {
                            Name = "Mild Steel",
                            Thicknesses = { new ThicknessConfig { Value = 0.25, Process = new ProcessConfig { HoleFeedrate = 50 } } },
                        },
                    },
                });

                using var form = new MachineConfigForm(provider);
                var node = Descendants(Find<TreeView>(form, "_tree").Nodes).Single(n => n.Tag is ThicknessConfig);
                typeof(MachineConfigForm)
                    .GetMethod("Tree_AfterSelect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                    .Invoke(form, new object[] { null, new TreeViewEventArgs(node) });
                var shown = (ThicknessConfig)node.Tag;

                var page = All<TabControl>(form).Single(t => t.Name == "profileTabs").TabPages.Cast<TabPage>().Single(p => p.Text == "Cutting");
                var boxes = All<TextBox>(page).Where(b => b.PlaceholderText == "Not set").ToList();
                Assert.Equal(4, boxes.Count);
                var (feed, hole, etch, pierce) = (boxes[0], boxes[1], boxes[2], boxes[3]);
                Assert.Equal(3, All<Label>(page).Count(l => l.Text == rate));
                Assert.Single(All<Label>(page), l => l.Text == "s");
                Assert.Equal(50d.ToString(CultureInfo.CurrentCulture), hole.Text);
                Assert.Equal("", feed.Text);

                feed.Text = 120.5.ToString(CultureInfo.CurrentCulture);
                etch.Text = "400";
                pierce.Text = "0";
                Assert.Equal(120.5, shown.Process!.Feedrate);
                Assert.Equal(50, shown.Process.HoleFeedrate);
                Assert.Equal(400, shown.Process.EtchFeedrate);
                Assert.Equal(0, shown.Process.PierceSeconds);

                // Text that is not a valid rate keeps the last valid one.
                feed.Text = "fast";
                Assert.Equal(120.5, shown.Process.Feedrate);
                feed.Text = "-5";
                Assert.Equal(120.5, shown.Process.Feedrate);
                // So does a value outside the range the cut-time boxes take.
                feed.Text = "0.5";
                Assert.Equal(120.5, shown.Process.Feedrate);
                Assert.Equal(Color.Red, feed.ForeColor);
                feed.Text = "10000";
                Assert.Equal(120.5, shown.Process.Feedrate);
                pierce.Text = "100.5";
                Assert.Equal(0, shown.Process.PierceSeconds);
                pierce.Text = "100";
                Assert.Equal(100, shown.Process.PierceSeconds);
                Assert.Equal(SystemColors.WindowText, pierce.ForeColor);

                feed.Text = "";
                hole.Text = " ";
                etch.Text = "";
                Assert.NotNull(shown.Process);
                pierce.Text = "";
                Assert.Null(shown.Process);
            }
            finally
            {
                Directory.Delete(directory, recursive: true);
            }
        });
    }

    private static IEnumerable<TreeNode> Descendants(TreeNodeCollection nodes) =>
        nodes.Cast<TreeNode>().SelectMany(n => Descendants(n.Nodes).Prepend(n));

    private static T Find<T>(Control root, string name) where T : Control =>
        Assert.IsType<T>(root.Controls.Find(name, true).Single());

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(60), "The machine Process tab test did not complete.");
}
