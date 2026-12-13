using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Calculate Cut Time's window: the machine's rates and their overrides, the summary and the tables.</summary>
public class TimingFormTests
{
    [Fact]
    public void ShowsTheTimeAndEveryTable() => StaTestThread.Run(() =>
    {
        using var form = new TimingForm(UndoTestEnv.BuildNest(), null);
        form.Show();

        Assert.Equal(["Breakdown", "Drawings", "Plates", "Parts"],
            Control<TabControl>(form, "tabs").TabPages.Cast<TabPage>().Select(p => p.Text));
        Assert.All(["breakdownGrid", "drawingsGrid", "platesGrid", "partsGrid"],
            name => Assert.True(Control<DataGridView>(form, name).Rows.Count > 0));
        Assert.NotEmpty(Control<Label>(form, "cutTimeLabel").Text);
        Assert.Equal("None (full speed)", Control<Label>(form, "machineLabel").Text);
        Assert.False(Control<LinkLabel>(form, "resetLink").Enabled);
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    [Fact]
    public void OpensWithTheMachinesRates_AndAnOverrideLastsUntilItCloses() => StaTestThread.Run(() =>
    {
        var nest = UndoTestEnv.BuildNest();
        nest.Material = new Material("Mild Steel", "A36");
        nest.Thickness = 0.25;
        nest.Units = Units.Inches;
        var machine = new MachineConfig { Name = "Laser 1", Units = UnitSystem.Inches };
        var material = new MaterialConfig { Name = "Mild Steel", Grade = "A36" };
        material.Thicknesses.Add(new ThicknessConfig
        {
            Value = 0.25,
            Process = new ProcessConfig { Feedrate = 87, PierceSeconds = 1.5 },
        });
        machine.Materials.Add(material);

        using (var form = new TimingForm(nest, machine))
        {
            form.Show();
            Assert.StartsWith("Laser 1", Control<Label>(form, "machineLabel").Text);
            Assert.StartsWith("Process rates from Laser 1", Control<Label>(form, "processLabel").Text);
            var feed = Control<OpenNest.Controls.NumericUpDown>(form, "feedBox");
            Assert.Equal(87, feed.Value);
            Assert.Equal(1.5m, Control<OpenNest.Controls.NumericUpDown>(form, "pierceBox").Value);

            var atMachineRates = CutTime(form);
            feed.Value = 10;
            form.Recalculate();
            Assert.NotEqual(atMachineRates, CutTime(form));

            Assert.True(Control<LinkLabel>(form, "resetLink").Enabled);
            UndoTestEnv.Invoke(form, "ResetRates");
            form.Recalculate();
            Assert.Equal(87, feed.Value);
            Assert.Equal(atMachineRates, CutTime(form));

            feed.Value = 10;
            form.Close();
        }

        using var again = new TimingForm(nest, machine);
        again.Show();
        Assert.Equal(87, Control<OpenNest.Controls.NumericUpDown>(again, "feedBox").Value);
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    // Timing runs while a box is still being typed in; it must neither reformat the text nor wait
    // for the box to be left.
    [Fact]
    public void TimesAHalfTypedValue_WithoutTouchingTheBox() => StaTestThread.Run(() =>
    {
        using var form = new TimingForm(UndoTestEnv.BuildNest(), null);
        form.Show();
        var pierce = Control<OpenNest.Controls.NumericUpDown>(form, "pierceBox");
        pierce.Value = 0;
        form.Recalculate();
        var before = CutTime(form);
        var editor = pierce.Controls.OfType<TextBox>().Single();

        editor.Text = "";
        editor.SelectedText = "7.";
        form.Recalculate();

        Assert.Equal("7.", editor.Text);
        Assert.Equal(2, editor.SelectionStart);
        Assert.NotEqual(before, CutTime(form));

        // Emptied, it times the value it goes back to, not the digits last in it.
        editor.Text = "";
        form.Recalculate();
        Assert.Equal("", editor.Text);
        Assert.Equal(before, CutTime(form));
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    [Fact]
    public void ClosingWithABoxBackspacedEmpty_KeepsItsValue() => StaTestThread.Run(() =>
    {
        var nest = UndoTestEnv.BuildNest();
        using (var form = new TimingForm(nest, null))
        {
            form.Show();
            var rapid = Control<OpenNest.Controls.NumericUpDown>(form, "rapidBox");
            rapid.Value = 1000;
            var editor = rapid.Controls.OfType<TextBox>().Single();
            foreach (var text in new[] { "100", "10", "1", "" })
                editor.Text = text;
            form.Close();
        }

        using var again = new TimingForm(nest, null);
        Assert.Equal(1000, Control<OpenNest.Controls.NumericUpDown>(again, "rapidBox").Value);
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    [Fact]
    public void Copy_TimesAChangeStillSettling() => StaTestThread.Run(() =>
    {
        using var form = new TimingForm(UndoTestEnv.BuildNest(), null);
        form.Show();
        var before = form.SelectedTableText();

        Control<OpenNest.Controls.NumericUpDown>(form, "feedBox").Value = 7;

        var copied = form.SelectedTableText();
        Assert.NotEqual(before, copied);
        Assert.Contains((string)CutTime(form), copied);
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    private static object CutTime(Form form) => Control<DataGridView>(form, "breakdownGrid").Rows
        .Cast<DataGridViewRow>().Single(r => Equals(r.Cells[0].Value, "Total")).Cells[1].Value!;

    private static T Control<T>(Form form, string name) where T : Control =>
        Assert.IsType<T>(form.Controls.Find(name, true).Single());
}
