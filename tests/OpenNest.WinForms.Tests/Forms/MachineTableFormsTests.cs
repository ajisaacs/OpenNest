using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Estimating;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The machine's table type on the General tab of Machine Configuration.</summary>
public class MachineTableFormsTests
{
    [Fact]
    public void TheTablePick_IsStoredOnTheMachine() => RunSta(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            var provider = new LocalJsonProvider(directory);
            var saved = new MachineConfig { Name = "Plasma" };
            provider.SaveMachine(saved);
            using var form = new MachineConfigForm(provider);
            var node = Descendants(Find<TreeView>(form, "_tree").Nodes).Single(n => n.Tag is MachineConfig);
            typeof(MachineConfigForm)
                .GetMethod("Tree_AfterSelect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(form, new object[] { null, new TreeViewEventArgs(node) });
            var machine = (MachineConfig)node.Tag;
            var general = All<GroupBox>(form).Single(g => g.Text == "General");
            var table = All<ComboBox>(general).Single(c => c.Items.Contains("Single table"));
            Assert.Equal("Two pallets (shuttle)", table.Text);

            table.SelectedItem = "Single table";
            Assert.Equal(MachineTableType.SingleTable, machine.TableType);
            // Save writes each machine through the provider (its message box is left out here).
            provider.SaveMachine(machine);
            Assert.Equal(MachineTableType.SingleTable, provider.GetMachine(saved.Id)!.TableType);

            table.SelectedItem = "Two pallets (shuttle)";
            Assert.Equal(MachineTableType.TwoPallet, machine.TableType);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    });

    private static IEnumerable<TreeNode> Descendants(TreeNodeCollection nodes) =>
        nodes.Cast<TreeNode>().SelectMany(n => Descendants(n.Nodes).Prepend(n));

    private static T Find<T>(Control root, string name) where T : Control =>
        Assert.IsType<T>(root.Controls.Find(name, true).Single());

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(60), "The machine table test did not complete.");
}
