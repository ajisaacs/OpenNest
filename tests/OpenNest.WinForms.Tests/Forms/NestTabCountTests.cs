using System.Windows.Forms;

namespace OpenNest.WinForms.Tests.Forms;

// Opens a MainForm, which walks Application.OpenForms to apply the color scheme, so it must
// not overlap tests that open or close windows.
[Collection("Fill operation lifetime")]
public class NestTabCountTests
{
    [Fact]
    public void TabsCountThePlatesLessTheSentinelAndEveryDrawing() => UndoTestEnv.Run(env =>
    {
        // Four plates (2, 2, 0 and 1 parts) plus the empty sentinel, and one drawing.
        Assert.Equal(5, env.Nest.Plates.Count);
        Assert.Equal("Plates (4)", Tab(env, "tabPage1").Text);
        Assert.Equal("Drawings (1)", Tab(env, "tabPage2").Text);

        env.Nest.Drawings.Add(new Drawing("second", env.Nest.Drawings.First().Program));
        env.Editor.UpdateDrawingList();
        Assert.Equal("Drawings (2)", Tab(env, "tabPage2").Text);

        env.Editor.PlateManager.RemoveCurrent();
        Assert.Equal("Plates (3)", Tab(env, "tabPage1").Text);
    });

    private static TabPage Tab(UndoTestEnv env, string name) =>
        (TabPage)Assert.Single(env.Editor.Controls.Find(name, true));
}
