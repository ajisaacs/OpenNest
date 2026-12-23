using System.ComponentModel;

namespace OpenNest.Mcp;

/// <summary>What <c>import_bom</c> uses for one BOM row in place of what the workbook gives.</summary>
public sealed class BomRowInput
{
    [Description("Worksheet row number, as read_bom lists it")]
    public int Row { get; set; }

    [Description("Quantity, 1 or more")]
    public int? Quantity { get; set; }

    [Description("Material, with its grade when it has one, e.g. \"Mild Steel A36\"")]
    public string Material { get; set; }

    [Description("Thickness in the nests' units, greater than zero")]
    public double? Thickness { get; set; }

    [Description("Absolute path of the row's .dxf or .dwg file")]
    public string DrawingPath { get; set; }

    [Description("Leave the row out")]
    public bool Skip { get; set; }
}
