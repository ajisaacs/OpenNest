using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>Snow on the plate view: only where asked for, and only around the sheet.</summary>
public class SnowfallLayerTests
{
    private static readonly Color Sheet = Color.FromArgb(200, 200, 200);

    private static void Run(Action body) =>
        StaTestThread.Run(body, TimeSpan.FromSeconds(30), "Snowfall test timed out.");

    private static PlateView CreateView(bool snowfall, bool allow = true)
    {
        var scheme = new ColorScheme
        {
            BackgroundColor = Color.Black,
            LayoutFillColor = Sheet,
            LayoutOutlineColor = Sheet,
            EdgeSpacingColor = Sheet,
            OriginColor = Color.Black,
            Snowfall = snowfall,
        };
        var view = new PlateView(scheme)
        {
            Plate = new Plate(60, 60),
            Size = new System.Drawing.Size(1000, 600),
            AllowSnowfall = allow,
            ShowOverlapStatus = false,
            AnimationsEnabled = () => true,
        };
        view.ZoomToFit();
        return view;
    }

    private static Bitmap Paint(PlateView view)
    {
        var image = new Bitmap(view.Width, view.Height);
        view.DrawToBitmap(image, view.ClientRectangle);
        return image;
    }

    private static int CountOtherThan(Bitmap image, Rectangle area, Color expected)
    {
        var count = 0;
        for (var x = area.Left; x < area.Right; x++)
            for (var y = area.Top; y < area.Bottom; y++)
                if (image.GetPixel(x, y).ToArgb() != expected.ToArgb())
                    count++;
        return count;
    }

    // The 60 x 60 sheet fits centered, 550 pixels square, in the 1000 x 600 view.
    private static readonly Rectangle BesideSheet = new(0, 0, 200, 600);
    private static readonly Rectangle InsideSheet = new(240, 40, 520, 520);

    [Fact]
    public void SnowFallsBesideTheSheetAndNeverOnIt() => Run(() =>
    {
        using var view = CreateView(snowfall: true);
        using var image = Paint(view);

        Assert.True(CountOtherThan(image, BesideSheet, Color.Black) > 20);
        Assert.Equal(0, CountOtherThan(image, InsideSheet, Sheet));
        Assert.True(view.Snow.IsRunning);
    });

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void NoSnowUnlessTheSchemeAndTheViewBothAllowIt(bool snowfall, bool allow) => Run(() =>
    {
        using var view = CreateView(snowfall, allow);
        using var image = Paint(view);

        Assert.Equal(0, CountOtherThan(image, BesideSheet, Color.Black));
        Assert.False(view.Snow.IsRunning);
    });

    [Fact]
    public void NoSnowWhenWindowsAnimationsAreOff() => Run(() =>
    {
        using var view = CreateView(snowfall: true);
        view.AnimationsEnabled = () => false;
        using var image = Paint(view);

        Assert.Equal(0, CountOtherThan(image, BesideSheet, Color.Black));
        Assert.False(view.Snow.IsRunning);
    });

    [Fact]
    public void SnowStopsDuringAnInspection() => Run(() =>
    {
        using var view = CreateView(snowfall: true);
        using var before = Paint(view);
        Assert.True(view.Snow.IsRunning);

        view.InspectionOnly = true;
        using var during = Paint(view);

        Assert.Equal(0, CountOtherThan(during, BesideSheet, Color.Black));
        Assert.False(view.Snow.IsRunning);
    });

    [Fact]
    public void AFrameRepaintsOnlyTheFlakesSpots() => Run(() =>
    {
        using var form = new Form { ClientSize = new System.Drawing.Size(1000, 600), ShowInTaskbar = false };
        using var view = CreateView(snowfall: true);
        form.Controls.Add(view);
        form.Show();
        view.Update();
        view.Snow.Stop();

        view.Snow.Advance();
        using var region = Win32.GetUpdateRegion(view.Handle);
        using var graphics = view.CreateGraphics();

        Assert.False(region.IsEmpty(graphics), "flakes moved");
        Assert.False(region.IsVisible(InsideSheet), "the sheet is left alone");
        using var identity = new System.Drawing.Drawing2D.Matrix();
        var area = region.GetRegionScans(identity).Sum(r => r.Width * r.Height);
        Assert.True(area < view.Width * view.Height * 0.05, $"repaints {area} pixels");
    });

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

    [Fact]
    public void SnowKeepsFallingWhileTheMouseMoves() => Run(() =>
    {
        const int WM_MOUSEMOVE = 0x0200;
        using var form = new Form { ClientSize = new System.Drawing.Size(1000, 600), ShowInTaskbar = false };
        using var view = CreateView(snowfall: true);
        form.Controls.Add(view);
        form.Show();
        view.Update();
        Assert.True(view.Snow.IsRunning);

        // Each move posts the next, so the queue never runs dry until the second is up.
        var frames = new HashSet<double>();
        var moving = System.Diagnostics.Stopwatch.StartNew();
        view.MouseMove += (_, _) =>
        {
            frames.Add(view.Snow.FrameSeconds);
            if (moving.ElapsedMilliseconds < 1000)
                PostMessage(view.Handle, WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)((300 << 16) | 100));
        };
        PostMessage(view.Handle, WM_MOUSEMOVE, IntPtr.Zero, (IntPtr)((300 << 16) | 100));
        Application.DoEvents();

        Assert.True(frames.Count >= 5, $"only {frames.Count} frames in a second of mouse moves");
    });
}
