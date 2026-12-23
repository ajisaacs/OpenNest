using ClosedXML.Excel;
using OpenNest.IO;
using OpenNest.Shapes;

namespace OpenNest.FrontEnd.Tests;

/// <summary>A BOM workbook and its made-up drawings in a temporary folder.</summary>
internal sealed class McpBomFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "opennest-mcp-bom-" + Guid.NewGuid());

    public McpBomFolder() => Directory.CreateDirectory(Path);

    public void Dispose() => Directory.Delete(Path, true);

    public string BomPath => File("1001-88R BOM.xlsx");

    public string File(string name) => System.IO.Path.Combine(Path, name);

    /// <summary>Writes a rectangle, <paramref name="length"/> by 2, as <c>name.dxf</c>.</summary>
    public string Drawing(string name, double length = 4)
    {
        var path = File(name + ".dxf");
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        CadExporter.ExportDrawing(path, new RectangleShape { Name = "part", Length = length, Width = 2 }.GetDrawing(), Units.Inches);
        return path;
    }

    /// <summary>Writes the BOM; its first row is worksheet row 2.</summary>
    public string Bom(params (string? Name, object? Quantity, string? Material, object? Thickness)[] rows)
    {
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Parts");
        var headers = new[] { "File Name", "Qty", "Material", "Thickness" };
        for (var i = 0; i < headers.Length; i++)
            sheet.Cell(1, i + 1).Value = headers[i];
        for (var i = 0; i < rows.Length; i++)
        {
            var (name, quantity, material, thickness) = rows[i];
            sheet.Cell(i + 2, 1).Value = name;
            sheet.Cell(i + 2, 2).Value = XLCellValue.FromObject(quantity);
            sheet.Cell(i + 2, 3).Value = material;
            sheet.Cell(i + 2, 4).Value = XLCellValue.FromObject(thickness);
        }
        workbook.SaveAs(BomPath);
        return BomPath;
    }
}
