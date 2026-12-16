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

    [Fact]
    public void MaterialNames_ListEachNameOnce_WithoutGrades()
    {
        Assert.Equal(["Steel", "Stainless", "Aluminum 5052"], BomMaterial.MaterialNames(Catalog));
        Assert.Empty(BomMaterial.MaterialNames(null));
    }

    [Theory]
    [InlineData("Steel", new[] { "A36", "A572" })]
    // The grade a row already names does not narrow the choice.
    [InlineData("steel a572", new[] { "A36", "A572" })]
    [InlineData("Aluminum 5052", new[] { "H32" })]
    [InlineData("Stainless", new string[0])]
    [InlineData("Brass", new string[0])]
    [InlineData("", new string[0])]
    public void Grades_AreThoseOnFileForTheMaterial(string text, string[] grades)
    {
        Assert.Equal(grades, BomMaterial.Grades(text, Catalog));
    }

    [Fact]
    public void Grades_LeaveOutOneThatWouldSpellAnotherMaterialsName()
    {
        MaterialConfig[] catalog =
        [
            new() { Name = "Aluminum", Grade = "5052" },
            new() { Name = "Aluminum", Grade = "6061" },
            new() { Name = "Aluminum 5052", Grade = "H32" },
        ];

        // "Aluminum 5052" in a BOM cell is the material of that name, so it cannot be offered as a grade.
        Assert.Equal(["6061"], BomMaterial.Grades("Aluminum", catalog));
        Assert.Equal(["H32"], BomMaterial.Grades("Aluminum 5052", catalog));
        Assert.All(
            BomMaterial.Grades("Aluminum", catalog),
            grade => Assert.Equal(
                ("Aluminum", grade),
                (BomMaterial.Resolve(BomMaterial.WithGrade("Aluminum", grade, catalog), catalog).Name,
                    BomMaterial.Resolve(BomMaterial.WithGrade("Aluminum", grade, catalog), catalog).Grade)));
    }

    [Theory]
    [InlineData("Steel", "A572", "Steel A572")]
    [InlineData("Steel A36", "A572", "Steel A572")]
    [InlineData("Steel A36", " ", "Steel")]
    [InlineData("Brass", "C260", "Brass C260")]
    public void WithGrade_ReplacesTheGradeTheTextNames(string text, string grade, string expected)
    {
        var material = BomMaterial.WithGrade(text, grade, Catalog);

        Assert.Equal(expected, material);
        // What it writes reads back as that name and grade when they are on file.
        if (text.StartsWith("Steel") && !string.IsNullOrWhiteSpace(grade))
            Assert.Equal(("Steel", grade), (BomMaterial.Resolve(material, Catalog).Name, BomMaterial.Resolve(material, Catalog).Grade));
    }

    [Fact]
    public void Thicknesses_AreTheMaterialsOwn_AscendingOnce_OrAllOnFileWhenItHasNone()
    {
        MachineConfig[] machines =
        [
            new()
            {
                Materials =
                [
                    new() { Name = "Steel", Grade = "A36", Thicknesses = [new() { Value = 0.5 }, new() { Value = 0.25 }] },
                    new() { Name = "Steel", Grade = "A572", Thicknesses = [new() { Value = 0.25 }, new() { Value = 0.375 }] },
                ],
            },
            new()
            {
                Materials =
                [
                    new() { Name = "Stainless", Grade = "304", Thicknesses = [new() { Value = 0.06 }, new() { Value = 0 }] },
                    new() { Name = "Brass" },
                ],
            },
        ];

        Assert.Equal([0.25, 0.5], BomMaterial.Thicknesses(["Steel A36"], machines, Units.Inches));
        // A material without a grade takes every grade's.
        Assert.Equal([0.25, 0.375, 0.5], BomMaterial.Thicknesses(["steel"], machines, Units.Inches));
        Assert.Equal([0.06, 0.25, 0.5], BomMaterial.Thicknesses(["Steel A36", "Stainless"], machines, Units.Inches));
        // Nothing on file for the rows' materials: everything on file is offered.
        Assert.Equal([0.06, 0.25, 0.375, 0.5], BomMaterial.Thicknesses(["Brass", "", null], machines, Units.Inches));
        Assert.Equal([0.06, 0.25, 0.375, 0.5], BomMaterial.Thicknesses(null, machines, Units.Inches));
        Assert.Empty(BomMaterial.Thicknesses(["Steel"], null, Units.Inches));
    }

    [Fact]
    public void Thicknesses_AreInTheUnitsAsked_WhateverUnitsAMachineIsSetUpIn()
    {
        MachineConfig[] machines =
        [
            new()
            {
                Units = UnitSystem.Inches,
                Materials = [new() { Name = "Steel", Grade = "A36", Thicknesses = [new() { Value = 0.25 }] }],
            },
            new()
            {
                Units = UnitSystem.Millimeters,
                // 6.35 mm is the inch machine's 1/4 sheet; 6 mm is its own.
                Materials = [new() { Name = "Steel", Grade = "A36", Thicknesses = [new() { Value = 6.35 }, new() { Value = 6 }] }],
            },
        ];

        var inches = BomMaterial.Thicknesses(["Steel A36"], machines, Units.Inches);
        Assert.Equal(2, inches.Count);
        Assert.Equal(6 / 25.4, inches[0], precision: 9);
        Assert.Equal(0.25, inches[1], precision: 9);
        // What is picked finds the machine's settings again.
        Assert.All(inches, value => Assert.Contains(
            machines,
            machine => MachineCuttingDefaults.Find(machine, "Steel", "A36", value, Units.Inches) != null));

        var millimeters = BomMaterial.Thicknesses(["Steel A36"], machines, Units.Millimeters);
        Assert.Equal(2, millimeters.Count);
        Assert.Equal(6, millimeters[0], precision: 9);
        Assert.Equal(6.35, millimeters[1], precision: 9);
    }
}
