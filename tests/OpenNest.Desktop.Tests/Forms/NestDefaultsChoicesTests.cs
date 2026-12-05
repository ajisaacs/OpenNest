using OpenNest.CommonLines;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests.Forms;

public class NestDefaultsChoicesTests
{
    [Theory]
    [InlineData(CommonLineUsage.Off, 0)]
    [InlineData(CommonLineUsage.WhenItAddsParts, 1)]
    [InlineData(CommonLineUsage.Whenever, 2)]
    public void CommonLineUsages_MapBothWays(CommonLineUsage usage, int index)
    {
        Assert.Equal(index, NestDefaultsChoices.CommonLineIndex(usage));
        Assert.Equal(usage, NestDefaultsChoices.CommonLineAt(index));
    }

    [Fact]
    public void CommonLineAt_NoneSelected_IsOff()
    {
        Assert.Equal(CommonLineUsage.Off, NestDefaultsChoices.CommonLineAt(-1));
        Assert.Equal(["Off", "When it adds parts", "Whenever available"],
            NestDefaultsChoices.CommonLineUsages.Select(c => c.Text));
    }

    [Fact]
    public void SortedMachines_AreByName_AndTheSavedChoiceStaysWithoutAny()
    {
        var b = new MachineConfig { Name = "beta" };
        var a = new MachineConfig { Name = "Alpha" };

        Assert.Equal([a, b], NestDefaultsChoices.SortedMachines([b, a]));
        var saved = Guid.NewGuid();
        Assert.Equal(saved, NestDefaultsChoices.MachineIdToSave(null, saved));
        Assert.Equal(a.Id, NestDefaultsChoices.MachineIdToSave(a, saved));
    }

    [Theory]
    [InlineData(5, 5)]
    [InlineData(-1, 0.001)]
    [InlineData(2e6, 1e6)]
    [InlineData(double.NaN, 0.001)]
    [InlineData(double.PositiveInfinity, 0.001)]
    public void Clamp_ShowsAValueInTheBoxRange(double value, double expected) =>
        Assert.Equal(expected, NestDefaultsChoices.Clamp(value, NestDefaultsChoices.SizeMinimum, NestDefaultsChoices.Maximum));
}
