using OpenNest.CNC.Thermal;

namespace OpenNest.Tests.CNC;

public class ThermalMaterialTests
{
    [Theory]
    [InlineData("304 Stainless")]
    [InlineData("Stainless Steel 304")]
    [InlineData("SS")]
    [InlineData("SS304")]
    [InlineData("SS 304")]
    [InlineData("SS 409")]
    [InlineData("SST")]
    [InlineData("T-304")]
    [InlineData("316L")]
    [InlineData("430")]
    [InlineData("Alloy 316")]
    [InlineData("SS4003")]
    [InlineData("AL6XN")]
    [InlineData("AL-6XN")]
    [InlineData("AL 6XN")]
    [InlineData("al6xn plate")]
    public void StainlessNames(string name) => AssertPreset(ThermalMaterial.StainlessSteel, name);

    [Theory]
    [InlineData("Aluminum")]
    [InlineData("Aluminum 5052")]
    [InlineData("5083 aluminum")]
    [InlineData("Aluminium 5083")]
    [InlineData("AL")]
    [InlineData("AL 5052")]
    [InlineData("AL5052")]
    [InlineData("AL-5083")]
    [InlineData("ALUM")]
    [InlineData("6061-T6")]
    [InlineData("3003")]
    [InlineData("Alloy 6061")]
    [InlineData("Alloy 5083")]
    [InlineData("Alloy 7075-T6")]
    [InlineData("6063ALUM")]
    [InlineData("1/8\"Aluminum")]
    public void AluminumNames(string name) => AssertPreset(ThermalMaterial.Aluminum, name);

    [Theory]
    [InlineData("Alloy Steel")]
    [InlineData("Alloy Steel 4140")]
    [InlineData("Aluminized Steel")]
    [InlineData("Steel Aluminized")]
    [InlineData("Galvalume")]
    [InlineData("SS400")]
    [InlineData("ss400 ")]
    [InlineData("SS400 1/4")]
    [InlineData("Mild Steel SS400")]
    [InlineData("A1011 SS 36")] // SS is structural steel in this grade
    [InlineData("A36")]
    [InlineData("AR400")]
    [InlineData("Galvanized")]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("-")]
    public void OtherNamesAreMildSteel(string? name) => AssertPreset(ThermalMaterial.MildSteel, name);

    private static void AssertPreset(ThermalMaterial expected, string? name) =>
        Assert.Equal(expected.Name, ThermalMaterial.ForName(name).Name);
}
