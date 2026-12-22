using OpenNest.Data;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Forms;

public class NestInfoValuesTests
{
    private static Nest InfoNest()
    {
        var nest = TestNests.OneSquare();
        nest.Name = "N-1";
        nest.Customer = "Acme";
        nest.JobNumber = "1001-88R";
        nest.Notes = "rush";
        nest.Thickness = 0.25;
        nest.ThicknessName = "1/4\"";
        nest.CutProcess = "130/1";
        nest.Material = new Material("Steel", "A36");
        nest.Status = NestStatus.ToBeCut;
        nest.MadeBy = "someone";
        nest.Units = Units.Inches;
        nest.PlateDefaults.Size = new Size(60, 120);
        nest.PlateDefaults.PartSpacing = 0.5;
        nest.PlateDefaults.EdgeSpacing = new Spacing(1, 2, 3, 4);
        nest.PlateDefaults.Quadrant = 3;
        return nest;
    }

    [Fact]
    public void FromNest_ThenApplyTo_RoundTripsEveryField()
    {
        var source = InfoNest();
        var values = NestInfoValues.FromNest(source);

        Assert.Equal("60x120", values.SizeText.Replace(" ", ""));
        Assert.Equal(1, values.LeftSpacing);
        Assert.Equal(2, values.BottomSpacing);
        Assert.Equal(3, values.RightSpacing);
        Assert.Equal(4, values.TopSpacing);

        var target = new Nest();
        values.ApplyTo(target);

        Assert.Equal("N-1", target.Name);
        Assert.Equal("Acme", target.Customer);
        Assert.Equal("1001-88R", target.JobNumber);
        Assert.Equal("rush", target.Notes);
        Assert.Equal(0.25, target.Thickness);
        Assert.Equal("1/4\"", target.ThicknessName);
        Assert.Equal("130/1", target.CutProcess);
        Assert.Equal("Steel", target.Material.Name);
        Assert.Equal("A36", target.Material.Grade);
        Assert.Equal(NestStatus.ToBeCut, target.Status);
        Assert.Equal("someone", target.MadeBy);
        Assert.Equal(new Size(60, 120), target.PlateDefaults.Size);
        Assert.Equal(0.5, target.PlateDefaults.PartSpacing);
        Assert.Equal(new[] { 1.0, 2, 3, 4 }, new[]
        {
            target.PlateDefaults.EdgeSpacing.Left, target.PlateDefaults.EdgeSpacing.Bottom,
            target.PlateDefaults.EdgeSpacing.Right, target.PlateDefaults.EdgeSpacing.Top,
        });
        Assert.Equal(3, target.PlateDefaults.Quadrant);
    }

    [Theory]
    [InlineData("N", true, "48x96", 1, 1, true)]
    [InlineData("  ", true, "48x96", 1, 1, false)]
    [InlineData("N", false, "48x96", 1, 1, false)]
    [InlineData("N", true, "not a size", 1, 1, false)]
    [InlineData("N", true, "48x96", 48, 48, false)] // left + right must stay under the length
    [InlineData("N", true, "48x96", 24, 0, true)]
    public void CanApply_FollowsTheWinFormsDoneButton(string name, bool thicknessValid, string size,
        double left, double right, bool expected)
    {
        var values = new NestInfoValues { Name = name, SizeText = size, LeftSpacing = left, RightSpacing = right };

        Assert.Equal(expected, values.CanApply(thicknessValid));
    }

    [Fact]
    public void CanApply_TopAndBottomMustLeaveRoomAcrossTheWidth()
    {
        var values = new NestInfoValues { Name = "N", SizeText = "48x96", TopSpacing = 24, BottomSpacing = 24 };

        Assert.False(values.CanApply(true));
        Assert.True((values with { BottomSpacing = 23 }).CanApply(true));
    }

    [Theory]
    [InlineData("someone", "someone", null)]
    [InlineData("someone", " someone ", null)]
    [InlineData("someone", "other ", "other")]
    [InlineData("someone", "", "")]
    public void MadeByToRemember_OnlyAChangedAuthor(string shown, string typed, string expected) =>
        Assert.Equal(expected, NestInfoValues.MadeByToRemember(shown, typed));

