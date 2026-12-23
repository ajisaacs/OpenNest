using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;
using OpenNest.IO.Bom;

namespace OpenNest.Desktop;

/// <summary>
/// A BOM's drawings as <see cref="DrawingSetImport"/> takes them, for the desktop's Import BOM to a
/// set and the MCP server.
/// </summary>
public static class BomSetItems
{
    /// <remarks>
    /// The BOM's whole material text is stored as the material's name, with no grade: the library
    /// matches drawings by both, so every import must store it alike to find the ones before it.
    /// </remarks>
    /// <param name="units">Units new library drawings are packaged in.</param>
    /// <param name="cutType">Cut type of new library drawings, and part of each drawing's identity.</param>
    public static List<DrawingSetImportItem> From(
        BomSetDrawings drawings,
        string customer,
        Units units,
        CutType cutType,
        string savedBy)
    {
        ArgumentNullException.ThrowIfNull(drawings);
        return drawings.Drawings.Select(drawing =>
            new DrawingSetImportItem(drawing.Label, new DrawingLibraryRecord
            {
                Name = drawing.Name,
                Customer = customer,
                MaterialName = drawing.Material,
                Thickness = drawing.Thickness,
                Units = units,
                CutType = cutType,
                Settings = DrawingNestingSettings.FromDrawing(drawing.Drawing),
                SavedBy = savedBy,
            }, drawing.Package, drawing.Quantity)
            { Drawing = drawing.Drawing }).ToList();
    }

    /// <summary>The notes a set imported from the BOM file <paramref name="bomName"/> gets.</summary>
    public static string Notes(string bomName) =>
        string.IsNullOrEmpty(bomName) ? "" : $"Imported from BOM {bomName}.";
}
