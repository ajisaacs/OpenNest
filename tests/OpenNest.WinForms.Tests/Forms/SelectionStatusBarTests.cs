using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using OpenNest.Desktop.Interaction;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

// The status bar's "Selected" text follows every edit of the selected parts, not only clicks.
// Reads Application.OpenForms through the busy guards, so it must not overlap fill-lifetime tests.
[Collection("Fill operation lifetime")]
public class SelectionStatusBarTests
{
    [Theory]
    [InlineData("Nudge")]
    [InlineData("Step")]
    [InlineData("Push")]
    [InlineData("Rotate")]
    [InlineData("Align")]
    public void EditingAGroupUpdatesTheSelectionText(string edit) => UndoTestEnv.Run(env =>
    {
        env.Editor.PlateManager.LoadAt(0);
        env.View.SelectAll();
        var before = SelectionText(env);
        Assert.Equal(ExpectedText(env), before);

        Apply(env, edit);

        Assert.NotEqual(before, SelectionText(env));
        Assert.Equal(ExpectedText(env), SelectionText(env));

        Assert.True(env.Host.TryUndo(env.Editor));
        Assert.Equal(before, SelectionText(env));
    });

    [Fact]
    public void ReleasingADraggedGroupUpdatesTheSelectionText() => UndoTestEnv.Run(env =>
    {
        var view = env.View;
        env.Editor.PlateManager.LoadAt(0);
        view.ZoomToFit();
        view.SelectAll();
        var before = SelectionText(env);
        var grab = view.PointWorldToControl(view.Plate.Parts[0].BoundingBox.Center);
        var release = new Point(grab.X + 20, grab.Y);

        UndoTestEnv.Mouse(view, "OnMouseMove", MouseButtons.None, grab);
        UndoTestEnv.Mouse(view, "OnMouseDown", MouseButtons.Left, grab);
        UndoTestEnv.Mouse(view, "OnMouseMove", MouseButtons.Left, release);
        UndoTestEnv.Mouse(view, "OnMouseUp", MouseButtons.Left, release);

        Assert.Equal(2, view.SelectedParts.Count);
        Assert.NotEqual(before, SelectionText(env));
        Assert.Equal(ExpectedText(env), SelectionText(env));
    });

    [Fact]
    public void AnUnboundStatusBarIgnoresEdits() => UndoTestEnv.Run(env =>
    {
        var selection = new ToolStripStatusLabel();
        var bar = new MainStatusBar(new ToolStripStatusLabel(), new ToolStripStatusLabel(), selection,
            new ToolStripStatusLabel(), new ToolStripStatusLabel(), new ToolStripStatusLabel());
        env.Editor.PlateManager.LoadAt(0);
        env.View.SelectAll();
        bar.Bind(env.Editor);
        bar.Unbind();
        var before = selection.Text;

        Apply(env, "Nudge");

        Assert.NotEmpty(before!);
        Assert.Equal(before, selection.Text);
    });

    private static void Apply(UndoTestEnv env, string edit)
    {
        switch (edit)
        {
            case "Nudge": env.View.Selection.NudgeSelected(5, 0); break;
            case "Step": env.View.Selection.StepSelected(PushDirection.Right); break;
            case "Push": env.View.PushSelected(PushDirection.Left); break;
            case "Rotate": env.View.RotateSelectedParts(System.Math.PI / 2); break;
            case "Align": env.View.AlignSelected(AlignType.Left); break;
            default: throw new ArgumentOutOfRangeException(nameof(edit), edit, null);
        }
    }

    private static string SelectionText(UndoTestEnv env)
    {
        var field = typeof(MainForm).GetField("selectionStatusLabel", BindingFlags.Instance | BindingFlags.NonPublic)!;
        return ((ToolStripStatusLabel)field.GetValue(env.Host)!).Text!;
    }

    private static string ExpectedText(UndoTestEnv env) =>
        SelectionStatus.Text(env.View.SelectedParts.Select(layout => layout.BasePart).ToList());
}
