using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

public class UpdaterStatusTests
{
    [Fact]
    public void ReadyToolTip_NamesBothVersionsAndTheRestart()
    {
        var tip = UpdaterStatus.ReadyToolTip("0.9.1", "0.9.0-dev.3030");

        Assert.Contains("OpenNest 0.9.1 is ready to install (you have 0.9.0-dev.3030).", tip);
        Assert.Contains("Click to restart", tip);
        Assert.Contains("next time OpenNest starts", tip);
        Assert.Equal("Update 0.9.1 ready", UpdaterStatus.ReadyText("0.9.1"));
    }

    [Fact]
    public void Dispose_TakesTheArrowOffTheLabelThatOutlivesIt()
    {
        using var form = new System.Windows.Forms.Form();
        using var strip = new System.Windows.Forms.StatusStrip();
        form.Controls.Add(strip);
        var status = new UpdaterStatus(form, strip);
        var label = strip.Items["updateStatusLabel"];
        Assert.NotNull(label.Image);

        status.Dispose();

        // A disposed bitmap left on a live label throws "Parameter is not valid" at the next paint.
        Assert.Null(label.Image);
    }

    [Fact]
    public void DrawArrow_IsGreenInTheMiddleAndClearInTheCorners()
    {
        using var arrow = UpdaterStatus.DrawArrow(32);

        Assert.Equal(new System.Drawing.Size(32, 32), arrow.Size);
        var middle = arrow.GetPixel(16, 20);
        Assert.Equal(255, middle.A);
        Assert.True(middle.G > middle.R && middle.G > middle.B, $"middle is {middle}");
        Assert.Equal(0, arrow.GetPixel(0, 0).A);
        Assert.Equal(0, arrow.GetPixel(2, 30).A);
        Assert.Equal(0, arrow.GetPixel(31, 31).A);
    }
}
