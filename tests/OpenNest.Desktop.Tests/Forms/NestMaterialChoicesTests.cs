using System.Globalization;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests.Forms;

public sealed class NestMaterialChoicesTests : IDisposable
{
    private readonly CultureInfo previous = CultureInfo.CurrentCulture;

    public NestMaterialChoicesTests() => CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

    public void Dispose() => CultureInfo.CurrentCulture = previous;

    private static MachineConfig Laser(UnitSystem units = UnitSystem.Inches) => new()
    {
        Name = "Laser 1",
        Units = units,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel", Grade = "A36",
                Thicknesses = { new ThicknessConfig { Value = 0.25 }, new ThicknessConfig { Value = 0.1793 } },
            },
            new MaterialConfig
            {
                Name = "Mild Steel", Grade = "HR",
                Thicknesses = { new ThicknessConfig { Value = 0.135, Name = " 10 ga " }, new ThicknessConfig { Value = 0.075 } },
            },
            new MaterialConfig { Name = "Aluminum", Grade = "", Thicknesses = { new ThicknessConfig { Value = 0.125 } } },
        },
    };

    [Fact]
    public void Text_JoinsTheNameAndGrade()
    {
        Assert.Equal("Mild Steel HR", NestMaterialChoices.Text(" Mild Steel ", "HR "));
        Assert.Equal("Aluminum", NestMaterialChoices.Text("Aluminum", ""));
        Assert.Equal("", NestMaterialChoices.Text(null, null));
    }

    [Fact]
    public void Texts_ListTheMachinesMaterialsAndGrades()
    {
        var texts = NestMaterialChoices.Texts(Laser(), Laser().Materials.Append(new MaterialConfig { Name = "Brass" }),
            new[] { "Copper" });

        Assert.Equal(new[] { "Aluminum", "Mild Steel A36", "Mild Steel HR" }, texts);
    }

    [Fact]
    public void Texts_WithoutAMachine_ListEveryMachineAndThePostsOthers()
    {
        var catalog = Laser().Materials.Append(new MaterialConfig { Name = "mild steel", Grade = "hr" });

        var texts = NestMaterialChoices.Texts(null, catalog, new[] { "Copper", "MILD STEEL" });

        Assert.Equal(new[] { "Aluminum", "Copper", "Mild Steel A36", "Mild Steel HR" }, texts);
    }

    [Theory]
    [InlineData("Mild Steel HR", "Mild Steel", "HR")]
    [InlineData("  mild   steel  hr ", "Mild Steel", "HR")]
    [InlineData("Mild Steel", "Mild Steel", "")]
    [InlineData("Mild Steel A572", "Mild Steel", "A572")]
    [InlineData("Aluminum 5052", "Aluminum", "5052")]
    [InlineData("Copper C110", "Copper", "C110")]
    [InlineData("Titanium Gr 2", "Titanium Gr 2", "")]
    [InlineData("  ", "", "")]
    public void Parse_SplitsTheMaterialFromTheGrade(string text, string name, string grade)
    {
        Assert.Equal((name, grade), NestMaterialChoices.Parse(text, Laser().Materials, new[] { "Copper" }));
    }

    [Fact]
    public void Parse_PrefersTheLongestKnownName()
    {
        var catalog = new[]
        {
            new MaterialConfig { Name = "Stainless" },
            new MaterialConfig { Name = "Stainless Steel" },
        };

        Assert.Equal(("Stainless Steel", "304"), NestMaterialChoices.Parse("Stainless Steel 304", catalog, null));
        Assert.Equal(("Stainless", "304"), NestMaterialChoices.Parse("Stainless 304", catalog, null));
    }

    [Fact]
    public void MachineThicknesses_AreThoseOfTheMaterialAndGrade_InTheNestsUnits()
    {
        Assert.Equal(new[] { (0.075, ""), (0.135, "10 ga") },
            NestMaterialChoices.MachineThicknesses(Laser(), "mild steel", "hr", Units.Inches));
        // A blank grade takes the first on file, as cutting settings are found.
        Assert.Equal(new[] { 0.1793, 0.25 },
            NestMaterialChoices.MachineThicknesses(Laser(), "Mild Steel", "", Units.Inches).Select(t => t.Value));
        Assert.Equal(new[] { 0.125 * 25.4 },
            NestMaterialChoices.MachineThicknesses(Laser(), "Aluminum", null, Units.Millimeters).Select(t => t.Value));
        Assert.Empty(NestMaterialChoices.MachineThicknesses(Laser(), "Mild Steel", "A572", Units.Inches));
        Assert.Empty(NestMaterialChoices.MachineThicknesses(null, "Mild Steel", "HR", Units.Inches));
    }

    [Fact]
    public void MachineMismatch_SaysWhatTheMachineLacks()
    {
        var laser = Laser();

        Assert.Null(NestMaterialChoices.MachineMismatch(laser, "Mild Steel", "HR", 0.135, Units.Inches));
        Assert.Null(NestMaterialChoices.MachineMismatch(laser, "Mild Steel", "HR", 0.135 * 25.4, Units.Millimeters));
        Assert.Equal("Laser 1 has no Mild Steel HR in 7 ga (0.1793 in); this PC's cutting settings are used.",
            NestMaterialChoices.MachineMismatch(laser, "Mild Steel", "HR", 0.1793, Units.Inches, "7 ga"));
        Assert.Equal("Laser 1 has no Mild Steel A572; this PC's cutting settings are used.",
            NestMaterialChoices.MachineMismatch(laser, "Mild Steel", "A572", 0.25, Units.Inches));
        Assert.Equal("Laser 1 has no Copper; this PC's cutting settings are used.",
            NestMaterialChoices.MachineMismatch(laser, "Copper", "", 0.25, Units.Inches));
    }

    [Fact]
    public void MachineMismatch_IsNullWithNothingToLookFor()
    {
        Assert.Null(NestMaterialChoices.MachineMismatch(null, "Copper", "", 0.25, Units.Inches));
        Assert.Null(NestMaterialChoices.MachineMismatch(Laser(), "", "HR", 0.25, Units.Inches));
        Assert.Null(NestMaterialChoices.MachineMismatch(Laser(), "Copper", "", 0, Units.Inches));
    }
}
