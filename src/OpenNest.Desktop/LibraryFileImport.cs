using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.IO;

namespace OpenNest.Desktop;

/// <summary>What importing one file into the drawing library does with it.</summary>
public enum LibraryImportAction
{
    /// <summary>Save it as a new library drawing.</summary>
    Add,

    /// <summary>Save it as the next revision of the one active drawing that already has its name.</summary>
    Revise,

    /// <summary>Save it as a new library drawing even though active drawings already have its name.</summary>
    AddSeparate,

    /// <summary>Leave it out.</summary>
    Skip,
}

/// <summary>
/// One DXF, DWG or SVG file being imported into the drawing library: the drawing read from it,
/// the library details it will be saved with, and what happened.
/// </summary>
public sealed class LibraryImportRow
{
    internal LibraryImportRow(
        string path, Drawing drawing, string importError, IReadOnlyList<string> warnings = null)
    {
        Path = path;
        Drawing = drawing;
        ImportError = importError;
        Warnings = warnings ?? Array.Empty<string>();
        Name = drawing?.Name ?? System.IO.Path.GetFileNameWithoutExtension(path);
    }

    public string Path { get; }

    /// <summary>The drawing read from the file; null when <see cref="ImportError"/> says why it could not be read.</summary>
    public Drawing Drawing { get; }

    public string ImportError { get; }

    /// <summary>
    /// What import said about a file it did read: one read from a paper-space layout, say.
    /// </summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>
    /// <paramref name="status"/> with <see cref="Warnings"/> before it, so a narrow list
    /// clips the status, not the warning.
    /// </summary>
    public string Noted(string status) =>
        string.Concat(Warnings.Select(warning => warning + " ")) + status;

    public string Name { get; set; }

    public string Customer { get; set; } = "";

    public string MaterialName { get; set; } = "";

    public string MaterialGrade { get; set; } = "";

    /// <summary>In the import's units.</summary>
    public double Thickness { get; set; }

    public string Notes { get; set; } = "";

    public LibraryImportAction Action { get; set; } = LibraryImportAction.Add;

    /// <summary>
    /// Active library drawings with this row's name (ignoring case and spacing) when it was last
    /// checked; null until <see cref="LibraryFileImport.CheckNameAsync"/> runs for the current name.
    /// </summary>
    public IReadOnlyList<DrawingLibraryRecord> SameName { get; private set; }

    /// <summary>The name <see cref="SameName"/> was found for.</summary>
    public string CheckedName { get; private set; }

    /// <summary>The saved library revision once the row was saved.</summary>
    public DrawingLibrarySaveResult Result { get; internal set; }

    /// <summary>Why the last save failed, or null.</summary>
    public string SaveError { get; internal set; }

    /// <summary>True when <see cref="SameName"/> was found for the current name.</summary>
    public bool NameChecked => SameName != null && SharedListNames.Key(CheckedName) == SharedListNames.Key(Name);

    /// <summary>The bounding box of the drawing's program, X by Y; empty when it could not be read.</summary>
    public (double X, double Y) Size
    {
        get
        {
            if (Drawing?.Program == null)
                return (0, 0);
            var box = Drawing.Program.BoundingBox();
            return (box.Length, box.Width);
        }
    }

    internal void SetSameName(string name, IReadOnlyList<DrawingLibraryRecord> sameName)
    {
        CheckedName = name;
        SameName = sameName;
    }
}

/// <summary>
/// Imports DXF, DWG and SVG files straight into the nest server's drawing library, with no
/// nest: each file is read by <see cref="CadImporter"/> and saved through
/// <see cref="DrawingLibrarySaveSession"/> as the desktop's Save to Drawing Library does. Used by
/// the desktop's Import Files to Library dialog and the MCP <c>add_library_drawing</c> tool.
/// <para>
/// Library drawings are released by material and thickness, so a save needs both. A file whose
/// name an active library drawing already has is saved only as that drawing's next revision or,
/// when asked, as a separate drawing: two active drawings with one name make it ambiguous.
/// </para>
/// </summary>
public sealed class LibraryFileImport
{
    /// <summary>The file extensions that can be imported, lower case with the dot.</summary>
    public static readonly IReadOnlyList<string> Extensions = new[] { ".dxf", ".dwg", ".svg" };

    private readonly IDrawingLibraryStore _library;
    private readonly string _serverUrl;
    private readonly string _savedBy;

