using ClosedXML.Excel;
using OpenNest.IO.Bom;

namespace OpenNest.IO.Tests;

public sealed class BomReaderTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"opennest-bom-reader-{Guid.NewGuid():N}");

    public BomReaderTests() => Directory.CreateDirectory(folder);

    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void ReadsThePartsSheetByItsHeaders()
    {
        var path = Write(book =>
        {
            Sheet(book, "Notes", ["File Name"], ["Not this sheet"]);
            Sheet(book, "Parts",
                ["Item #", " file name ", "Qty", "Description", "Material", "Thickness"],
                [1, "PT01", 2, "Gusset", "Stainless", 0.25],
                [2, "PT02.dxf", "", "", "", ""]);
        });

        var items = Read(path);

        Assert.Equal(2, items.Count);
        Assert.Equal(1, items[0].ItemNum);
        Assert.Equal("PT01", items[0].FileName);
        Assert.Equal(2, items[0].Qty);
        Assert.Equal("Gusset", items[0].Description);
        Assert.Equal("Stainless", items[0].Material);
        Assert.Equal(0.25, items[0].Thickness);
        Assert.Equal("PT02.dxf", items[1].FileName);
        Assert.Null(items[1].Qty);
        Assert.Null(items[1].Material);
        Assert.Null(items[1].Thickness);
    }

    [Fact]
    public void ReadsAPackagePartList_WhoseSheetIsNamedAfterThePackage()
    {
        var path = Write(book => Sheet(book, "RFQ1211",
            ["Part Name", "Qty", "Material", "Thickness"],
            ["RFQ1211-01", 4, "Steel A36", "0.375\" (3/8)"],
            ["RFQ1211-02", 1, "Stainless 304", "0.06\" (16GA)"],
            ["RFQ1211-03", 2, "Aluminum", "6 mm"],
            ["RFQ1211-04", 2, "Aluminum", "not set"]));

        var items = Read(path);

        Assert.Equal(["RFQ1211-01", "RFQ1211-02", "RFQ1211-03", "RFQ1211-04"], items.Select(i => i.FileName));
        Assert.Equal(["RFQ1211-01", "RFQ1211-02", "RFQ1211-03", "RFQ1211-04"], items.Select(i => i.PartName));
        Assert.Equal([4, 1, 2, 2], items.Select(i => i.Qty ?? 0));
        Assert.Equal("Steel A36", items[0].Material);
        Assert.Equal([0.375, 0.06, 6, null], items.Select(i => i.Thickness));
    }

    [Fact]
    public void AFileNameColumnWinsOverPartName()
    {
        var path = Write(book => Sheet(book, "Parts",
            ["Part Name", "File Name"],
            ["Gusset", "PT01"],
            ["Purchased bolt", ""]));

        var items = Read(path);

        Assert.Equal(["PT01", null], items.Select(i => i.FileName));
        Assert.Equal(["Gusset", "Purchased bolt"], items.Select(i => i.PartName));
    }

    [Fact]
    public void LeavesOutRowsWithNothingInAnyKnownColumn()
    {
        var path = Write(book =>
        {
            var sheet = Sheet(book, "Parts", ["File Name", "Qty", "Checked By"], ["PT01", 1, ""], ["", "", "initials"], ["PT02", 2, ""]);
            sheet.Cell(9, 3).Value = "a stray note";
        });

        Assert.Equal(["PT01", "PT02"], Read(path).Select(i => i.FileName));
    }

    [Fact]
    public void RefusesAWorkbookWithNoFileOrPartNameColumn()
    {
        var path = Write(book => Sheet(book, "Parts", ["Description", "Qty"], ["Gusset", 2]));

        var error = Assert.Throws<InvalidOperationException>(() => Read(path));

        Assert.Contains("'File Name' or 'Part Name'", error.Message);
    }

    [Fact]
    public void ReadsThicknessText_WithAPointAsItsDecimalMark_WhereAPointGroupsThousands()
    {
        var path = Write(book => Sheet(book, "Parts",
            ["File Name", "Thickness"],
            ["PT01", "0.375"],
            ["PT02", "0,25"],
            ["PT03", 0.5],
            ["PT04", "16GA"]));
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("de-DE");
        try
        {
            Assert.Equal(new double?[] { 0.375, 0.25, 0.5, null }, Read(path).Select(i => i.Thickness));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("12 EA", null)]
    [InlineData(2.9, null)]
    [InlineData("2.9", null)]
    [InlineData("two", null)]
    [InlineData("1,20", null)]
    [InlineData("1.200", null)]
    [InlineData("99999999999", null)]
    [InlineData(3e10, null)]
    [InlineData(true, null)]
    [InlineData("1,200", 1200)]
    [InlineData("1,234,567", 1234567)]
    [InlineData(" 12 ", 12)]
    [InlineData(12.0, 12)]
    [InlineData(0, 0)]
    [InlineData("-3", -3)]
    [InlineData("  ", null)]
    public void ReadsAQuantity_OnlyWhenItIsAWholeNumber(object value, int? expected)
    {
        var path = Write(book => Sheet(book, "Parts", ["File Name", "Qty"], ["PT01", value]));
        var before = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("en-US");
        try
        {
            var item = Assert.Single(Read(path));
            Assert.Equal(expected, item.Qty);
            // What was not read is kept as the BOM has it, except a blank.
            var blank = value is string text && string.IsNullOrWhiteSpace(text);
            Assert.Equal(expected == null && !blank, item.UnreadQty != null);
            if (value is "12 EA")
                Assert.Equal("12 EA", item.UnreadQty);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    [Fact]
    public void ReadsAWorkbookAnotherProgramHasOpen()
    {
        var path = Write(book => Sheet(book, "Parts", ["File Name"], ["PT01"]));

        // As a spreadsheet program holds a workbook it is editing.
        using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);

        Assert.Equal("PT01", Assert.Single(Read(path)).FileName);
    }

    private static List<BomItem> Read(string path)
    {
        using var reader = new BomReader(path);
        return reader.GetItems();
    }

    private string Write(Action<XLWorkbook> fill)
    {
        var path = Path.Combine(folder, $"{Guid.NewGuid():N}.xlsx");
        using var book = new XLWorkbook();
        fill(book);
        book.SaveAs(path);
        return path;
    }

    private static IXLWorksheet Sheet(XLWorkbook book, string name, object[] headers, params object[][] rows)
    {
        var sheet = book.Worksheets.Add(name);
        var all = rows.Prepend(headers).ToList();
        for (var row = 0; row < all.Count; row++)
        {
            for (var column = 0; column < all[row].Length; column++)
                sheet.Cell(row + 1, column + 1).Value = XLCellValue.FromObject(all[row][column]);
        }
        return sheet;
    }
}
