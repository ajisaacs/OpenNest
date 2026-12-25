using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>The Profiles tab of a machine thickness: the lens, nozzle and gas profiles a nest picks.</summary>
public class MachineProfilesFormsTests
{
    [Fact]
    public void ProfilesTab_StoresTypedRows_KeepsRefusedValues_AndReorders() => RunSta(() =>
    {
        var directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString());
        Directory.CreateDirectory(directory);
        try
        {
            var provider = new LocalJsonProvider(directory);
            provider.SaveMachine(new MachineConfig
            {
                Name = "Laser",
                Materials =
                {
                    new MaterialConfig
                    {
                        Name = "Mild Steel",
                        Thicknesses =
                        {
                            new ThicknessConfig
                            {
                                Value = 0.25,
                                Profiles = [new CutProfileConfig { AssistGas = "O2", Lens = "7.5", Kerf = 0.012 }],
                            },
                        },
                    },
                },
            });

            using var form = new MachineConfigForm(provider);
            form.Show();
            Application.DoEvents();
            var node = Descendants(Find<TreeView>(form, "_tree").Nodes).Single(n => n.Tag is ThicknessConfig);
            typeof(MachineConfigForm)
                .GetMethod("Tree_AfterSelect", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!
                .Invoke(form, new object[] { null, new TreeViewEventArgs(node) });
            var shown = (ThicknessConfig)node.Tag;
            var tabs = All<TabControl>(form).Single();
            var page = tabs.TabPages.Cast<TabPage>().Single(p => p.Text == "Profiles");
            // Its grid sets a current cell, and its buttons click, only while the tab is showing.
            tabs.SelectedTab = page;
            Application.DoEvents();
            var grid = All<DataGridView>(page).Single();
            Assert.Equal("Kerf (in)", grid.Columns["Kerf"]!.HeaderText);
            Assert.Equal(["O2", "7.5"], new[] { grid.Rows[0].Cells["Gas"].Value, grid.Rows[0].Cells["Lens"].Value });

            var added = grid.Rows.Add();
            grid.Rows[added].Cells["Gas"].Value = "N2";
            grid.Rows[added].Cells["Kerf"].Value = "0.008";
            Assert.Equal(["O2, 7.5 lens", "N2"], shown.Profiles!.Select(p => p.Key));
            Assert.Equal(0.008, shown.Profiles[1].Kerf);

            // A refused number keeps the last valid value and says why.
            grid.Rows[added].Cells["Kerf"].Value = "-1";
            Assert.Equal(0.008, shown.Profiles[1].Kerf);
            Assert.NotEqual("", grid.Rows[added].Cells["Kerf"].ErrorText);

            grid.CurrentCell = grid.Rows[added].Cells["Gas"];
            All<Button>(page).Single(b => b.Text == "Move Up").PerformClick();
            Assert.Equal(["N2", "O2, 7.5 lens"], shown.Profiles!.Select(p => p.Key));
            Assert.Equal("N2", grid.Rows[0].Cells["Gas"].Value);

            // The leads dialog edits a copy: the profile's own once "Same as this thickness" is off.
            using (var dialog = form.CreateProfileLeadsDialog(shown.Profiles![0], shown, out var editedLeads))
            {
                dialog.Show();
                var same = All<CheckBox>(dialog).Single(box => box.Name == "profileLeadsSame");
                Assert.True(same.Checked);
                Assert.Null(editedLeads());
                same.Checked = false;
                Assert.True(All<TabControl>(dialog).Single().Enabled);
                editedLeads().LeadIn.Length = 0.07;
                Assert.NotEqual(0.07, shown.LeadIn.Length);
                Assert.Null(shown.Profiles[0].Leads);
            }
            Assert.True(grid.Columns["Leads"]!.ReadOnly);
            Assert.Single(All<Button>(page), b => b.Text == "Leads...");

            // A row no nest can pick is named under the table.
            grid.Rows[1].Cells["Gas"].Value = "N2";
            grid.Rows[1].Cells["Lens"].Value = "";
            Assert.Contains("Row 2 has the same gas", All<Label>(page).Single(l => l.Name == "profilesProblem").Text);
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
        StaTestThread.Run(action, TimeSpan.FromSeconds(60), "The machine Profiles tab test did not complete.");
}
