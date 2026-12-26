using System.Drawing;
using System.Windows.Forms;
using OpenNest.Controls;
using OpenNest.Forms;
using static OpenNest.WinForms.Tests.FormTesting;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>
/// Tools &gt; Options' General page shows its last row, the dimension text sample, whole when
/// the window opens, and scrolls to it when the window is made small.
/// </summary>
public class OptionsFormLayoutTests
{
    [Fact]
    public void GeneralPage_ShowsTheWholeDimensionSample_WhenOpened() => OnGeneralPage((form, sample) =>
        AssertWhollyVisible(sample, form));

    [Fact]
    public void GeneralPage_ScrollsToTheDimensionSample_AtTheMinimumSize() => OnGeneralPage((form, sample) =>
    {
        form.Size = form.MinimumSize;
        Application.DoEvents();

        var scroller = All<Panel>(form).Single(p => p.AutoScroll && p.Contains(sample));
        Assert.True(scroller.VerticalScroll.Visible, "the small page has a scroll bar");
        Assert.False(scroller.HorizontalScroll.Visible, "the hints wrap instead of scrolling sideways");

        scroller.ScrollControlIntoView(sample);
        Application.DoEvents();
        AssertWhollyVisible(sample, form);
    });

    private static void OnGeneralPage(Action<OptionsForm, DimensionSample> check) => StaTestThread.Run(() =>
    {
        using var form = new OptionsForm([]);
        form.Show();
        All<ListBox>(form).Single(list => list.Name == "navList").SelectedIndex = 0;
        Application.DoEvents();
        check(form, All<DimensionSample>(form).Single());
    }, TimeSpan.FromSeconds(30), "The Options window did not finish.");

    // Every parent up to the form clips its children, so the sample must fit inside each one.
    private static void AssertWhollyVisible(Control control, Form form)
    {
        var bounds = control.RectangleToScreen(control.ClientRectangle);
        for (var parent = control.Parent; parent != null; parent = parent.Parent)
        {
            var visible = parent.RectangleToScreen(parent.ClientRectangle);
            Assert.True(visible.Contains(bounds), $"{parent.GetType().Name} {visible} cuts off {bounds}");
            if (parent == form)
                return;
        }
    }
}
