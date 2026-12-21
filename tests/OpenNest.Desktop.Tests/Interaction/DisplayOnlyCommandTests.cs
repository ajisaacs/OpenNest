using System.Linq;
using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Interaction;

/// <summary>
/// The part menu's Display Only and the moves that leave display-only parts in place
/// (docs/display-only-parts.md).
/// </summary>
public class DisplayOnlyCommandTests
{
    private readonly Plate plate = InteractionFixtures.Plate();
    private readonly TestToolHost host;

    public DisplayOnlyCommandTests()
    {
        host = new TestToolHost(plate);
    }

    // Plate()'s loose square at (20,0) and the one at (20,20).
    private Part Loose => plate.Parts[1];
    private Part Other => plate.Parts[4];

    [Fact]
    public void SetDisplayOnly_IsOneStep_AndTogglesBack()
    {
        var recorder = host.RecordHistory();
        plate.Quantity = 2;
        recorder.Reset();
        var drawing = Loose.BaseDrawing;
        var nested = drawing.Quantity.Nested;

        Assert.True(PlateArrange.SetDisplayOnly(plate, [Loose], true, label => host.BeginChange(label)));

        Assert.True(Loose.DisplayOnly);
        Assert.Equal(nested - 2, drawing.Quantity.Nested);
        Assert.Equal("Display Only", recorder.History.UndoLabel);
        Assert.Equal(1, recorder.History.UndoCount);
        Assert.Equal((true, true), PlateArrange.DisplayOnlyCommand(plate, [Loose]));

        // Setting what is already set records nothing.
        Assert.False(PlateArrange.SetDisplayOnly(plate, [Loose], true, label => host.BeginChange(label)));
        Assert.Equal(1, recorder.History.UndoCount);

        Assert.True(PlateArrange.SetDisplayOnly(plate, [Loose], false, label => host.BeginChange(label)));
        Assert.False(Loose.DisplayOnly);
        Assert.Equal(nested, drawing.Quantity.Nested);
    }

    [Fact]
    public void DisplayOnlyCommand_IsDisabledForCommonLineMembersAndCutOffs()
    {
        var member = plate.Parts[2];
        var cutOff = plate.Parts.First(p => p.BaseDrawing.IsCutOff);

        Assert.Equal((true, false), PlateArrange.DisplayOnlyCommand(plate, [Loose]));
        Assert.False(PlateArrange.DisplayOnlyCommand(plate, [Loose, member]).Enabled);
        Assert.False(PlateArrange.DisplayOnlyCommand(plate, [cutOff]).Enabled);
        Assert.False(PlateArrange.SetDisplayOnly(plate, [member], true, label => host.BeginChange(label)));
        Assert.False(member.DisplayOnly);
        Assert.Empty(host.ChangeLabels);
    }

    [Fact]
    public void DisplayOnlyCommand_IsCheckedOnlyWhenEveryPartIsDisplayOnly()
    {
        plate.SetDisplayOnly(Loose, true);

        Assert.Equal((true, false), PlateArrange.DisplayOnlyCommand(plate, [Loose, Other]));
    }

    [Fact]
    public void Nudge_Rotate_AndPush_LeaveADisplayOnlyPartWhereItIs()
    {
        plate.SetDisplayOnly(Loose, true);
        var edits = new PlateEdits(host);
        var location = Loose.Location;
        host.Selection.Select(Loose);
        host.Selection.Select(Other);
        var otherStart = Other.Location;

        edits.NudgeBy(1, 0);
        edits.Rotate(System.Math.PI / 2);
        edits.Push(PushDirection.Up);

        Assert.Equal(location, Loose.Location);
        Assert.NotEqual(otherStart, Other.Location);
    }

    [Fact]
    public void Nudge_WithOnlyDisplayOnlyPartsSelected_RecordsNothing()
    {
        plate.SetDisplayOnly(Loose, true);
        var edits = new PlateEdits(host);
        host.Selection.Select(Loose);

        edits.NudgeBy(1, 0);

        Assert.Empty(host.ChangeLabels);
    }

    [Fact]
    public void Align_MovesOnlyTheMovableParts_AndLinesThemUpWithADisplayOnlyOne()
    {
        plate.SetDisplayOnly(Loose, true);
        Other.Offset(7, 0);
        var location = Loose.Location;

        Assert.True(PlateArrange.Align([Loose, Other], Loose, AlignType.Left, label => host.BeginChange(label)));

        Assert.Equal(location, Loose.Location);
        Assert.True(System.Math.Abs(Loose.BoundingBox.Left - Other.BoundingBox.Left) < 1e-9);
    }

    [Fact]
    public void CenterParts_IsRefusedWhileThePlateHoldsADisplayOnlyPart()
    {
        plate.SetDisplayOnly(Loose, true);
        var locations = plate.Parts.Select(p => p.Location).ToList();

        Assert.False(PlateArrange.CenterParts(plate, label => host.BeginChange(label)));

        Assert.Equal(locations, plate.Parts.Select(p => p.Location));
        Assert.Empty(host.ChangeLabels);
    }

    [Fact]
    public void CommonLineCommands_IgnoreDisplayOnlyParts()
    {
        plate.SetDisplayOnly(Loose, true);

        Assert.False(PlateArrange.CommonLineCommands(plate, [Loose, Other]).CanJoin);
    }
}
