using OpenNest.Forms;

namespace OpenNest.WinForms.Tests.Forms;

public sealed class SaveFileTypesTests
{
    private const string Filter = "DXF 2018 (*.dxf)|*.dxf|DXF 2004 (*.dxf)|*.dxf|SVG (*.svg)|*.svg";

    [Theory]
    [InlineData("DXF 2018 (*.dxf)", 1)]
    [InlineData("DXF 2004 (*.dxf)", 2)]
    [InlineData("SVG (*.svg)", 3)]
    public void IndexOf_FindsTheRememberedLabel(string label, int expected) =>
        Assert.Equal(expected, SaveFileTypes.IndexOf(Filter, label, 2));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("DXF 2013 (*.dxf)")]
    [InlineData("*.dxf")]
    public void IndexOf_FallsBackWhenNothingOrAnUnlistedTypeIsRemembered(string label) =>
        Assert.Equal(2, SaveFileTypes.IndexOf(Filter, label, 2));

    [Theory]
    [InlineData(1, "DXF 2018 (*.dxf)")]
    [InlineData(3, "SVG (*.svg)")]
    [InlineData(0, null)]
    [InlineData(4, null)]
    public void LabelAt_ReadsTheChosenType(int index, string expected) =>
        Assert.Equal(expected, SaveFileTypes.LabelAt(Filter, index));
}
