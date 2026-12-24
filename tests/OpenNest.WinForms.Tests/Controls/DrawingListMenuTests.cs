using System.ComponentModel;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

public class DrawingListMenuTests
{
    [Fact]
    public void RemoveUnusedOpensWithoutASelectedDrawing() => RunSta(() =>
    {
        using var list = new DrawingListBox();
        list.DeleteRequested += (_, _) => { };
        list.RemoveUnusedRequested += (_, _) => { };

        Assert.False(Open(list));

        var shown = Shown(list);
        Assert.Equal(new[] { "mnuRemoveUnusedDrawings" }, shown.Select(item => item.Name));
    });

    [Fact]
    public void RemoveUnusedFollowsTheSelectedDrawingsCommandsBehindASeparator() => RunSta(() =>
    {
        using var list = new DrawingListBox();
        var drawing = new Drawing("a", new CNC.Program());
        list.Items.Add(drawing);
        list.SelectedItem = drawing;
        list.DeleteRequested += (_, _) => { };
        list.RemoveUnusedRequested += (_, _) => { };

        Assert.False(Open(list));

        var shown = Shown(list);
        Assert.Equal(3, shown.Length);
        Assert.Equal("Delete", shown[0].Text);
        Assert.IsType<ToolStripSeparator>(shown[1]);
        Assert.Equal("mnuRemoveUnusedDrawings", shown[2].Name);
    });

    [Theory]
    [InlineData(0, false)]
    [InlineData(0.00005, true)]
    [InlineData(0.25, true)] // Too wide to close here: the command says where to look in CAD.
    public void FixDrawingIsOfferedOnlyForAnOpenOutline(double gap, bool offered) => RunSta(() =>
    {
        using var list = new DrawingListBox();
        var program = new CNC.Program();
        program.LineTo(10, 0);
        program.LineTo(10, 10);
        program.LineTo(0, gap);
        var drawing = new Drawing("a", program);
        list.Items.Add(drawing);
        list.SelectedItem = drawing;
        Drawing? raised = null;
        list.FixRequested += (_, fix) => raised = fix;
        list.DeleteRequested += (_, _) => { };

        Assert.False(Open(list));

        Assert.Equal(offered, Shown(list).Any(item => item.Name == "mnuFixDrawing"));
        if (offered)
            list.ContextMenuStrip!.Items["mnuFixDrawing"]!.PerformClick();
        Assert.Same(offered ? drawing : null, raised);
    });

    [Fact]
    public void MenuStaysClosedWithNothingToOffer() => RunSta(() =>
    {
        using var list = new DrawingListBox();

        Assert.True(Open(list));
    });

    [Fact]
    public void ChoosingRemoveUnusedRaisesItsRequest() => RunSta(() =>
    {
        using var list = new DrawingListBox();
        var raised = 0;
        list.RemoveUnusedRequested += (_, _) => raised++;

        list.ContextMenuStrip!.Items["mnuRemoveUnusedDrawings"]!.PerformClick();

        Assert.Equal(1, raised);
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RightPressSelectsTheRowTheMenuActsOn(bool anotherIsSelected) => RunSta(() =>
    {
        using var list = new PressableDrawingListBox { Size = new Size(260, 400) };
        var other = new Drawing("a", new CNC.Program());
        var pressed = new Drawing("b", new CNC.Program());
        list.Items.Add(other);
        list.Items.Add(pressed);
        _ = list.Handle;
        if (anotherIsSelected)
            list.SelectedItem = other;
        Drawing? deleted = null;
        list.DeleteRequested += (_, drawing) => deleted = drawing;

        var row = list.GetItemRectangle(1);
        list.Press(new MouseEventArgs(MouseButtons.Right, 1, row.Left + 20, row.Top + 20, 0));

        Assert.Same(pressed, list.SelectedItem);
        Assert.False(Open(list));
        var delete = Assert.Single(Shown(list));
        Assert.Equal("Delete", delete.Text);
        delete.PerformClick();
        Assert.Same(pressed, deleted);
    });

    /// <summary>Runs the menu's Opening handlers and returns whether they cancelled it.</summary>
    private static bool Open(DrawingListBox list)
    {
        var args = new CancelEventArgs();
        typeof(ToolStripDropDown)
            .GetMethod("OnOpening", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(list.ContextMenuStrip, new object[] { args });
        return args.Cancel;
    }

    private static ToolStripItem[] Shown(DrawingListBox list) =>
        list.ContextMenuStrip!.Items.Cast<ToolStripItem>().Where(item => item.Available).ToArray();

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromMinutes(3), "The STA test did not complete.");

    private sealed class PressableDrawingListBox : DrawingListBox
    {
        public void Press(MouseEventArgs e) => OnMouseDown(e);
    }
}
