using System.Windows.Forms;
using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

/// <summary>Calculate Cut Time's window: the summary, then the breakdown, plate and part tables.</summary>
public class TimingFormTests
{
    [Fact]
    public void ShowsTheSummaryAndEveryTable() => StaTestThread.Run(() =>
    {
        var nest = UndoTestEnv.BuildNest();
        var report = CutTimeReport.ForNest(nest, CutParameters.Default);
        using var form = new TimingForm();
        form.SetReport(report);
        form.Show();

        var tabs = Control<TabControl>(form, "tabs");
        Assert.Equal(["Summary", "Breakdown", "Plates", "Parts"], tabs.TabPages.Cast<TabPage>().Select(p => p.Text));
        Assert.Equal(report.BreakdownRows.Count, Control<ListView>(form, "breakdownList").Items.Count);
        Assert.Equal(report.PlateRows.Count, Control<ListView>(form, "platesList").Items.Count);
        Assert.Equal(report.PartRows.Count, Control<ListView>(form, "partsList").Items.Count);
        Assert.True(report.PartRows.Count > 0);

        var copy = Control<Button>(form, "copyButton");
        Assert.False(copy.Enabled);
        tabs.SelectedIndex = 3;
        Assert.True(copy.Enabled);
    }, TimeSpan.FromMinutes(1), "The timing window test did not complete.");

    private static T Control<T>(Form form, string name) where T : Control =>
        Assert.IsType<T>(form.Controls.Find(name, true).Single());
}
