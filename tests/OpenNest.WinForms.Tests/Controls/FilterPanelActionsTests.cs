using System.Drawing;
using System.Windows.Forms;
using OpenNest.Bending;
using OpenNest.Controls;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>The buttons of the CAD Converter's side panel sections.</summary>
public class FilterPanelActionsTests
{
    [Fact]
    public void Add_WorksWhileTheSectionIsCollapsed_AndShowsThePick() => WithPanel(panel =>
    {
        var clicks = 0;
        panel.AddBreakoffClicked += (_, _) => clicks++;
        var add = Button(panel, "btnAddBreakoff");
        Assert.True(add.Visible);
        Assert.Equal("Add Breakoff", add.AccessibleName);

        add.PerformClick();
        Assert.Equal(1, clicks);
        Assert.False(Button(panel, "btnEditBreakoff").Visible);

        panel.SetBreakoffPickMode(true);
        Assert.Equal("Cancel (Esc)", add.Text);
        Assert.Equal(Color.OrangeRed, add.ForeColor);
        panel.SetBreakoffPickMode(false);
        Assert.Equal("+ Add", add.Text);
        Assert.Equal(SystemColors.ControlText, add.ForeColor);
    });

    [Fact]
    public void RowButtons_AreOff_UntilARowIsSelected() => WithPanel(panel =>
    {
        var removed = new List<int>();
        panel.BreakoffRemoved += (_, index) => removed.Add(index);
        string[] names = ["btnEditBreakoff", "btnFlipBreakoff", "btnRemoveBreakoff"];

        panel.LoadBreakoffs(["first", "second"], -1);
        Assert.All(names, name => Assert.False(Button(panel, name).Enabled, name));

        panel.LoadBreakoffs(["first", "second"], 1);
        Assert.All(names, name => Assert.True(Button(panel, name).Enabled, name));
        Button(panel, "btnRemoveBreakoff").PerformClick();
        Assert.Equal([1], removed);

        panel.LoadBreakoffs(["first"], -1);
        Assert.All(names, name => Assert.False(Button(panel, name).Enabled, name));
    });

    [Fact]
    public void BendButtons_TurnOffAgain_WhenAnotherDrawingLoads() => WithPanel(panel =>
    {
        var bend = new Bend { StartPoint = new Vector(0, 0), EndPoint = new Vector(5, 0) };
        panel.LoadItem([], [bend]);
        Assert.False(Button(panel, "btnRemoveBendLine").Enabled);

        All<ListBox>(panel).Single(list => list.Items.Contains(bend.ToString())).SelectedIndex = 0;
        Assert.True(Button(panel, "btnRemoveBendLine").Enabled);

        panel.LoadItem([], [bend]);
        Assert.False(Button(panel, "btnRemoveBendLine").Enabled);
    });

    [Fact]
    public void AllAndNone_TickEveryLayer() => WithPanel(panel =>
    {
        var line = new Line(0, 0, 1, 0) { Layer = new Layer("0") { IsVisible = true } };
        panel.LoadItem([line], []);
        var layers = All<CheckedListBox>(panel).Single(list => list.Items.Contains("0"));

        Button(panel, "btnNoLayers").PerformClick();
        Assert.Empty(layers.CheckedItems);
        Button(panel, "btnAllLayers").PerformClick();
        Assert.Single(layers.CheckedItems);
    });

    [Fact]
    public void BendFinder_IsAuto_UntilOneIsChosen() => WithPanel(panel =>
    {
        panel.LoadBendFinders(["SolidWorks"]);
        Assert.Null(panel.SelectedBendFinder);

        All<ComboBox>(panel).Single(box => box.Name == "cboBendDetector").SelectedIndex = 1;
        Assert.Equal("SolidWorks", panel.SelectedBendFinder);
    });

    [Fact]
    public void NoLinksAreLeft_AndEveryButtonFitsThePanel() => WithPanel(panel =>
    {
        Assert.Empty(All<LinkLabel>(panel));
        panel.LoadBreakoffs(["first"], 0);
        panel.LoadTabbedCutouts(["first"], 0);
        panel.LoadDimensions(["first"], 0);
        Application.DoEvents();

        Assert.All(All<Button>(panel).Where(b => b.Visible), button =>
            Assert.True(button.Parent!.ClientRectangle.Contains(button.Bounds),
                $"{button.Name} {button.Bounds} in {button.Parent.ClientSize}"));
    });

    private static Button Button(FilterPanel panel, string name) =>
        All<Button>(panel).Single(button => button.Name == name);

    private static void WithPanel(Action<FilterPanel> test) => StaTestThread.Run(() =>
    {
        using var form = new Form { ClientSize = new System.Drawing.Size(200, 1100) };
        var panel = new FilterPanel { Dock = DockStyle.Fill };
        form.Controls.Add(panel);
        form.Show();
        Application.DoEvents();
        test(panel);
        form.Close();
    }, TimeSpan.FromSeconds(60), "The STA test did not complete.");
}
