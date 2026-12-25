using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

public class AutoNestFormRotationTests
{
    [Fact]
    public void RotationShowsDegreesAndAnUntouchedDialogKeepsExactRadians() => RunSta(() =>
    {
        using var form = new RotationTestForm(NestWithGrain(), DialogResult.OK, _ => { });
        var grid = GetGrid(form);
        Assert.Equal("0–90° by 90°", grid.Rows[0].Cells[Column(grid, "Rotation")].Value);

        form.EditRotation(0);

        var item = Assert.Single(form.GetNestItems());
        Assert.Equal(System.Math.PI / 2, item.RotationEnd);
        Assert.Equal(System.Math.PI / 2, item.StepAngle);
    });

    [Theory]
    [InlineData(DialogResult.OK, 180, "0–180° by 45°")]
    [InlineData(DialogResult.Cancel, 90, "0–90° by 90°")]
    public void RotationDialogChangesTheRunOnlyWhenAccepted(DialogResult answer, double end, string shown) => RunSta(() =>
    {
        var nest = NestWithGrain();
        using var form = new RotationTestForm(nest, answer, dialog =>
        {
            Box(dialog, "endBox").Value = 180;
            Box(dialog, "stepBox").Value = 45;
        });
        var grid = GetGrid(form);

        form.EditRotation(0);

        Assert.Equal(end * System.Math.PI / 180, Assert.Single(form.GetNestItems()).RotationEnd, 12);
        Assert.Equal(shown, grid.Rows[0].Cells[Column(grid, "Rotation")].Value);
        Assert.Equal(System.Math.PI / 2, nest.Drawings.Single().Constraints.EndAngle);
    });

    [Fact]
    public void RotationDialogRefusesAnEndBeforeTheStart() => RunSta(() =>
    {
        using var dialog = new RotationLimitsForm("grain", 0, System.Math.PI / 2, System.Math.PI / 2, false);
        dialog.CreateControl();
        dialog.PerformLayout();
        Assert.True(Box(dialog, "startBox").Top < Box(dialog, "endBox").Top);
        Assert.True(Box(dialog, "endBox").Top < Box(dialog, "stepBox").Top);
        var ok = Assert.IsType<Button>(dialog.Controls.Find("okButton", true).Single());

        Box(dialog, "startBox").Value = 120;
        Assert.False(ok.Enabled);
        Box(dialog, "stepBox").Value = 0;
        Assert.True(ok.Enabled);
    });

    private static NumericUpDown Box(Form dialog, string name) =>
        Assert.IsType<NumericUpDown>(dialog.Controls.Find(name, true).Single());

    private static Nest NestWithGrain()
    {
        var drawing = new Drawing("grain", new Program()) { Quantity = { Required = 2 } };
        drawing.Constraints.StartAngle = 0;
        drawing.Constraints.EndAngle = System.Math.PI / 2;
        drawing.Constraints.StepAngle = System.Math.PI / 2;
        var nest = new Nest();
        nest.Drawings.Add(drawing);
        return nest;
    }

    private sealed class RotationTestForm(Nest nest, DialogResult answer, Action<RotationLimitsForm> edit) : AutoNestForm(nest)
    {
        internal override DialogResult ShowRotationDialog(RotationLimitsForm form)
        {
            edit(form);
            return answer;
        }
    }

    private static DataGridView GetGrid(AutoNestForm form)
    {
        // Binding needs a context even when the test does not show the form.
        form.BindingContext = new BindingContext();
        var grid = Assert.IsType<DataGridView>(form.Controls.Find("partsGrid", true).Single());
        grid.CreateControl();
        return grid;
    }

    private static int Column(DataGridView grid, string property) =>
        grid.Columns.Cast<DataGridViewColumn>().Single(c => c.DataPropertyName == property).Index;

    private static void RunSta(Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(15), "The STA test did not complete.");
}
