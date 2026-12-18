using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Copy Machine in Machine Configuration's machine menu.</summary>
public class MachineCopyFormsTests
{
    [Fact]
    public void CopyMachine_AddsAnIndependentCopyBelowTheOriginal() => RunSta(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            var provider = new LocalJsonProvider(directory);
            var saved = new MachineConfig
            {
                Name = "Fiber 1",
                RapidFeedrate = 8000,
                Materials =
                {
                    new MaterialConfig
                    {
                        Name = "Mild Steel",
                        Grade = "A36",
                        Thicknesses = { new ThicknessConfig { Value = 0.25, Process = new ProcessConfig { Feedrate = 200 } } },
                    },
                },
            };
            provider.SaveMachine(saved);
            using var form = new MachineConfigForm(provider);
            var tree = Assert.IsType<TreeView>(form.Controls.Find("_tree", true).Single());
            tree.SelectedNode = tree.Nodes[0];

            var node = form.CopyMachine();

            Assert.Same(node, tree.SelectedNode);
            Assert.Equal(1, node.Index);
            var copy = Assert.IsType<MachineConfig>(node.Tag);
            Assert.Equal("Fiber 1 (copy)", copy.Name);
            Assert.Equal("Fiber 1 (copy)", node.Text);
            Assert.NotEqual(saved.Id, copy.Id);
            Assert.Equal(8000, copy.RapidFeedrate);
            // The tree shows the copy's own materials, so edits there change only the copy.
            var thicknessNode = node.Nodes[0].Nodes[0].Nodes[0];
            var thickness = Assert.IsType<ThicknessConfig>(thicknessNode.Tag);
            Assert.Same(copy.Materials[0].Thicknesses[0], thickness);
            thickness.Process!.Feedrate = 300;
            Assert.Equal(200, ((MachineConfig)tree.Nodes[0].Tag).Materials[0].Thicknesses[0].Process!.Feedrate);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    });

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(60), "The copy machine test did not complete.");
}
