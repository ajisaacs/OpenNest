using OpenNest.Data;

namespace OpenNest.Tests.Data;

public class BomMaterialTests
{
    private static readonly MaterialConfig[] Catalog =
    [
        new() { Name = "Steel", Grade = "A36" },
        new() { Name = "Steel", Grade = "A572" },
        new() { Name = "Stainless", Grade = "" },
        new() { Name = "Aluminum 5052", Grade = "H32" },
    ];

    [Theory]
    [InlineData("Steel A36", "Steel", "A36")]
    [InlineData("  steel   a572 ", "Steel", "A572")]
    [InlineData("Aluminum 5052 H32", "Aluminum 5052", "H32")]
    public void Resolve_SplitsANameAndGradeOnFile(string text, string name, string grade)
    {
        var material = BomMaterial.Resolve(text, Catalog);

        Assert.Equal(name, material.Name);
        Assert.Equal(grade, material.Grade);
    }

    [Theory]
    [InlineData("Steel")]
    [InlineData("Stainless")]
    [InlineData("Aluminum 5052")]
    [InlineData("Steel A514")]
    [InlineData("Brass")]
    [InlineData("")]
    public void Resolve_KeepsAnyOtherTextAsTheName(string text)
    {
        var material = BomMaterial.Resolve(text, Catalog);

        Assert.Equal(text, material.Name);
        Assert.Null(material.Grade);
    }

    [Fact]
    public void Resolve_WithNothingOnFile_KeepsTheTextTrimmed()
    {
        Assert.Equal("Steel A36", BomMaterial.Resolve(" Steel A36 ", null).Name);
        Assert.Equal("", BomMaterial.Resolve(null, null).Name);
    }

    [Fact]
    public void Names_ListEachNameAloneAndWithItsGrades_Once()
    {
        Assert.Equal(
            ["Steel", "Steel A36", "Steel A572", "Stainless", "Aluminum 5052", "Aluminum 5052 H32"],
            BomMaterial.Names(Catalog));
    }
}
