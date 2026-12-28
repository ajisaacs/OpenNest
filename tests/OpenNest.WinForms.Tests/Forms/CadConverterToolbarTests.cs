using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.IO;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// The CAD Converter's bottom bar holds what a drawing needs, its menus the rest, and what
/// belongs to the drawing sits under the drawing list.
/// </summary>
public class CadConverterToolbarTests
{
    [Fact]
    public void ACleanDrawing_ShowsNoFixes_OnOneRow() => WithDrawings(form =>
    {
        var bar = Field<FlowLayoutPanel>(form, "detailBar");
        var shown = bar.Controls.Cast<Control>().Where(c => c.Visible).ToList();

        Assert.Equal(
            new[] { "btnDimension", "btnHoleTable", "btnDimensionCheck", "menuDivider", "btnTools", "btnView" },
            shown.Select(c => c.Name));
        Assert.Single(shown.OfType<ButtonBase>().Select(c => (c.Top, c.Height)).Distinct());
    });

    [Fact]
    public void Simplify_ShowsOnTheBar_OnlyWhileThereIsSomethingToSimplify() => WithDrawings(form =>
    {
        var list = Field<FileListControl>(form, "fileList");
        var simplify = Field<Button>(form, "btnSimplify");

        Select(list, "round");
        PumpUntil(() => simplify.Visible, "the simplify search");
        Assert.Matches(@"^Simplify \([1-9]\d*\)$", simplify.Text);
        Assert.True(Field<Label>(form, "fixDivider").Visible);

        // The next drawing's count is its own, not that of a search still running.
        Select(list, "square");
        Select(list, "round");
        Select(list, "square");
        Pump(500);
        Assert.False(simplify.Visible);
    });

    [Fact]
    public void QtyAndCustomer_SitUnderTheList_AndShowOnTheProgramTab() => WithDrawings(form =>
    {
        var list = Field<FileListControl>(form, "fileList");
        var quantity = Field<System.Windows.Forms.NumericUpDown>(form, "numQuantity");
        Field<TabControl>(form, "viewTabs").SelectedTab = Field<TabPage>(form, "tabProgram");
        Application.DoEvents();

        Assert.All(
            new Control[] { quantity, Field<TextBox>(form, "txtCustomer"), Field<Label>(form, "lblEntityCount") },
            control =>
            {
                Assert.True(control.Visible, control.Name);
                Assert.True(Left(control) < list.Right, control.Name);
                Assert.True(control.PointToScreen(Point.Empty).Y >= list.PointToScreen(new Point(0, list.Height)).Y);
            });
    });

    [Fact]
    public void Tools_OffersWhatTheDrawingAllows() => WithDrawings(form =>
    {
        OpenTools(form);
        Assert.True(Item(form, "mnuSplit").Enabled);
        Assert.True(Item(form, "mnuSimplify").Enabled);
        Assert.True(Item(form, "mnuExport").Enabled);
        Assert.True(Item(form, "mnuFindLabelBox").Enabled);
        Assert.False(Item(form, "mnuRemoveLabelBox").Enabled);
        Assert.True(Item(form, "mnuScale").Enabled);
        Assert.True(Item(form, "mnuFlip").Enabled);
        Assert.False(Item(form, "mnuFlip").Checked);

        Item(form, "mnuFindLabelBox").PerformClick();
        OpenTools(form);
        Assert.NotNull(Field<FileListControl>(form, "fileList").SelectedItem!.LabelBox);
        Assert.True(Item(form, "mnuRemoveLabelBox").Enabled);

        Item(form, "mnuRemoveLabelBox").PerformClick();
        Assert.Null(Field<FileListControl>(form, "fileList").SelectedItem!.LabelBox);
    });

    [Fact]
    public void WithNoDrawing_ToolsOffersNothing() => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        OpenTools(form);

        Assert.All(new[] { "mnuSplit", "mnuSimplify", "mnuLabelBox", "mnuExport" },
            name => Assert.False(Item(form, name).Enabled, name));
        form.Close();
    });

    private static int Left(Control control) => control.PointToScreen(Point.Empty).X
        - control.FindForm()!.PointToScreen(Point.Empty).X;

    private static ToolStripMenuItem Item(CadConverterForm form, string name) =>
        Field<ToolStripMenuItem>(form, name);

    private static void OpenTools(CadConverterForm form) =>
        typeof(CadConverterForm).GetMethod("OnToolsMenuOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(form, [form, new System.ComponentModel.CancelEventArgs()]);

    private static void Select(FileListControl list, string name)
    {
        var index = list.Items.ToList().FindIndex(i => i.Name == name);
        while (list.SelectedIndex != index)
            list.ProcessArrowKey(list.SelectedIndex < index ? Keys.Down : Keys.Up);
    }

    private static void Pump(int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        while (DateTime.UtcNow < until)
        {
            Application.DoEvents();
            Thread.Sleep(10);
        }
    }

    // "round" is a 5-radius disc drawn as 180 short lines, which Simplify turns into arcs;
    // "square" is a plain 10 x 10.
    private static void WithDrawings(Action<CadConverterForm> test) => ArchUnitsTests.RunSta(() =>
    {
        using var form = new CadConverterForm();
        Show(form);
        var rim = Enumerable.Range(0, 181)
            .Select(i => 2 * System.Math.PI * (i % 180) / 180)
            .Select(a => new Vector(5 * System.Math.Cos(a), 5 * System.Math.Sin(a)))
            .ToArray();
        Vector[] corners = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];
        form.LoadDrawings([Outline("square", corners), Outline("round", rim)]);
        Select(Field<FileListControl>(form, "fileList"), "square");
        Pump(300);
        test(form);
        form.Close();
    });

    private static Drawing Outline(string name, Vector[] points)
    {
        var layer = new Layer("0") { IsVisible = true };
        var entities = points.Zip(points.Skip(1), (a, b) => (Entity)new Line(a, b) { Layer = layer }).ToList();
        return CadImporter.BuildDrawing(new CadImportResult { Entities = entities, Name = name }, entities,
            new List<Bend>(), 1, null, null);
    }

    private static T Field<T>(CadConverterForm form, string name) =>
        TestReflection.Field<T>(typeof(CadConverterForm), form, name);
}
