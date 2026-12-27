using System.Windows.Forms;
using OpenNest.Forms;
using OpenNest.Geometry;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>A nest marked Has Been Cut is read-only until its status changes.</summary>
public class CutNestReadOnlyTests
{
    private static readonly string[] EditCommands =
    {
        "mnuEditCut", "mnuNestImportDrawing", "runAutoNestToolStripMenuItem", "mnuNestPlanCutting",
        "mnuNestFillRemainingSpace",
        "mnuNestRemoveLeadIns", "mnuNestRemoveImportedLeadIns", "mnuPlateEdit", "mnuPlateRotate", "mnuPlateArrange", "mnuSequenceParts", "mnuPlateCutOff",
    };

    private static readonly string[] ViewCommands =
    {
        "mnuNestEdit", "mnuNestValidate", "mnuPlateSimulateCutting", "mnuPlateViewInCad", "mnuEditCopy",
    };

    private static void MarkCut(UndoTestEnv env, NestStatus status = NestStatus.HasBeenCut)
    {
        UndoTestEnv.AcceptWhenShown<EditNestInfoForm>(form => form.Status = status);
        Assert.True(env.Editor.ShowNestInfoEditorAsync().IsCompleted);
    }

    [Fact]
    public void MarkingANestCutDisablesItsEditCommandsUntilItIsUnmarked() => UndoTestEnv.Run(env =>
    {
        Assert.All(EditCommands, name => Assert.True(UndoTestEnv.MenuItem(env.Host, name).Enabled, name));

        MarkCut(env);

        Assert.True(env.Editor.IsReadOnly);
        Assert.Equal("undo (Read-Only)", env.Editor.Text);
        Assert.All(EditCommands, name => Assert.False(UndoTestEnv.MenuItem(env.Host, name).Enabled, name));
        Assert.All(ViewCommands, name => Assert.True(UndoTestEnv.MenuItem(env.Host, name).Enabled, name));

        MarkCut(env, NestStatus.ToBeCut);

        Assert.False(env.Editor.IsReadOnly);
        Assert.Equal("undo", env.Editor.Text);
        Assert.All(EditCommands, name => Assert.True(UndoTestEnv.MenuItem(env.Host, name).Enabled, name));
    });

    [Fact]
    public void AnEditThatReachesACutNestIsRolledBackAndExplained() => UndoTestEnv.Run(env =>
    {
        var refused = new List<string>();
        env.Editor.EditRefusedNotice = refused.Add;
        env.Editor.PlateManager.LoadAt(0);
        MarkCut(env);
        var before = UndoTestEnv.Describe(env.Nest);

        env.Editor.RotateCw();

        Assert.Equal(before, UndoTestEnv.Describe(env.Nest));
        Assert.Equal(0, env.Editor.History.UndoCount);
        Assert.Equal(new[] { "Rotate Plate" }, refused);
    });

    [Fact]
    public void ACutNestSelectsPartsButNeverMovesOrDeletesThem() => UndoTestEnv.Run(env =>
    {
        var refused = new List<string>();
        env.Editor.EditRefusedNotice = refused.Add;
        var view = env.View;
        env.Editor.PlateManager.LoadAt(0);
        view.ZoomToFit();
        MarkCut(env);
        var before = UndoTestEnv.Describe(env.Nest);

        UndoTestEnv.Mouse(view, "OnMouseDown", MouseButtons.Left, view.PointWorldToControl(new Vector(10, 10)));
        UndoTestEnv.Mouse(view, "OnMouseMove", MouseButtons.Left, view.PointWorldToControl(new Vector(40, 40)));
        UndoTestEnv.Mouse(view, "OnMouseUp", MouseButtons.Left, view.PointWorldToControl(new Vector(40, 40)));
        UndoTestEnv.Invoke(view, "OnKeyDown", new KeyEventArgs(Keys.Delete));
        UndoTestEnv.Invoke(view, "ProcessDialogKey", Keys.Left);

        Assert.Single(view.SelectedParts);
        Assert.Equal(before, UndoTestEnv.Describe(env.Nest));
        Assert.Empty(refused);
    });

    [Fact]
    public void CopyOnACutNestRemembersThePartsWithoutPlacingCopies() => UndoTestEnv.Run(env =>
    {
        var view = env.View;
        env.Editor.PlateManager.LoadAt(0);
        MarkCut(env);
        view.SelectAll();

        env.Click("EditCopy_Click");

        Assert.IsType<OpenNest.Actions.ActionSelect>(view.Actions.CurrentAction);
        Assert.True(UndoTestEnv.MenuItem(env.Host, "mnuEditCopy").Enabled);
        Assert.False(UndoTestEnv.MenuItem(env.Host, "mnuEditPaste").Enabled);
    });

    [Fact]
    public void ACutNestRefusesPlanCutting() => UndoTestEnv.Run(env =>
    {
        var refused = new List<string>();
        env.Editor.EditRefusedNotice = refused.Add;
        MarkCut(env);

        env.Editor.OpenCuttingInspection();

        Assert.Null(env.Editor.CuttingInspection);
        Assert.Equal(new[] { "Plan Cutting" }, refused);
    });

    [Fact]
    public void ACutNestRefusesRemoveImportedLeadIns() => UndoTestEnv.Run(env =>
    {
        var refused = new List<string>();
        env.Editor.EditRefusedNotice = refused.Add;
        MarkCut(env);

        env.Click("NestRemoveImportedLeadIns_Click");

        Assert.Equal(new[] { "Remove Imported Lead-ins" }, refused);
    });

    [Fact]
    public void ACutNestCannotUndoEditsMadeBeforeItWasCut() => UndoTestEnv.Run(env =>
    {
        env.Editor.PlateManager.LoadAt(0);
        env.Editor.RotateCw();
        MarkCut(env);

        Assert.False(env.Host.TryUndo(env.Editor));
        Assert.False(UndoTestEnv.MenuItem(env.Host, "mnuEditUndo").Enabled);
    });

    [Fact]
    public void UnmarkingACutNestKeepsTheOtherNestInfoEditsMadeWithIt() => UndoTestEnv.Run(env =>
    {
        MarkCut(env);

        UndoTestEnv.AcceptWhenShown<EditNestInfoForm>(form =>
        {
            form.Status = NestStatus.ToBeCut;
            form.Notes = "recut";
        });
        Assert.True(env.Editor.ShowNestInfoEditorAsync().IsCompleted);

        Assert.Equal(NestStatus.ToBeCut, env.Nest.Status);
        Assert.Equal("recut", env.Nest.Notes);
        Assert.Equal("Nest Info", env.Editor.History.UndoLabel);
    });
}
