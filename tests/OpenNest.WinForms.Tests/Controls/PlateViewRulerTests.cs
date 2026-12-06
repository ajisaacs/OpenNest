using System.Drawing;
using OpenNest.Controls;
using OpenNest.Geometry;

namespace OpenNest.WinForms.Tests.Controls;

/// <summary>Rulers on the plate view: off by default, and Zoom to Fit keeps the plate clear of them.</summary>
public class PlateViewRulerTests
{
    private static void Run(Action body) =>
        StaTestThread.Run(body, TimeSpan.FromSeconds(30), "Plate view ruler test timed out.");

    private static PlateView FittedView(bool showRulers)
    {
        var view = new PlateView
        {
            Plate = new Plate(60, 120),
            Size = new System.Drawing.Size(1000, 600),
            ShowRulers = showRulers,
        };
        view.ZoomToFit();
        return view;
    }

    [Fact]
    public void RulersAreOffByDefault() => Run(() =>
    {
        using var view = new PlateView();

        Assert.False(view.ShowRulers);
        Assert.Equal(System.Windows.Forms.Padding.Empty, view.ViewMargins);
    });

    [Fact]
    public void ZoomToFitKeepsThePlateClearOfTheRulers() => Run(() =>
    {
        using var view = FittedView(showRulers: true);

        var lower = view.PointWorldToControl(new Vector(0, 0));
        var upper = view.PointWorldToControl(new Vector(120, 60));
        Assert.True(lower.X > ViewRulers.Size, "right of the left ruler");
        Assert.True(lower.Y < view.Height - ViewRulers.Size, "above the bottom ruler");
        Assert.InRange(upper.X, 0, view.Width);
        Assert.InRange(upper.Y, 0, view.Height);
    });

    [Fact]
    public void ZoomToFitCentersThePlateInTheAreaTheRulersLeave() => Run(() =>
    {
        using var view = FittedView(showRulers: true);

        var center = view.PointWorldToControl(new Vector(60, 30));
        Assert.Equal(ViewRulers.Size + (view.Width - ViewRulers.Size) / 2f, center.X, 0);
        Assert.Equal((view.Height - ViewRulers.Size) / 2f, center.Y, 0);
    });

    [Fact]
    public void ZoomToFitWithoutRulersIsUnchanged() => Run(() =>
    {
        using var view = FittedView(showRulers: false);

        var center = view.PointWorldToControl(new Vector(60, 30));
        Assert.Equal(view.Width / 2f, center.X, 0);
        Assert.Equal(view.Height / 2f, center.Y, 0);
    });

    [Fact]
    public void TheGrainIndicatorStaysClearOfTheRulers() => Run(() =>
    {
        using var view = FittedView(showRulers: true);

        var bounds = GrainIndicator.Bounds(view, view.Plate);
        var topLeft = view.PointGraphToControl(bounds.Location);
        var bottomRight = view.PointGraphToControl(new PointF(bounds.Right, bounds.Bottom));

        Assert.True(topLeft.X >= ViewRulers.Size, "right of the left ruler");
        Assert.True(bottomRight.Y <= view.Height - ViewRulers.Size, "above the bottom ruler");
    });

    [Theory]
    [InlineData(169, 169, 169)]
    [InlineData(205, 208, 212)]
    [InlineData(28, 18, 36)]
    public void RulersTakeTheirShadeFromTheBackground(int r, int g, int b) => Run(() =>
    {
        using var view = new PlateView();
        using var rulers = new ViewRulers(view);
        var background = Color.FromArgb(r, g, b);

        rulers.MatchBackground(background);

        var light = background.GetBrightness() > 0.5f;
        Assert.True(light
            ? rulers.BackColor.GetBrightness() < background.GetBrightness()
            : rulers.BackColor.GetBrightness() > background.GetBrightness(), "a shade off the background");
        Assert.True(System.Math.Abs(rulers.TextColor.GetBrightness() - rulers.BackColor.GetBrightness()) > 0.3f,
            "labels readable on the ruler");
    });

    [Fact]
    public void OnlyACursorMovesPaintIsLeftToTheRulers() => Run(() =>
    {
        // A cursor move invalidates just the two strips; that paint may skip the plate.
        using var view = FittedView(showRulers: true);
        using var rulers = new ViewRulers(view);
        using var bitmap = new Bitmap(view.Width, view.Height);
        using var g = Graphics.FromImage(bitmap);

        using var strips = new Region(new Rectangle(0, 0, ViewRulers.Size, view.Height));
        strips.Union(new Rectangle(0, view.Height - ViewRulers.Size, view.Width, ViewRulers.Size));
        g.Clip = strips;
        Assert.True(rulers.CoverClip(g));

        g.SetClip(new Rectangle(0, 0, ViewRulers.Size + 1, view.Height));
        Assert.False(rulers.CoverClip(g));

        g.ResetClip();
        Assert.False(rulers.CoverClip(g));
    });

    [Fact]
    public void PaintingWithRulersDoesNotThrow() => Run(() =>
    {
        using var view = FittedView(showRulers: true);
        using var bitmap = new Bitmap(view.Width, view.Height);

        view.DrawToBitmap(bitmap, new Rectangle(0, 0, view.Width, view.Height));
    });
}
