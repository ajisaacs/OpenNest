using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// A nest drawing may require no parts (quantity 0); editing it in the CAD Converter must keep that.
/// </summary>
public class CadConverterQuantityTests
{
    [Fact]
    public void LoadingADrawingThatRequiresNoParts_KeepsItsQuantityAtZero() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        form.WindowState = FormWindowState.Normal;
        form.StartPosition = FormStartPosition.Manual;
        form.Location = new Point(0, 0);
        form.Size = new System.Drawing.Size(1200, 800);
        form.Show();

        form.LoadDrawings([Square(0)]);

        var drawing = Assert.Single(form.GetDrawings());
        Assert.Equal(0, drawing.Quantity.Required);
        form.Close();
    });

    /// <summary>
    /// Neither an arrow key nor a click on the list takes the focus from the box, so the number
    /// is not committed before the box shows the next drawing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AQuantityStillBeingTyped_StaysWithItsDrawing(bool withArrowKey) =>
        ArchUnitsTests.RunSta(() =>
        {
            using var form = new CadConverterForm();
            FormTesting.Show(form);
            form.LoadDrawings([Square(1, "first"), Square(1, "second")]);
            var list = Field<FileListControl>(form, "fileList");
            var quantity = Field<System.Windows.Forms.NumericUpDown>(form, "numQuantity");
            Assert.Equal("first", list.SelectedItem!.Name);

            var box = quantity.Controls.OfType<TextBox>().Single();
            box.Text = "7";
            typeof(UpDownBase).GetProperty("UserEdit", BindingFlags.Instance | BindingFlags.NonPublic)!
                .SetValue(quantity, true);
            if (withArrowKey)
                list.ProcessArrowKey(Keys.Down);
            else
                typeof(Control).GetMethod("OnMouseClick", BindingFlags.Instance | BindingFlags.NonPublic)!
                    .Invoke(list, [new MouseEventArgs(MouseButtons.Left, 1, 20, 60, 0)]);

            Assert.Equal("second", list.SelectedItem!.Name);
            Assert.Equal([7, 1], list.Items.Select(i => i.Quantity));
            Assert.Equal("1", box.Text);
            form.Close();
        });

    private static T Field<T>(CadConverterForm form, string name) =>
        TestReflection.Field<T>(typeof(CadConverterForm), form, name);

    private static Drawing Square(int quantity, string name = "square")
    {
        var entities = new List<Entity>
        {
            new Line(0, 0, 10, 0), new Line(10, 0, 10, 10), new Line(10, 10, 0, 10), new Line(0, 10, 0, 0),
        };
        foreach (var e in entities)
            e.Layer = new Layer("0") { IsVisible = true };
        var drawing = CadImporter.BuildDrawing(new CadImportResult { Entities = entities, Name = name }, entities,
            new List<Bend>(), 1, null, null);
        drawing.Quantity.Required = quantity;
        return drawing;
    }
}