    public LibraryFileImport(IDrawingLibraryStore library, string serverUrl, string savedBy,
        Units units = Units.Inches, CutType cutType = CutType.Laser)
    {
        _library = library ?? throw new ArgumentNullException(nameof(library));
        _serverUrl = serverUrl ?? throw new ArgumentNullException(nameof(serverUrl));
        _savedBy = savedBy ?? "";
        Units = units;
        CutType = cutType;
    }

    /// <summary>The units files are read in and thicknesses are given in.</summary>
    public Units Units { get; set; }

    public CutType CutType { get; set; }

    /// <summary>True when <paramref name="path"/> has an extension that can be imported.</summary>
    public static bool CanImport(string path) =>
        Extensions.Contains(System.IO.Path.GetExtension(path ?? "").ToLowerInvariant());

    /// <summary>
    /// Reads <paramref name="path"/> in <see cref="Units"/>; a file that cannot be read gives a row
    /// with <see cref="LibraryImportRow.ImportError"/>.
    /// </summary>
    public LibraryImportRow Read(string path, string name = null, double? svgUnitsPerInch = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return new LibraryImportRow(path, null, "file not found");
        if (!CanImport(path))
            return new LibraryImportRow(path, null, "not a DXF, DWG or SVG file");
        try
        {
            var options = new CadImportOptions
            {
                Name = string.IsNullOrWhiteSpace(name) ? null : name.Trim(),
                DrawingUnits = Units,
                SvgUserUnitsPerInch = svgUnitsPerInch,
            };
            var drawing = CadImporter.ImportDrawing(path, options, out var warnings);
            if (drawing.Program == null || drawing.Program.Length == 0)
                return new LibraryImportRow(path, null, "no cut geometry");
            return new LibraryImportRow(path, drawing, null, warnings);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new LibraryImportRow(path, null, $"could not import: {ex.Message}");
        }
    }

    /// <summary>
    /// Finds the active library drawings with <paramref name="row"/>'s name and picks its action:
    /// Add when there are none; when there are, an Add becomes Revise for one match and Skip for
    /// several, and a Revise with several becomes Skip. Revise, Add Separate and Skip chosen by the
    /// caller are otherwise kept.
    /// </summary>
    public async Task CheckNameAsync(LibraryImportRow row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        var name = row.Name?.Trim() ?? "";
        var sameName = name.Length == 0
            ? Array.Empty<DrawingLibraryRecord>()
            : (IReadOnlyList<DrawingLibraryRecord>)await FindActiveNamedAsync(name, cancellationToken);
        row.SetSameName(name, sameName);
        if (sameName.Count == 0)
        {
            if (row.Action is LibraryImportAction.Revise or LibraryImportAction.AddSeparate)
                row.Action = LibraryImportAction.Add;
        }
        else if (row.Action == LibraryImportAction.Add)
            row.Action = sameName.Count == 1 ? LibraryImportAction.Revise : LibraryImportAction.Skip;
        else if (row.Action == LibraryImportAction.Revise && sameName.Count > 1)
            row.Action = LibraryImportAction.Skip;
    }

    /// <summary>Active library drawings named <paramref name="name"/>, ignoring case and spacing, newest first.</summary>
    public async Task<List<DrawingLibraryRecord>> FindActiveNamedAsync(string name, CancellationToken cancellationToken = default)
    {
        var key = SharedListNames.Key(name);
        var matches = new List<DrawingLibraryRecord>();
        if (key.Length == 0)
            return matches;
        // The server's text search does not collapse spacing, so search by the longest word.
        var word = name.Split((char[])null, StringSplitOptions.RemoveEmptyEntries)
            .OrderByDescending(w => w.Length).First();
        var offset = 0;
        while (offset < DrawingLibrarySaveSession.MaxScannedDrawings)
        {
            var page = await _library.QueryAsync(new DrawingLibraryQuery
            {
                Search = word,
                Sort = DrawingSortField.SavedAt,
                Descending = true,
                Offset = offset,
                Limit = DrawingLibraryQuery.MaxLimit,
            }, cancellationToken);
            matches.AddRange(page.Items.Where(d => !d.Archived && SharedListNames.Key(d.Name) == key));
            offset += page.Items.Count;
            if (page.Items.Count == 0 || offset >= page.Total)
                break;
        }
        return matches;
    }

