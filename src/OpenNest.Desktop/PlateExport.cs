using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ACadSharp;
using OpenNest.IO;
using OpenNest.Math;

namespace OpenNest.Desktop;

/// <summary>What File &gt; Export writes for one plate.</summary>
public enum PlateExportFormat
{
    /// <summary>The plate's parts as DXF geometry.</summary>
    Dxf,

    /// <summary>A picture of the plate view as shown; the front end renders it.</summary>
    Image,

    /// <summary>One line per part: source drawing path | X,Y | rotation in degrees.</summary>
    PlacementText,

    /// <summary>The plate's parts as SVG in the nest's units.</summary>
    Svg,

    /// <summary>
    /// The plate's parts as SVG for laser software such as LightBurn: only what is cut or marked,
    /// each kind in its own layer color (<see cref="SvgExportOptions.LaserSoftware"/>).
    /// </summary>
    SvgForLaser,
}

/// <summary>One file type in the plate export save dialog: its label, pattern, format and DXF version.</summary>
public sealed record PlateExportChoice(
    string Label,
    string Pattern,
    PlateExportFormat Format,
    ACadVersion DxfVersion = Dxf.DefaultExportVersion);

/// <summary>
/// File &gt; Export, Export All and Plate &gt; View in CAD for both desktop apps: the file each
/// plate is suggested to be saved as, the format a chosen file asks for, and the writers. The
/// image of the view is the one format the toolkit draws, so its writer is passed in.
/// </summary>
public static class PlateExport
{
    // Characters Windows refuses in a file name, refused on every platform so a suggested name
    // works wherever the file is later copied. The platform's own set is added to them.
    private static readonly char[] InvalidFileNameChars = "<>:\"/\\|?*"
        .Concat(Enumerable.Range(0, 32).Select(c => (char)c))
        .Concat(Path.GetInvalidFileNameChars())
        .Distinct()
        .ToArray();

    /// <summary>
    /// The WinForms save dialog's file types in order: its 1-based filter index picks the choice.
    /// DXF is listed once per version in <see cref="CadFormats.DxfVersions"/>.
    /// </summary>
    public static IReadOnlyList<PlateExportChoice> DialogChoices { get; } = CadFormats.DxfVersions
        .Select(v => new PlateExportChoice($"{v.Name} (*.dxf)", "*.dxf", PlateExportFormat.Dxf, v.Version))
        .Concat(new[]
        {
            new PlateExportChoice("Image as displayed (*.jpg)", "*.jpg", PlateExportFormat.Image),
            new PlateExportChoice("Locations and rotations (*.txt)", "*.txt", PlateExportFormat.PlacementText),
            new PlateExportChoice("SVG file (*.svg)", "*.svg", PlateExportFormat.Svg),
            new PlateExportChoice("SVG for laser software, e.g. LightBurn (*.svg)", "*.svg", PlateExportFormat.SvgForLaser),
        })
        .ToArray();

    /// <summary>The WinForms save dialog filter, in <see cref="DialogChoices"/> order.</summary>
    public static string DialogFilter { get; } = string.Join("|", DialogChoices.Select(c => $"{c.Label}|{c.Pattern}"));

    /// <summary>
    /// The 1-based filter index the dialog starts on when no earlier choice is remembered: DXF in
    /// <see cref="Dxf.DefaultExportVersion"/>, which the export has always written.
    /// </summary>
    public static int DefaultFilterIndex { get; } = 1 + DialogChoices.ToList().FindIndex(
        c => c.Format == PlateExportFormat.Dxf && c.DxfVersion == Dxf.DefaultExportVersion);

    /// <summary>The choice for the save dialog's 1-based <paramref name="filterIndex"/>.</summary>
    public static PlateExportChoice FromFilterIndex(int filterIndex) =>
        filterIndex >= 1 && filterIndex <= DialogChoices.Count
            ? DialogChoices[filterIndex - 1]
            : throw new ArgumentException("Unsupported plate export format.", nameof(filterIndex));

    /// <summary>
    /// The format a chosen file's extension asks for (.dxf, .png/.jpg/.jpeg, .txt, .svg, any
    /// case), or null for any other extension or none. Bitmap (.bmp) is not offered: no
    /// cross-platform encoder writes it. An extension cannot ask for
    /// <see cref="PlateExportFormat.SvgForLaser"/>; only the save dialog's file type can.
    /// </summary>
    public static PlateExportFormat? FromPath(string path) =>
        Path.GetExtension(path ?? "").ToLowerInvariant() switch
        {
            ".dxf" => PlateExportFormat.Dxf,
            ".png" or ".jpg" or ".jpeg" => PlateExportFormat.Image,
            ".txt" => PlateExportFormat.PlacementText,
            ".svg" => PlateExportFormat.Svg,
            _ => null,
        };

