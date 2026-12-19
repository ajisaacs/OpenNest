using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Forms;
using OpenNest.Geometry;
using OpenNest.Properties;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>
/// The status bar's location follows <see cref="PlateView.CursorMoved"/>, which must keep
/// firing while Plan Cutting's inspection panel locks edits and actions hear no mouse moves.
/// </summary>
public class PlateViewCursorTests
{
    private static PlateView View()
    {
        var nest = new Nest("cursor") { Units = Units.Inches };
        nest.PlateDefaults.Size = new Size(48, 96);
        var plate = nest.CreatePlate();
        var view = new PlateView { Plate = plate, Size = new System.Drawing.Size(600, 400) };
        view.ZoomToFit();
        return view;
    }

    private static void Move(PlateView view, double x, double y)
    {
        var at = view.PointWorldToControl(new Vector(x, y));
        Raise(view, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, (int)at.X, (int)at.Y, 0));
    }

    [Fact]
    public void CursorMoved_FiresWhileInspectionLocksEdits()
    {
        using var view = View();
        view.InspectionOnly = true;
        var cursorMoves = 0;
        var mouseMoves = 0;
        view.CursorMoved += (_, _) => cursorMoves++;
        view.MouseMove += (_, _) => mouseMoves++;

        Move(view, 10, 20);

        Assert.Equal(1, cursorMoves);
        Assert.Equal(0, mouseMoves);
        Assert.Equal(10, view.CurrentPoint.X, 0.5);
        Assert.Equal(20, view.CurrentPoint.Y, 0.5);
    }

    [Fact]
    public void CursorMoved_FiresWithMouseMoveWhenUnlocked()
    {
        using var view = View();
        var cursorMoves = 0;
        var mouseMoves = 0;
        view.CursorMoved += (_, _) => cursorMoves++;
        view.MouseMove += (_, _) => mouseMoves++;

        Move(view, 10, 20);

        Assert.Equal(1, cursorMoves);
        Assert.Equal(1, mouseMoves);
    }

    [Fact]
    public void StatusBarLocationFollowsTheMouseWhileInspectionLocksEdits() => StaTestThread.Run(() =>
    {
        var followed = Settings.Default.StatusBarLocationFollowsMouse;
        Settings.Default.StatusBarLocationFollowsMouse = true;
        try
        {
            using var form = new EditNestForm(new Nest("cursor"));
            var location = new ToolStripStatusLabel();
            var bar = new MainStatusBar(new ToolStripStatusLabel(), location, new ToolStripStatusLabel(),
                new ToolStripStatusLabel(), new ToolStripStatusLabel(), new ToolStripStatusLabel());
            var view = form.PlateView;
            view.Size = new System.Drawing.Size(600, 400);
            view.ZoomToFit();
            bar.Bind(form);
            view.InspectionOnly = true;

            Move(view, 10, 20);

            Assert.Equal(MainStatusText.Location(view.CurrentPoint), location.Text);
            bar.Bind(null);
        }
        finally
        {
            Settings.Default.StatusBarLocationFollowsMouse = followed;
        }
    }, System.TimeSpan.FromSeconds(15), "The STA test did not complete.");
}
