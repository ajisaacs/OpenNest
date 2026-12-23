using System;
using System.Collections.Generic;
using System.IO;

namespace OpenNest.IO.Bom;

/// <summary>
/// Builds the import dialog's part rows from the BOM items and the drawing
/// folder.
/// </summary>
public static class BomImportRows
{
    /// <summary>
    /// Returns one row per BOM item, in BOM order. Every row with a file
    /// name gets the drawing it matches in <paramref name="dxfFolder"/>
    /// (or, when that folder holds no drawings itself, in its subfolders),
    /// whether or not its material and thickness are filled in. A blank
    /// BOM quantity becomes 1, marked as assumed; one that is not a whole number stays without one.
    /// </summary>
    public static List<BomPartRow> Build(List<BomItem> items, string dxfFolder)
    {
        var index = DrawingFileIndex.Load(dxfFolder);
        var rows = new List<BomPartRow>();

        foreach (var item in items)
        {
            var blankQty = item.Qty == null && item.UnreadQty == null;
            var row = new BomPartRow
            {
                SheetRow = item.SheetRow,
                ItemNum = item.ItemNum,
                FileName = item.FileName,
                BomQty = item.Qty,
                UnreadQty = item.UnreadQty,
                Qty = item.Qty ?? (blankQty ? 1 : null),
                QtyAssumed = blankQty,
                Description = item.Description,
                Material = item.Material,
                Thickness = item.Thickness,
            };
            Match(row, index);
            rows.Add(row);
        }

        return rows;
    }

    /// <summary>
    /// Matches <paramref name="rows"/> to the drawings of another folder, keeping what the
    /// operator typed in them and the drawing files chosen by hand.
    /// </summary>
    public static void Rematch(IEnumerable<BomPartRow> rows, string dxfFolder)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var index = DrawingFileIndex.Load(dxfFolder);
        foreach (var row in rows)
        {
            if (!row.DrawingChosen)
                Match(row, index);
        }
    }

    private static void Match(BomPartRow row, DrawingFileIndex index)
    {
        var named = !string.IsNullOrWhiteSpace(row.FileName);
        row.SeveralDrawings = named && index.HasSeveral(row.FileName);
        var path = named ? index.Find(row.FileName) : null;
        row.FromSubfolder = path != null && index.FromSubfolders;
        row.DxfPath = path;
    }

    /// <summary>
    /// The job a BOM file is for: its file name without the extension or a trailing
    /// " BOM" ("Frame A BOM.xlsx" is "Frame A") or, for a nest package's part list,
    /// " Part List".
    /// </summary>
    public static string JobName(string bomPath)
    {
        var name = Path.GetFileNameWithoutExtension(bomPath ?? "");
        foreach (var ending in new[] { " BOM", " Part List" })
        {
            if (name.EndsWith(ending, StringComparison.OrdinalIgnoreCase))
                return name.Substring(0, name.Length - ending.Length).TrimEnd();
        }
        return name;
    }
}