    /// <summary>
    /// The name a plate's export is suggested under, without an extension: the nest name and
    /// "-P" with the 1-based plate number ("job-P2"). Characters a file name cannot hold on any
    /// platform become underscores; a blank nest name is "Nest".
    /// </summary>
    public static string SuggestedFileName(string nestName, int plateNumber) =>
        $"{SafeFileName(nestName, "Nest")}-P{plateNumber}";

    /// <summary>
    /// <paramref name="name"/> trimmed, with characters a file name cannot hold on any platform
    /// turned into underscores; <paramref name="fallback"/> when it is blank.
    /// </summary>
    internal static string SafeFileName(string name, string fallback)
    {
        var baseName = string.IsNullOrWhiteSpace(name) ? fallback : name.Trim();
        return new string(baseName.Select(c => Array.IndexOf(InvalidFileNameChars, c) >= 0 ? '_' : c).ToArray());
    }

    /// <summary>The DXF that View in CAD writes for the plate and opens: <see cref="SuggestedFileName"/>.dxf.</summary>
    public static string ExternalCadFileName(string nestName, int plateNumber) =>
        SuggestedFileName(nestName, plateNumber) + ".dxf";

    /// <summary>Where View in CAD writes the plate's DXF: the user's temp folder.</summary>
    public static string ExternalCadPath(string nestName, int plateNumber) =>
        Path.Combine(Path.GetTempPath(), ExternalCadFileName(nestName, plateNumber));

    /// <summary>
    /// Writes <paramref name="plate"/> to <paramref name="destination"/> as
    /// <paramref name="format"/>. SVG is written in <paramref name="units"/>; the image is drawn by
    /// <paramref name="writeImage"/> (the shown view, which only the toolkit can draw). The file
    /// is written in place: a failure part-way can leave a partial file, as the WinForms export
    /// always has. DXF is written in <paramref name="dxfVersion"/>. The nest, plate and parts are
    /// only read.
    /// </summary>
    public static void Write(
        Plate plate,
        Units units,
        string destination,
        PlateExportFormat format,
        Action<string> writeImage,
        ACadVersion dxfVersion = Dxf.DefaultExportVersion)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        switch (format)
        {
            case PlateExportFormat.Dxf:
                Dxf.ExportPlate(plate, destination, dxfVersion);
                break;
            case PlateExportFormat.Image:
                if (writeImage == null)
                    throw new NotSupportedException("This view cannot be saved as an image.");
                writeImage(destination);
                break;
            case PlateExportFormat.PlacementText:
                using (var writer = new StreamWriter(destination))
                    WritePlacements(plate, writer);
                break;
            case PlateExportFormat.Svg:
                Svg.ExportPlate(plate, destination, units);
                break;
            case PlateExportFormat.SvgForLaser:
                Svg.ExportPlate(plate, destination, units, SvgExportOptions.LaserSoftware);
                break;
            default:
                throw new ArgumentException("Unsupported plate export format.", nameof(format));
        }
    }

    /// <summary>
    /// The placement list: per part, in plate order, "source path|X,Y|degrees", where X,Y is the
    /// drawing's source origin on the plate (the part location less its rotated source offset)
    /// rounded to 8 places. Numbers use the current culture, as the WinForms export always has.
    /// </summary>
    public static void WritePlacements(Plate plate, TextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(writer);
        foreach (var part in plate.Parts)
        {
            var pt = part.BaseDrawing.Source.Offset.Rotate(part.Rotation);
            writer.WriteLine(
                "{0}|{1},{2}|{3}",
                part.BaseDrawing.Source.Path,
                System.Math.Round(part.Location.X - pt.X, 8),
                System.Math.Round(part.Location.Y - pt.Y, 8),
                Angle.ToDegrees(part.Rotation));
        }
    }

    /// <summary>
    /// Export All: exports plates 0..<paramref name="plateCount"/>-1 in order through
    /// <paramref name="exportPlate"/> (which shows the plate, asks for its file and writes it),
    /// stopping at the first that is cancelled or fails. Returns how many were exported.
    /// </summary>
    public static async Task<int> ExportAllAsync(int plateCount, Func<int, Task<bool>> exportPlate)
    {
        ArgumentNullException.ThrowIfNull(exportPlate);
        var exported = 0;
        for (var i = 0; i < plateCount; i++)
        {
            if (!await exportPlate(i))
                break;
            exported++;
        }
        return exported;
    }
}
