using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Geometry;
using OpenNest.Undo;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>The part menu's Display Only item and the moves it stops (docs/display-only-parts.md).</summary>
public class DisplayOnlyMenuTests
{
    [Fact]
    public void PartMenuTogglesDisplayOnlyAsOneUndoableChange() => RunSta(() =>
    {
        var (plate, part, _) = TwoParts();
        using var view = NestView(plate, out var labels);
        view.Selection.Select(Layout(view, part));
        var changed = 0;
        view.DisplayOnlyChanged += (_, _) => changed++;

        var item = DisplayOnlyItem(view, part);
        Assert.True(item.Enabled);
        Assert.False(item.Checked);
        item.PerformClick();

        Assert.True(part.DisplayOnly);
        Assert.Equal(["Display Only"], labels);
        Assert.Equal(1, changed);

        item = DisplayOnlyItem(view, part);
        Assert.True(item.Checked);
        item.PerformClick();
        Assert.False(part.DisplayOnly);
    });

    [Fact]
    public void DisplayOnlyIsDisabledWhenTheNestIsReadOnly() => RunSta(() =>
    {
        var (plate, part, _) = TwoParts();
        using var view = NestView(plate, out _);
        view.ReadOnlyCheck = () => true;
        view.Selection.Select(Layout(view, part));

        Assert.False(DisplayOnlyItem(view, part).Enabled);
        Assert.False(view.SetSelectedDisplayOnly(true));
        Assert.False(part.DisplayOnly);
    });

    [Fact]
    public void NudgeRotateAndPushLeaveADisplayOnlyPartInPlace() => RunSta(() =>
    {
        var (plate, part, other) = TwoParts();
        plate.SetDisplayOnly(part, true);
        using var view = NestView(plate, out var labels);
        view.Selection.Select(Layout(view, part));
        var location = part.Location;

        view.Selection.NudgeSelected(1, 0);
        view.Selection.RotateSelectedParts(System.Math.PI / 2);
        view.Selection.PushSelected(PushDirection.Left);

        Assert.Equal(location, part.Location);
        Assert.Empty(labels);

        // A movable part in the same selection still moves.
        view.Selection.Select(Layout(view, other));
        var otherStart = other.Location;
        view.Selection.NudgeSelected(1, 0);
        Assert.Equal(location, part.Location);
        Assert.Equal(otherStart + new Vector(1, 0), other.Location);
    });

    private static ToolStripMenuItem DisplayOnlyItem(PlateView view, Part part)
    {
        var menu = view.PartMenu.BuildMenu(view.PointWorldToControl(part.BoundingBox.Center));
        Assert.NotNull(menu);
        return Assert.Single(menu.Items.OfType<ToolStripMenuItem>(), i => i.Text == "Display Only");
    }

    private static PlateView NestView(Plate plate, out List<string> labels)
    {
        var recorded = new List<string>();
        labels = recorded;
        return new PlateView
        {
            Plate = plate,
            BeginChangeHandler = (label, _) =>
            {
                recorded.Add(label);
                return ChangeScope.Detached();
            },
        };
    }

    private static (Plate Plate, Part Part, Part Other) TwoParts()
    {
        var plate = new Plate(40, 20);
        var drawing = new Drawing("SYN-01", Square(4));
        var part = new Part(drawing, new Vector(10, 2));
        var other = new Part(drawing, new Vector(20, 10));
        plate.Parts.Add(part);
        plate.Parts.Add(other);
        return (plate, part, other);
    }

    private static CNC.Program Square(double size)
    {
        var program = new CNC.Program();
        program.MoveTo(0, 0);
        program.LineTo(size, 0);
        program.LineTo(size, size);
        program.LineTo(0, size);
        program.LineTo(0, 0);
        return program;
    }

    private static LayoutPart Layout(PlateView view, Part part) =>
        view.LayoutParts.Single(p => ReferenceEquals(p.BasePart, part));

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromSeconds(30), "Display-only menu test timed out.");
}
