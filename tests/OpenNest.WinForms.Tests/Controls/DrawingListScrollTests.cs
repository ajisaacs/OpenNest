using System.Drawing;
using System.Windows.Forms;
using OpenNest.CNC;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

public class DrawingListScrollTests
{
    [Fact]
    public void NameWiderThanThePanelScrollsSideways() => RunSta(() =>
    {
        using var form = new Form { ClientSize = new Size(300, 400) };
        var list = new PaintableDrawingListBox { Dock = DockStyle.Fill };
        form.Controls.Add(list);
        form.Show();

        list.Items.Add(new Drawing("Acme 1001-88R - Left side panel with a long name", Square()));
        list.SendPaint();

        Assert.True(list.HorizontalExtent > list.ClientSize.Width);

        list.Items.Clear();
        list.Items.Add(new Drawing("a", Square()));
        list.SendPaint();

        Assert.InRange(list.HorizontalExtent, 1, list.ClientSize.Width);

        list.Items.Clear();
        list.SendPaint();

        Assert.Equal(0, list.HorizontalExtent);
    });

    private static Program Square()
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, 10);
        program.LineTo(10, 10);
        program.LineTo(10, 0);
        program.LineTo(0, 0);
        return program;
    }

    /// <summary>
    /// Sends the list a paint message directly: a test session without a visible desktop
    /// (SSH, session 0) never asks it to paint.
    /// </summary>
    private sealed class PaintableDrawingListBox : DrawingListBox
    {
        private const int WM_PAINT = 0x000F;

        public void SendPaint()
        {
            var message = Message.Create(Handle, WM_PAINT, IntPtr.Zero, IntPtr.Zero);
            WndProc(ref message);
        }
    }

    private static void RunSta(System.Action action) =>
        StaTestThread.Run(action, TimeSpan.FromMinutes(1), "The STA test did not complete.");
}
