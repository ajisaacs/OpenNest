using System.Drawing;
using System.Windows.Forms;
using OpenNest.Actions;
using OpenNest.Controls;
using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// Tools &gt; Dimension on the plate view: the action drives the shared dimension tool, Escape
/// cancels a pick before it ends the tool, Ctrl+Z removes the last dimension, and the
/// dimensions are temporary: another plate or the end of the tool clears them.
/// </summary>
public class PlateViewDimensionTests
{
    // A 4 x 4 square part with its lower left corner at (10, 10).
    private static Plate SquarePlate()
    {
        var program = new CNC.Program();
        program.Codes.Add(new CNC.RapidMove(new Vector(0, 0)));
        program.Codes.Add(new CNC.LinearMove(new Vector(4, 0)));
        program.Codes.Add(new CNC.LinearMove(new Vector(4, 4)));
        program.Codes.Add(new CNC.LinearMove(new Vector(0, 4)));
        program.Codes.Add(new CNC.LinearMove(new Vector(0, 0)));
        var plate = new Plate(48, 96);
        plate.Parts.Add(new Part(new Drawing("square", program), new Vector(10, 10)));
        return plate;
    }

    private static (PlateView View, ActionDimension Action) DimensionView(Plate plate)
    {
        var view = new PlateView { Plate = plate, Size = new System.Drawing.Size(900, 900) };
        view.ZoomToFit();
        view.SetAction(typeof(ActionDimension));
        return (view, (ActionDimension)view.Actions.CurrentAction);
    }

    private static void Paint(PlateView view)
    {
        using var bitmap = new Bitmap(view.Width, view.Height);
        using var g = Graphics.FromImage(bitmap);
        Raise(view, "OnPaint", new PaintEventArgs(g, view.ClientRectangle));
    }

    private static void Click(PlateView view, double x, double y)
    {
        var p = view.PointWorldToControl(new Vector(x, y));
        Raise(view, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, p.X, p.Y, 0));
        Raise(view, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
        Raise(view, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0));
    }

    // The part's bottom edge, then empty space below it: the edge's length.
    private static void PlaceBottomEdgeLength(PlateView view)
    {
        Click(view, 12.5, 10);
        Click(view, 12.5, 6);
    }

    [Fact]
    public void TheActionStartsTheToolWaitingForAPick() => StaTestThread.Run(() =>
    {
        var (view, action) = DimensionView(SquarePlate());
        using var _ = view;

        Assert.Equal(DimensionTool.IdleHint, action.Hint);
        Assert.False(action.IsBusy());
        Assert.Empty(action.Tool.Placed);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    // Dimensioning only measures, so the selection stays for the Select it returns to.
    [Fact]
    public void TheActionKeepsTheSelection() => StaTestThread.Run(() =>
    {
        var (view, action) = DimensionView(SquarePlate());
        using var _ = view;

        Assert.True(action.KeepsSelection);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void AnEdgeThenEmptySpacePlacesItsLength() => StaTestThread.Run(() =>
    {
        var plate = SquarePlate();
        var (view, action) = DimensionView(plate);
        using var _ = view;

        Click(view, 12.5, 10);
        Assert.True(action.IsBusy());
        Assert.Equal(DimensionTool.SecondHint, action.Hint);
        Paint(view);
        Click(view, 12.5, 6);
        Paint(view);

        var placed = Assert.Single(action.Tool.Placed);
        Assert.Equal(4, placed.Value, 9);
        Assert.False(action.IsBusy());
        var part = Assert.Single(plate.Parts);
        Assert.Equal(new Vector(10, 10), part.Location);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void APlacedDimensionIsDraggedByItsValueAndDeleteRemovesItNotTheParts() =>
        StaTestThread.Run(() =>
    {
        var plate = SquarePlate();
        var (view, action) = DimensionView(plate);
        using var _ = view;
        PlaceBottomEdgeLength(view);

        // The value sits at the middle of the dimension line.
        var from = view.PointWorldToControl(new Vector(12, 6));
        var to = view.PointWorldToControl(new Vector(12, 3));
        Raise(view, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, from.X, from.Y, 0));
        Assert.Equal(Cursors.SizeAll, view.Cursor);
        Raise(view, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, from.X, from.Y, 0));
        Raise(view, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, to.X, to.Y, 0));
        Raise(view, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, to.X, to.Y, 0));
        Paint(view);

        Assert.InRange(Assert.Single(action.Tool.Placed).LineStart.Y, 2.8, 3.2);
        Assert.Equal(0, action.Tool.SelectedPlaced);

        Raise(view, "OnKeyDown", new KeyEventArgs(Keys.Delete));
        Raise(view, "OnKeyDown", new KeyEventArgs(Keys.Delete));

        Assert.Empty(action.Tool.Placed);
        Assert.Single(plate.Parts);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void EscapeCancelsThePickThenEndsTheToolAndItsDimensions() => StaTestThread.Run(() =>
    {
        var (view, action) = DimensionView(SquarePlate());
        using var _ = view;
        PlaceBottomEdgeLength(view);
        Click(view, 10, 12);
        Assert.True(action.IsBusy());

        view.ProcessEscapeKey();

        Assert.Same(action, view.Actions.CurrentAction);
        Assert.False(action.IsBusy());
        Assert.Single(action.Tool.Placed);

        view.ProcessEscapeKey();

        Assert.IsType<ActionSelect>(view.Actions.CurrentAction);
        Assert.Empty(action.Tool.Placed);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void UndoStepRemovesTheLastDimensionFirst() => StaTestThread.Run(() =>
    {
        var (view, action) = DimensionView(SquarePlate());
        using var _ = view;
        PlaceBottomEdgeLength(view);

        Assert.True(action.TryUndoStep());
        Assert.Empty(action.Tool.Placed);
        Assert.False(action.TryUndoStep());
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");

    [Fact]
    public void AnotherPlateEndsTheToolAndClearsItsDimensions() => StaTestThread.Run(() =>
    {
        var (view, action) = DimensionView(SquarePlate());
        using var _ = view;
        PlaceBottomEdgeLength(view);
        Assert.Single(action.Tool.Placed);

        view.Plate = SquarePlate();

        Assert.IsType<ActionSelect>(view.Actions.CurrentAction);
        Assert.Empty(action.Tool.Placed);
    }, TimeSpan.FromMinutes(1), "The STA test did not complete.");
}
