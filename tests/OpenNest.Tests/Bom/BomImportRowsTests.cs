using OpenNest.IO.Bom;

namespace OpenNest.Tests.Bom;

public sealed class BomImportRowsTests : IDisposable
{
    private readonly string folder = Path.Combine(
        Path.GetTempPath(),
        "bom-rows-" + Guid.NewGuid().ToString("N")
    );

    public BomImportRowsTests()
    {
        Directory.CreateDirectory(folder);
    }

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void Build_MatchesRowsToDrawingFilesInBomOrder()
    {
        Touch("PT01.dxf");
        Touch("PT03.dwg");
        var items = new List<BomItem>
        {
            Item("PT01", qty: 2, itemNum: 1, description: "Gusset"),
            Item("PT02", qty: 3, itemNum: 2),
            Item(null, qty: 4, itemNum: 3),
            Item("PT03", qty: null, itemNum: 4),
        };

        var rows = BomImportRows.Build(items, folder);

        Assert.Equal(new[] { 1, 2, 3, 4 }, rows.Select(r => r.ItemNum ?? 0));
        Assert.Equal(
            new[]
            {
                BomRowStatus.Ready,
                BomRowStatus.NoDrawing,
                BomRowStatus.NoFileName,
                BomRowStatus.Ready,
            },
            rows.Select(r => r.Status)
        );
        Assert.Equal(new[] { true, false, false, true }, rows.Select(r => r.IsEditable));
        Assert.Equal(Path.Combine(folder, "PT01.dxf"), rows[0].DxfPath);
        Assert.Null(rows[1].DxfPath);
        Assert.Null(rows[2].DxfPath);
        Assert.Equal(Path.Combine(folder, "PT03.dwg"), rows[3].DxfPath);

        Assert.Equal("Gusset", rows[0].Description);
        Assert.Equal(2, rows[0].Qty);
        Assert.Equal(2, rows[0].BomQty);
        Assert.False(rows[0].QtyAssumed);
        Assert.Equal(1, rows[3].Qty);
        Assert.Null(rows[3].BomQty);
        Assert.True(rows[3].QtyAssumed);
        Assert.Equal("Stainless", rows[0].Material);
        Assert.Equal(0.25, rows[0].Thickness);
    }

    [Fact]
    public void Build_MatchesFileNamesIgnoringCase()
    {
        Touch("PT01.dxf");

        var rows = BomImportRows.Build(new List<BomItem> { Item("pt01") }, folder);

        Assert.Equal(BomRowStatus.Ready, rows[0].Status);
        Assert.Equal(Path.Combine(folder, "PT01.dxf"), rows[0].DxfPath);
    }

    [Fact]
    public void Build_MatchesFileNamesThatIncludeTheExtension()
    {
        Touch("PT01.dxf");
        Touch("PT02.dwg");

        var rows = BomImportRows.Build(
            new List<BomItem> { Item("PT01.dxf"), Item("PT02.DWG") },
            folder
        );

        Assert.All(rows, r => Assert.True(r.IsEditable, r.FileName));
        Assert.Equal(Path.Combine(folder, "PT01.dxf"), rows[0].DxfPath);
        Assert.Equal(Path.Combine(folder, "PT02.dwg"), rows[1].DxfPath);
    }

    [Fact]
    public void Build_RowWithoutThickness_StillFindsItsDrawing()
    {
        Touch("PT01.dxf");
        var item = Item("PT01");
        item.Thickness = null;

        var rows = BomImportRows.Build(new List<BomItem> { item }, folder);

        Assert.Equal(Path.Combine(folder, "PT01.dxf"), rows[0].DxfPath);
        Assert.True(rows[0].IsEditable);
        Assert.Equal(BomRowStatus.NeedsThickness, rows[0].Status);
    }

