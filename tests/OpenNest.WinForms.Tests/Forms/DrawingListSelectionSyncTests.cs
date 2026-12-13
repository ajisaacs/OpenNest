using OpenNest.Controls;
using OpenNest.Geometry;
using Size = OpenNest.Geometry.Size;

namespace OpenNest.WinForms.Tests.Forms;

// Opens a MainForm, which walks Application.OpenForms to apply the color scheme, so it must
// not overlap tests that open or close windows.
/// <summary>Selecting parts on the plate selects their drawing in the drawing list.</summary>
[Collection("Fill operation lifetime")]
public class DrawingListSelectionSyncTests
{
    private static Nest TwoDrawingNest()
    {
        var nest = new Nest("sync");
        var a = new Drawing("a", UndoTestEnv.Square(10));
        var b = new Drawing("b", UndoTestEnv.Square(12));
        nest.Drawings.Add(a);
        nest.Drawings.Add(b);
        var plate = nest.CreatePlate();
        plate.Size = new Size(100, 100);
        plate.Parts.Add(new Part(a, new Vector(5, 5)));
        plate.Parts.Add(new Part(b, new Vector(40, 5)));
        return nest;
    }

    private static DrawingListBox List(UndoTestEnv env) =>
        (DrawingListBox)Assert.Single(env.Editor.Controls.Find("drawingListBox1", true));

    private static void Select(UndoTestEnv env, params string[] drawings)
    {
        env.View.DeselectAll();
        foreach (var layout in env.View.LayoutParts.Where(p => drawings.Contains(p.BasePart.BaseDrawing.Name)))
            env.View.SelectedParts.Add(layout);
        env.View.NotifySelectionChanged();
    }

    [Fact]
    public void SelectingAPartSelectsItsDrawing() => UndoTestEnv.Run(env =>
    {
        env.Editor.PlateManager.LoadAt(0);
        var list = List(env);

        Select(env, "b");
        Assert.Equal("b", ((Drawing)list.SelectedItem!).Name);

        Select(env, "a");
        Assert.Equal("a", ((Drawing)list.SelectedItem!).Name);
    }, TwoDrawingNest);

    [Fact]
    public void MixedOrEmptySelectionKeepsTheListSelection() => UndoTestEnv.Run(env =>
    {
        env.Editor.PlateManager.LoadAt(0);
        var list = List(env);

        Select(env, "b");
        Select(env, "a", "b");
        Assert.Equal("b", ((Drawing)list.SelectedItem!).Name);

        Select(env);
        Assert.Equal("b", ((Drawing)list.SelectedItem!).Name);
    }, TwoDrawingNest);
}