    /// <summary>
    /// Why <paramref name="row"/> cannot be saved as it stands, or null. A Revise needs exactly one
    /// same-name drawing and an Add none, so check the name first.
    /// </summary>
    public string GetError(LibraryImportRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Action == LibraryImportAction.Skip)
            return null;
        if (row.Drawing == null)
            return row.ImportError ?? "the file could not be read";
        if (string.IsNullOrWhiteSpace(row.Name))
            return "a name is required";
        if (string.IsNullOrWhiteSpace(row.MaterialName))
            return "a material is required";
        if (!double.IsFinite(row.Thickness) || row.Thickness <= 0)
            return "a thickness greater than zero is required";
        if (!row.NameChecked)
            return "the library has not been checked for this name";
        return row.Action switch
        {
            LibraryImportAction.Add when row.SameName.Count > 0 =>
                $"the library already has {Drawings(row.SameName.Count)} named '{row.Name.Trim()}'",
            LibraryImportAction.Revise when row.SameName.Count != 1 =>
                row.SameName.Count == 0
                    ? $"no library drawing is named '{row.Name.Trim()}' to revise"
                    : $"{row.SameName.Count} library drawings are named '{row.Name.Trim()}'; choose which to revise",
            _ => DrawingLibraryRules.GetMetadataError(Metadata(row, Revised(row))),
        };
    }

    /// <summary>
    /// Saves <paramref name="row"/> as its action says: a new library drawing, or the next revision
    /// of its one same-name drawing. Its details are stored as given, so spell its material as the
    /// library does first (<see cref="DrawingLibraryChoices.FindMaterial"/>). A refused row sets
    /// <see cref="LibraryImportRow.SaveError"/> and returns null; a Skip returns null.
    /// </summary>
    public Task<DrawingLibrarySaveResult> SaveAsync(LibraryImportRow row, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Action == LibraryImportAction.Skip)
            return Task.FromResult<DrawingLibrarySaveResult>(null);
        var error = GetError(row);
        if (error != null)
        {
            row.SaveError = error;
            return Task.FromResult<DrawingLibrarySaveResult>(null);
        }
        return SaveAsync(row, Revised(row), cancellationToken);
    }

    /// <summary>
    /// Saves <paramref name="row"/> as the next revision of <paramref name="revise"/>, any active
    /// library drawing in <see cref="Units"/>, or as a new drawing when it is null, whatever its
    /// action and same-name drawings. Name checks are the caller's.
    /// </summary>
    public async Task<DrawingLibrarySaveResult> SaveAsync(LibraryImportRow row, DrawingLibraryRecord revise,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.SaveError = null;
        if (row.Drawing == null)
            throw new ArgumentException(row.ImportError ?? "The file could not be read.", nameof(row));
        if (revise != null && revise.Units != Units)
            throw new ArgumentException($"'{revise.Name}' is in {revise.Units}; a revision keeps its drawing's units.", nameof(revise));

        // A nest of one drawing carries the details, as Save to Drawing Library saves from a nest.
        var nest = new Nest
        {
            Units = Units,
            Customer = row.Customer?.Trim() ?? "",
            Material = new Material(row.MaterialName?.Trim() ?? "", row.MaterialGrade?.Trim() ?? ""),
            Thickness = row.Thickness,
        };
        var session = new DrawingLibrarySaveSession(_library, _serverUrl, nest, row.Drawing);
        var metadata = Metadata(row, revise, session);
        // The package's drawing carries the library name, as a drawing added from the library does.
        row.Drawing.Name = metadata.Name;
        var package = DrawingPackage.Write(row.Drawing, Units);
        var result = await session.SaveAsync(metadata, package, revise, cancellationToken);
        row.Result = result;
        return result;
    }

    private DrawingLibraryRecord Revised(LibraryImportRow row) =>
        row.Action == LibraryImportAction.Revise && row.SameName is { Count: 1 } ? row.SameName[0] : null;

    private DrawingLibraryRecord Metadata(LibraryImportRow row, DrawingLibraryRecord revise,
        DrawingLibrarySaveSession session = null)
    {
        var metadata = session?.Prefill(CutType, _savedBy) ?? new DrawingLibraryRecord
        {
            Units = Units,
            Settings = DrawingNestingSettings.FromDrawing(row.Drawing),
            SavedBy = _savedBy,
            Thickness = DrawingLibraryRules.NormalizeThickness(row.Thickness),
        };
        metadata.Name = row.Name?.Trim() ?? "";
        metadata.Customer = row.Customer?.Trim() ?? "";
        metadata.MaterialName = row.MaterialName?.Trim() ?? "";
        metadata.MaterialGrade = row.MaterialGrade?.Trim() ?? "";
        metadata.CutType = CutType;
        metadata.Notes = row.Notes ?? "";
        // A revision keeps the drawing's nesting settings, as editing its details does.
        if (revise?.Settings != null)
            metadata.Settings = revise.Settings;
        return metadata;
    }

    private static string Drawings(int count) => count == 1 ? "an active drawing" : $"{count} active drawings";
}