    [Fact]
    public void UndoableKey_IgnoresTheIdentityFields()
    {
        var nest = InfoNest();
        var before = NestInfoValues.UndoableKey(nest);

        nest.Name = "renamed";
        nest.Status = NestStatus.HasBeenCut;
        nest.MadeBy = "other";
        Assert.Equal(before, NestInfoValues.UndoableKey(nest));

        nest.Customer = "Other";
        Assert.NotEqual(before, NestInfoValues.UndoableKey(nest));
    }

    [Fact]
    public void UndoableKey_RecordsAProcessChange()
    {
        var nest = InfoNest();
        var before = NestInfoValues.UndoableKey(nest);

        (NestInfoValues.FromNest(nest) with { CutProcess = "" }).ApplyTo(nest);

        Assert.NotEqual(before, NestInfoValues.UndoableKey(nest));
    }

    [Fact]
    public void DefaultSheetCost_RoundTripsAndIsUndoable()
    {
        var nest = InfoNest();
        nest.PlateDefaults.Cost = 80;
        var values = NestInfoValues.FromNest(nest);
        Assert.Equal(80, values.DefaultSheetCost);

        var target = new Nest();
        values.ApplyTo(target);
        Assert.Equal(80, target.PlateDefaults.Cost);

        var before = NestInfoValues.UndoableKey(nest);
        (values with { DefaultSheetCost = null }).ApplyTo(nest);
        Assert.Null(nest.PlateDefaults.Cost);
        Assert.NotEqual(before, NestInfoValues.UndoableKey(nest));
    }

    [Fact]
    public void UndoableKey_RecordsAJobNumberEdit()
    {
        var nest = InfoNest();
        var before = NestInfoValues.UndoableKey(nest);

        nest.JobNumber = "1002-02";

        Assert.NotEqual(before, NestInfoValues.UndoableKey(nest));
    }

    [Fact]
    public void UndoableKey_RecordsAThicknessNameEdit()
    {
        var nest = InfoNest();
        var before = NestInfoValues.UndoableKey(nest);

        nest.ThicknessName = "3 ga";

        Assert.NotEqual(before, NestInfoValues.UndoableKey(nest));
    }

    [Fact]
    public void MaterialNames_MergeThePostsAndTheCatalogOncePerName()
    {
        var catalog = new[]
        {
            new MaterialConfig { Name = "steel", Grade = "A36" },
            new MaterialConfig { Name = "Aluminum", Grade = "5052" },
            new MaterialConfig { Name = " " },
        };

        var names = NestInfoValues.MaterialNames(["Steel", "Brass"], catalog);

        Assert.Equal(["Aluminum", "Brass", "Steel"], names);
    }

    [Fact]
    public void Grades_AreTheMaterialsOnFile_AndANewMaterialClearsAGradeItLacks()
    {
        var catalog = new[]
        {
            new MaterialConfig { Name = "Steel", Grade = "A36" },
            new MaterialConfig { Name = "Steel", Grade = "a36" },
            new MaterialConfig { Name = "Steel", Grade = "1018" },
            new MaterialConfig { Name = "Aluminum", Grade = "5052" },
        };

        var steel = NestInfoValues.Grades(catalog, "steel");
        Assert.Equal(["1018", "A36"], steel);

        var aluminum = NestInfoValues.Grades(catalog, "Aluminum");
        var steelKey = SharedListNames.Key("Steel");
        Assert.Equal("", NestInfoValues.GradeAfterMaterialChange(steelKey, "Aluminum", "A36", aluminum));
        Assert.Equal("5052", NestInfoValues.GradeAfterMaterialChange(steelKey, "Aluminum", "5052", aluminum));
        // The same material keeps a typed grade that is not on file.
        Assert.Equal("Custom", NestInfoValues.GradeAfterMaterialChange(steelKey, "Steel", "Custom", steel));
    }
}