    [Fact]
    public void Build_RowWithoutMaterial_NeedsAMaterial()
    {
        Touch("PT01.dxf");
        var item = Item("PT01");
        item.Material = " ";

        var rows = BomImportRows.Build(new List<BomItem> { item }, folder);

        Assert.True(rows[0].IsEditable);
        Assert.Equal(BomRowStatus.NeedsMaterial, rows[0].Status);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Build_RowWithBomQuantityBelowOne_NeedsAQuantity(int bomQty)
    {
        Touch("PT01.dxf");

        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01", qty: bomQty) }, folder);

        Assert.Equal(bomQty, rows[0].Qty);
        Assert.False(rows[0].QtyAssumed);
        Assert.Equal(BomRowStatus.NeedsQuantity, rows[0].Status);
    }

    [Fact]
    public void Build_WithMissingFolder_FindsNoDrawings()
    {
        var missing = Path.Combine(folder, "missing");

        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01") }, missing);

        Assert.Equal(BomRowStatus.NoDrawing, rows[0].Status);
        Assert.False(rows[0].IsEditable);
        Assert.Null(rows[0].DxfPath);
    }

    [Fact]
    public void Build_FolderWithNoDrawingsOfItsOwn_FindsThoseOfItsSubfolders()
    {
        // As an unzipped nest package lays them out, seen from the part list's folder.
        var steel = Touch(Path.Combine("Parts", "Steel A36 - 3-8 in (0.375)", "PT01.dxf"));
        var aluminum = Touch(Path.Combine("Parts", "Aluminum - 1-4 in (0.250)", "PT02.dxf"));
        Touch(Path.Combine("Parts", "a", "too deep", "PT03.dxf"));
        // Only Parts is looked into that far: other folders' subfolders are other jobs'.
        Touch(Path.Combine("Jobs", "1001", "PT04.dxf"));
        var beside = Touch(Path.Combine("Drawings", "PT05.dxf"));

        var rows = BomImportRows.Build(
            new List<BomItem> { Item("PT01"), Item("pt02"), Item("PT03"), Item("PT04"), Item("PT05") },
            folder
        );

        Assert.Equal(new[] { steel, aluminum, null, null, beside }, rows.Select(r => r.DxfPath));
        Assert.Equal(
            new[]
            {
                BomRowStatus.Ready,
                BomRowStatus.Ready,
                BomRowStatus.NoDrawing,
                BomRowStatus.NoDrawing,
                BomRowStatus.Ready,
            },
            rows.Select(r => r.Status)
        );
        Assert.Equal(new[] { true, true, false, false, true }, rows.Select(r => r.FromSubfolder));
        Assert.Equal("3 ready, 2 no drawing found, 3 drawings from subfolders", BomImportSummary.Describe(rows));

        // A file chosen by hand is the operator's own choice, wherever it is.
        rows[0].ChooseDrawing(aluminum);
        Assert.False(rows[0].FromSubfolder);
    }

    [Fact]
    public void Build_FolderWithDrawingsOfItsOwn_LeavesItsSubfoldersAlone()
    {
        Touch("PT01.dxf");
        Touch(Path.Combine("Superseded", "PT02.dxf"));

        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01"), Item("PT02") }, folder);

        Assert.Equal(Path.Combine(folder, "PT01.dxf"), rows[0].DxfPath);
        Assert.False(rows[0].FromSubfolder);
        Assert.Equal(BomRowStatus.NoDrawing, rows[1].Status);
    }

    [Fact]
    public void Build_NameInSeveralSubfolders_IsNotGuessed()
    {
        Touch(Path.Combine("Rev A", "PT01.dxf"));
        Touch(Path.Combine("Rev B", "PT01.dxf"));
        var other = Touch(Path.Combine("Rev B", "PT02.dxf"));

        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01"), Item("PT02") }, folder);

        Assert.Null(rows[0].DxfPath);
        Assert.Equal(BomRowStatus.SeveralDrawings, rows[0].Status);
        Assert.Equal("Several drawings found", rows[0].StatusText);
        Assert.False(rows[0].IsEditable);
        Assert.Equal(other, rows[1].DxfPath);
    }

    [Fact]
    public void Build_SubfolderWithADxfAndDwgOfOneName_TakesTheDxf()
    {
        Touch(Path.Combine("Parts", "PT01.dwg"));
        var dxf = Touch(Path.Combine("Parts", "PT01.dxf"));

        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01") }, folder);

        Assert.Equal(dxf, rows[0].DxfPath);
    }

    [Fact]
    public void Build_NameAFileCannotHold_MatchesTheFileAPackageWritesForIt()
    {
        var path = Touch("1001-A01 PT02.dxf");

        var rows = BomImportRows.Build(new List<BomItem> { Item("1001/A01 PT02") }, folder);

        Assert.Equal(path, rows[0].DxfPath);
        Assert.Equal(BomRowStatus.Ready, rows[0].Status);
    }

    [Fact]
    public void Rematch_FindsTheDrawingsOfAnotherFolder_KeepingEditsAndChosenFiles()
    {
        Touch("PT01.dxf");
        var rows = BomImportRows.Build(new List<BomItem> { Item("PT01"), Item("PT02"), Item("PT03") }, folder);
        rows[0].Material = "Aluminum";
        rows[1].ChooseDrawing(@"C:\elsewhere\PT02 rev B.dxf");
        var other = Path.Combine(folder, "other");
        var moved = Touch(Path.Combine("other", "PT03.dxf"));

        BomImportRows.Rematch(rows, other);

        Assert.Null(rows[0].DxfPath);
        Assert.Equal("Aluminum", rows[0].Material);
        Assert.Equal(@"C:\elsewhere\PT02 rev B.dxf", rows[1].DxfPath);
        Assert.Equal(moved, rows[2].DxfPath);
        Assert.Equal(
            new[] { BomRowStatus.NoDrawing, BomRowStatus.Ready, BomRowStatus.Ready },
            rows.Select(r => r.Status)
        );
    }

    [Theory]
    [InlineData("Frame A BOM.xlsx", "Frame A")]
    [InlineData("Frame A bom.xlsx", "Frame A")]
    [InlineData("RFQ1211 Part List.xlsx", "RFQ1211")]
    [InlineData("Frame A.xlsx", "Frame A")]
    [InlineData("BOM.xlsx", "BOM")]
    [InlineData(null, "")]
    public void JobName_IsTheFileNameWithoutItsEnding(string? path, string expected)
    {
        Assert.Equal(expected, BomImportRows.JobName(path!));
    }

    [Fact]
    public void JobName_LeavesOutTheFolder()
    {
        // Built for the platform: a backslash separates folders only on Windows.
        Assert.Equal("Frame A", BomImportRows.JobName(Path.Combine(folder, "jobs", "Frame A BOM.xlsx")));
    }

    private string Touch(string name)
    {
        var path = Path.Combine(folder, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        return path;
    }

    private static BomItem Item(
        string? fileName,
        int? qty = 1,
        int? itemNum = null,
        string? description = null
    ) =>
        new()
        {
            ItemNum = itemNum,
            FileName = fileName,
            Qty = qty,
            Description = description,
            Material = "Stainless",
            Thickness = 0.25,
        };
}
