using System.Globalization;
using OpenNest.Controls;

namespace OpenNest.WinForms.Tests.Controls;

public sealed class ThicknessComboBoxTests : IDisposable
{
    private readonly CultureInfo previous = CultureInfo.CurrentCulture;

    public ThicknessComboBoxTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => CultureInfo.CurrentCulture = previous;

    [Fact]
    public void UnnamedUsedValues_ReadAsTheirShownText()
    {
        StaTestThread.Run(() =>
        {
            using var box = new ThicknessComboBox();
            box.SetUsedValues(new[] { 0.06003, 0.05984 });

            box.Text = "0.06";
            Assert.Equal(0.06, box.Value);
            box.Text = "16 ga - 0.0598";
            Assert.Equal(0.0598, box.Value);
            Assert.Equal("", box.UsedName);
        }, TimeSpan.FromSeconds(15), "The STA test did not complete.");
    }

    [Fact]
    public void NamedUsedValues_ReadByLabelOrName_ButATypedNumberStaysANumber()
    {
        StaTestThread.Run(() =>
        {
            using var box = new ThicknessComboBox();
            box.SetUsedValues(new[] { (0.135, "10 ga"), (0.118, "3") });

            Assert.Equal("10 ga - 0.135", box.Items[0]);
            box.Text = "10 ga - 0.135";
            Assert.Equal(0.135, box.Value);
            Assert.Equal("10 ga", box.UsedName);
            box.Text = "10GA ";
            Assert.Equal(0.1345, box.Value); // Not the name exactly: the standard gauge.
            box.Text = "10 GA";
            Assert.Equal(0.135, box.Value);
            box.Text = "3";
            Assert.Equal(3, box.Value);
            Assert.Equal("", box.UsedName);
        }, TimeSpan.FromSeconds(15), "The STA test did not complete.");
    }

    [Fact]
    public void ANamedLabel_ThatNoLongerReads_ShowsItsValue()
    {
        StaTestThread.Run(() =>
        {
            using var box = new ThicknessComboBox();
            box.SetUsedValues(new[] { (0.06, "16 ga SS") });
            box.Text = "16 ga SS - 0.06";

            box.SetUsedValues(Array.Empty<(double, string)>());

            Assert.True(box.IsValid);
            Assert.Equal(0.06, box.Value);
        }, TimeSpan.FromSeconds(15), "The STA test did not complete.");
    }
}
