using ACadSharp;
using ACadSharp.IO;
using ACadSharp.Objects;
using ACadSharp.Tables;
using CSMath;
using CadLine = ACadSharp.Entities.Line;

namespace OpenNest.IO.Tests;

/// <summary>
/// Writes a DXF drawn entirely in a paper-space layout, with nothing in model space: a
/// rectangle in the layout <see cref="LayoutName"/>. Linked into each front end's suite.
/// </summary>
internal static class LayoutOnlyDxf
{
    public const string LayoutName = "Sheet2";

    /// <summary>The note import gives the file.</summary>
    public const string Note = "Read from the layout \"Sheet2\": model space is empty.";

    /// <summary>Writes the file and returns <paramref name="path"/>.</summary>
    public static string Write(string path, double width, double height)
    {
        var doc = new CadDocument();
        var layout = new Layout(LayoutName, "*Paper_Space0");
        doc.Layouts.Add(layout);
        AddRectangle(layout.AssociatedBlock, width, height);
        DxfWriter.Write(path, doc, false);
        return path;
    }

    /// <summary>Writes the same rectangle in model space, as drawings usually are.</summary>
    public static string WriteInModelSpace(string path, double width, double height)
    {
        var doc = new CadDocument();
        AddRectangle(doc.ModelSpace, width, height);
        DxfWriter.Write(path, doc, false);
        return path;
    }

    private static void AddRectangle(BlockRecord block, double width, double height)
    {
        var corners = new[]
        {
            new XYZ(0, 0, 0),
            new XYZ(width, 0, 0),
            new XYZ(width, height, 0),
            new XYZ(0, height, 0),
        };
        for (var i = 0; i < corners.Length; i++)
            block.Entities.Add(new CadLine(corners[i], corners[(i + 1) % corners.Length]));
    }
}
