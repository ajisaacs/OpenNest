using System;
using System.ComponentModel;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Database-mode tools for the nest server's drawing library: searching it, reading a drawing,
    /// revising its details and importing a file into it.
    /// </summary>
    [McpServerToolType]
    public class LibraryDrawingTools
    {
        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;

        public LibraryDrawingTools(NestServerContext server)
        {
            _server = server;
            _lookup = new NestServerLookup(server);
        }

        [McpServerTool(Name = "search_library_drawings", Title = "Search Library Drawings", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Search the nest server's drawing library. Text search matches names; filters narrow by customer, material, grade and thickness. Returns ids for get_library_drawing, create_set and make_nests.")]
        public Task<string> SearchLibraryDrawings(
            [Description("Text to search for in drawing names (optional)")] string search = null,
            [Description("Customer (optional)")] string customer = null,
            [Description("Material name, e.g. 'Stainless' (optional)")] string material = null,
            [Description("Material grade, e.g. '304' (optional)")] string grade = null,
            [Description("Thickness in the drawing's units (optional)")] double? thickness = null,
            [Description("Include archived drawings (default false)")] bool includeArchived = false,
            [Description("Results to skip (default 0)")] int offset = 0,
            [Description("Most results to return (default 50, at most 500)")] int limit = 50,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var page = await _server.Library.QueryAsync(new DrawingLibraryQuery
                {
                    Search = search ?? "",
                    Customer = customer ?? "",
                    MaterialName = material ?? "",
                    MaterialGrade = grade ?? "",
                    Thickness = thickness,
                    IncludeArchived = includeArchived,
                    Offset = System.Math.Max(0, offset),
                    Limit = System.Math.Clamp(limit, 1, DrawingLibraryQuery.MaxLimit),
                }, cancellationToken);
                return FormatPage(page, page.Items, "drawings", DescribeDrawing);
            });

        [McpServerTool(Name = "get_library_drawing", Title = "Get Library Drawing", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("One library drawing by id or exact name: material, thickness, size, notes, revision and the sets that list it.")]
        public Task<string> GetLibraryDrawing(
            [Description("Drawing id, or its exact name")] string drawing,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (record, error) = await _lookup.ResolveDrawingAsync(drawing, cancellationToken);
                if (record == null)
                    return Error(error);
                var sb = new StringBuilder();
                sb.AppendLine(DescribeDrawing(record));
                sb.AppendLine($"Saved {record.SavedAt:yyyy-MM-dd HH:mm} by {Blank(record.SavedBy)}");
                if (record.Notes.Length > 0)
                    sb.AppendLine($"Notes: {Echo(record.Notes)}");
                var sets = await _server.Sets.GetSetsContainingAsync(record.Id, 0, 100, cancellationToken);
                if (sets == null || sets.Items.Count == 0)
                    sb.AppendLine("In no drawing set.");
                else
                {
                    sb.AppendLine($"In {sets.Total} set(s):");
                    foreach (var set in sets.Items)
                        sb.AppendLine($"- {set.Name} | id {set.Id} rev {set.Revision}{(set.Archived ? " | archived" : "")}");
                }
                return sb.ToString();
            });

        [McpServerTool(Name = "update_library_drawing", Title = "Update Library Drawing", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Save a new revision of a library drawing's details: material, grade, thickness, name, customer and notes. Omitted fields keep their value; the geometry is kept, and nests that already hold the drawing keep the revision they copied. Refused when no library drawing uses the material or grade yet (unless newMaterial), or when the change would duplicate another active drawing (unless allowDuplicate).")]
        public Task<string> UpdateLibraryDrawing(
            [Description("Drawing id or exact name")] string drawing,
            [Description("New material name")] string material = null,
            [Description("New grade; empty string clears it")] string grade = null,
            [Description("New thickness in the drawing's units, greater than zero")] double? thickness = null,
            [Description("New name")] string name = null,
            [Description("New customer")] string customer = null,
            [Description("New notes, replacing the current ones")] string notes = null,
            [Description("Allow a material or grade no library drawing uses yet")] bool newMaterial = false,
            [Description("Save even when another active drawing has the same details")] bool allowDuplicate = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (current, error) = await _lookup.ResolveDrawingAsync(drawing, cancellationToken);
                if (current == null)
                    return Error(error);
                if (current.Archived)
                    return Error($"'{current.Name}' is archived; an archived library drawing cannot be edited.");
                if (ThicknessRefusal(thickness) is { } thicknessError)
                    return thicknessError;
                if (BlankNameRefusal(name) is { } nameError)
                    return nameError;

                var session = new DrawingLibraryEditSession(_server.Library, current, _server.UserName);
                var details = session.Details;
                if (material != null || grade != null)
                {
                    var choices = await session.LoadChoicesAsync(null, cancellationToken);
                    var (spelled, spellError) = NestServerLookup.SpellMaterial(choices, material ?? details.MaterialName,
                        grade ?? details.MaterialGrade, newMaterial);
                    if (spellError != null)
                        return Error(spellError);
                    details = details with { MaterialName = spelled.Material, MaterialGrade = spelled.Grade };
                }
                details = details with
                {
                    Name = name?.Trim() ?? details.Name,
                    Customer = customer?.Trim() ?? details.Customer,
                    Thickness = thickness ?? details.Thickness,
                };
                var newNotes = notes ?? current.Notes;
                var settings = current.Settings ?? new DrawingNestingSettings();

                var ruleError = session.GetError(details, newNotes, settings);
                if (ruleError != null)
                    return Error(ruleError);
                if (session.IsUnchanged(details, newNotes, settings))
                    return $"Nothing to change; '{current.Name}' stays at revision {current.Revision}.\n{DescribeDrawing(current)}";
                if (!allowDuplicate)
                {
                    var collisions = await session.FindCollisionsAsync(details, cancellationToken);
                    if (collisions.Count > 0)
                        return Error("nothing was saved; other active library drawings already have these details "
                            + "(pass allowDuplicate to save anyway):\n"
                            + string.Join("\n", collisions.Take(10).Select(c => "- " + DescribeDrawing(c))));
                }

                var saved = await session.SaveAsync(details, newNotes, settings, cancellationToken);
                var sb = new StringBuilder();
                sb.AppendLine($"Saved revision {saved.Revision}.");
                sb.AppendLine("Was: " + DescribeDrawing(current));
                sb.AppendLine("Now: " + DescribeDrawing(saved));
                sb.AppendLine("Nests that already hold this drawing keep the revision they copied; change a saved nest's material with update_server_nest.");
                return sb.ToString();
            });

        [McpServerTool(Name = "add_library_drawing", Title = "Add Library Drawing", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Import a DXF, DWG or SVG file into the nest server's drawing library, as a new drawing or as a drawing's next revision; no nest or plate is needed. Nothing is saved when an active library drawing already has the name (unless revise or allowDuplicate) or when no library drawing uses the material or grade yet (unless newMaterial). Returns the drawing's id, name, revision and size.")]
        public Task<string> AddLibraryDrawing(
            [Description("Absolute path to the DXF, DWG or SVG file")] string path,
            [Description("Material name, e.g. 'Mild Steel'; required unless revise gives it")] string material = null,
            [Description("Thickness in the drawing's units, greater than zero; required unless revise gives it")] double? thickness = null,
            [Description("Grade, e.g. 'HR' or '304'")] string grade = null,
            [Description("Drawing name (default: the file name without extension, or the revised drawing's name)")] string name = null,
            [Description("Customer")] string customer = null,
            [Description("Notes")] string notes = null,
            [Description("'inches' or 'millimeters' (default inches, or the revised drawing's)")] string units = null,
            [Description("Laser, Waterjet or Plasma (default Laser, or the revised drawing's)")] string cutType = null,
            [Description("Library drawing id or exact name to save this file as the next revision of; omitted details keep that drawing's values")] string revise = null,
            [Description("Add a separate drawing even when an active one already has this name; not with revise")] bool allowDuplicate = false,
            [Description("Allow a material or grade no library drawing uses yet")] bool newMaterial = false,
            [Description("SVG units per inch; required only when the file does not state its real-world size")] double? svgUnitsPerInch = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (ToolRefusals.MissingFile(path) is { } missing)
                    return missing;
                if (ThicknessRefusal(thickness) is { } thicknessError)
                    return thicknessError;
                if (BlankNameRefusal(name) is { } nameError)
                    return nameError;
                if (revise != null && allowDuplicate)
                    return Error("Pass revise or allowDuplicate, not both.");

                DrawingLibraryRecord target = null;
                if (revise != null)
                {
                    var (found, reviseError) = await _lookup.ResolveDrawingAsync(revise, cancellationToken);
                    if (found == null)
                        return Error(reviseError);
                    if (found.Archived)
                        return Error($"'{found.Name}' is archived, and an archived library drawing cannot be revised. Omit revise to add the file as a new drawing.");
                    target = found;
                }

                Units drawingUnits;
                if (units == null)
                    drawingUnits = target?.Units ?? Units.Inches;
                else if (!TryParseUnits(units, out drawingUnits))
                    return Error($"Unknown units '{units}'. Use inches or millimeters.");
                if (target != null && drawingUnits != target.Units)
                    return Error($"'{target.Name}' is in {target.Units}; a revision keeps its drawing's units.");
                var cut = target?.CutType ?? CutType.Laser;
                if (cutType != null && !Enum.TryParse(cutType.Trim(), true, out cut) || !Enum.IsDefined(cut))
                    return Error($"Unknown cut type '{cutType}'. Use Laser, Waterjet or Plasma.");

                var materialName = material ?? target?.MaterialName;
                var thicknessValue = thickness ?? target?.Thickness ?? 0;
                if (string.IsNullOrWhiteSpace(materialName))
                    return Error("material is required (e.g. 'Mild Steel'), so plan_release can group the drawing.");
                if (!(thicknessValue > 0))
                    return Error("thickness is required, greater than zero, so plan_release can group the drawing.");
                var choices = await DrawingLibraryChoices.LoadAsync(_server.Library, drawingUnits, null, null, cancellationToken);
                var (spelled, spellError) = NestServerLookup.SpellMaterial(choices, materialName,
                    grade ?? (material == null ? target?.MaterialGrade : null), newMaterial);
                if (spellError != null)
                    return Error(spellError);

                var import = new LibraryFileImport(_server.Library, _server.ServerUrl, _server.UserName, drawingUnits, cut);
                var row = import.Read(path, name?.Trim() ?? target?.Name, svgUnitsPerInch);
                if (row.Drawing == null)
                    return Error($"'{path}': {row.ImportError}.");
                row.Customer = customer?.Trim() ?? target?.Customer ?? "";
                row.MaterialName = spelled.Material;
                row.MaterialGrade = spelled.Grade;
                row.Thickness = thicknessValue;
                row.Notes = notes ?? target?.Notes ?? "";

                if (target == null && !allowDuplicate)
                {
                    var named = await import.FindActiveNamedAsync(row.Name, cancellationToken);
                    if (named.Count > 0)
                        return Error($"nothing was saved; the library already has {named.Count} active drawing(s) named '{row.Name}'. "
                            + "Pass revise with one's id to save this file as its next revision, or allowDuplicate to add a separate drawing:\n"
                            + string.Join("\n", named.Take(10).Select(d => "- " + DescribeDrawing(d))));
                }

                var result = await import.SaveAsync(row, target, cancellationToken);
                var saved = result.Saved;
                var size = row.Size;
                var sb = new StringBuilder();
                sb.AppendLine(result.Outcome switch
                {
                    DrawingLibrarySaveOutcome.Created => "Added a new library drawing.",
                    DrawingLibrarySaveOutcome.Revised => $"Saved revision {saved.Revision} of '{saved.Name}'.",
                    _ => $"'{saved.Name}' already holds this file and these details; revision {saved.Revision} is unchanged.",
                });
                sb.Append(WarningLines(row.Warnings));
                sb.AppendLine($"Id: {saved.Id}");
                sb.AppendLine($"Name: {saved.Name}");
                sb.AppendLine($"Revision: {saved.Revision}");
                sb.AppendLine($"Bounding box: {Number(size.X)} x {Number(size.Y)} {(drawingUnits == Units.Millimeters ? "mm" : "in")} (X by Y)");
                sb.AppendLine(DescribeDrawing(saved));
                if (target != null)
                    sb.AppendLine("Nests that already hold this drawing keep the revision they copied.");
                return sb.ToString();
            });

        private static bool TryParseUnits(string text, out Units units)
        {
            switch ((text ?? "").Trim().ToLowerInvariant())
            {
                case "in":
                case "inch":
                case "inches":
                    units = Units.Inches;
                    return true;
                case "mm":
                case "millimeter":
                case "millimeters":
                    units = Units.Millimeters;
                    return true;
                default:
                    units = default;
                    return false;
            }
        }
    }
}
