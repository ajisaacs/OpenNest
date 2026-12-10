using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Engine.BestFit;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp.Database;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Database-mode tools: the nest server's drawing library, drawing sets, releases (Make
    /// Nests) and saved nests, through the same clients and release session the desktop uses.
    /// </summary>
    [McpServerToolType]
    public class NestServerTools
    {
        private const string SheetSizesHelp =
            "Optional candidate sheet sizes as WIDTHxLENGTH in the nest's units, e.g. [\"60x120\",\"72x144\"]. "
            + "Each size is tried alone and, for two or more, all together as plate options; the layout leaving the "
            + "fewest parts unplaced, then using the fewest sheets, then the least sheet area, is kept. "
            + "Omit to nest on the nest defaults' plate size and options, as the desktop does.";

        private readonly NestServerContext _server;
        private readonly NestSession _session;

        public NestServerTools(NestServerContext server, NestSession session)
        {
            _server = server;
            _session = session;
        }

        [McpServerTool(Name = "search_drawings")]
        [Description("Search the nest server's drawing library. Text search matches names; filters narrow by customer, material, grade and thickness. Returns ids for get_drawing, create_set and make_nests.")]
        public Task<string> SearchDrawings(
            [Description("Text to search for in drawing names (optional)")] string search = null,
            [Description("Customer (optional)")] string customer = null,
            [Description("Material name, e.g. 'Stainless' (optional)")] string material = null,
            [Description("Material grade, e.g. '304' (optional)")] string grade = null,
            [Description("Thickness in the drawing's units (optional)")] double? thickness = null,
            [Description("Include archived drawings (default false)")] bool includeArchived = false,
            [Description("Results to skip (default 0)")] int offset = 0,
            [Description("Most results to return (default 50, at most 500)")] int limit = 50,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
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

        [McpServerTool(Name = "get_drawing")]
        [Description("One library drawing by id or exact name: material, thickness, size, notes, revision and the sets that list it.")]
        public Task<string> GetDrawing(
            [Description("Drawing id, or its exact name")] string drawing,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (record, error) = await ResolveDrawingAsync(drawing, cancellationToken);
                if (record == null)
                    return Error(error);
                var sb = new StringBuilder();
                sb.AppendLine(DescribeDrawing(record));
                sb.AppendLine($"Saved {record.SavedAt:yyyy-MM-dd HH:mm} by {Blank(record.SavedBy)}");
                if (record.Notes.Length > 0)
                    sb.AppendLine($"Notes: {record.Notes}");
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

        [McpServerTool(Name = "update_drawing")]
        [Description("Save a new revision of a library drawing's details, as the desktop's Edit Library Drawing does: material, grade, thickness, name, customer, notes. Omitted fields keep their current value. The geometry is kept, and nests that already hold the drawing keep the revision they copied. Material and grade must be spelled as some library drawing already spells them (matched ignoring case and spacing, saved in the library's spelling) unless newMaterial is true; a change that would duplicate another active drawing (same customer, name, material, grade, thickness and cut type) is refused unless allowDuplicate is true.")]
        public Task<string> UpdateDrawing(
            [Description("Drawing id, or its exact name")] string drawing,
            [Description("New material name, e.g. 'Stainless Steel' (optional)")] string material = null,
            [Description("New grade, e.g. '304'; empty string clears it (optional)")] string grade = null,
            [Description("New thickness in the drawing's units, greater than zero (optional)")] double? thickness = null,
            [Description("New name (optional)")] string name = null,
            [Description("New customer (optional)")] string customer = null,
            [Description("New notes, replacing the current ones (optional)")] string notes = null,
            [Description("Allow a material or grade no library drawing uses yet (default false)")] bool newMaterial = false,
            [Description("Save even when another active drawing has the same details (default false)")] bool allowDuplicate = false,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (current, error) = await ResolveDrawingAsync(drawing, cancellationToken);
                if (current == null)
                    return Error(error);
                if (current.Archived)
                    return Error($"'{current.Name}' is archived; an archived library drawing cannot be edited.");
                if (thickness is { } t && (!double.IsFinite(t) || t <= 0))
                    return Error("thickness must be a number greater than zero.");
                if (name != null && name.Trim().Length == 0)
                    return Error("name cannot be blank.");

                var session = new DrawingLibraryEditSession(_server.Library, current, _server.UserName);
                var details = session.Details;
                if (material != null || grade != null)
                {
                    var choices = await session.LoadChoicesAsync(null, cancellationToken);
                    var (spelled, spellError) = SpellMaterial(choices, material ?? details.MaterialName,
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
                sb.AppendLine("Nests that already hold this drawing keep the revision they copied; change a saved nest's material with update_nest.");
                return sb.ToString();
            });

        [McpServerTool(Name = "add_drawing")]
        [Description("Import a DXF, DWG or SVG file straight into the nest server's drawing library, as the desktop's File > Import to Drawing Library does; no nest or plate is needed. Material and thickness are required so plan_release and make_nests accept the drawing at once. Material and grade must be spelled as some library drawing already spells them (matched ignoring case and spacing, saved in the library's spelling) unless newMaterial is true. When an active library drawing already has the name, nothing is saved unless revise names the drawing to give this file as its next revision, or allowDuplicate adds a separate drawing. Returns the drawing's id, name, revision and size.")]
        public Task<string> AddDrawing(
            [Description("Absolute path to the DXF, DWG or SVG file")] string path,
            [Description("Material name, e.g. 'Mild Steel'; required unless revise gives it")] string material = null,
            [Description("Thickness in the drawing's units, greater than zero; required unless revise gives it")] double? thickness = null,
            [Description("Grade, e.g. 'HR' or '304' (optional)")] string grade = null,
            [Description("Drawing name (defaults to the file name without extension, or the revised drawing's name)")] string name = null,
            [Description("Customer (optional)")] string customer = null,
            [Description("Notes (optional)")] string notes = null,
            [Description("Units of the drawing: 'inches' or 'millimeters' (default inches, or the revised drawing's)")] string units = null,
            [Description("Cut type: Laser, Waterjet or Plasma (default Laser, or the revised drawing's)")] string cutType = null,
            [Description("Library drawing id or exact name to save this file as the next revision of (new geometry and details); omitted details keep that drawing's values (optional)")] string revise = null,
            [Description("Add a separate drawing even when an active library drawing already has this name (default false)")] bool allowDuplicate = false,
            [Description("Allow a material or grade no library drawing uses yet (default false)")] bool newMaterial = false,
            [Description("How many of an SVG's units make an inch; required only when the file does not state its real-world size")] double? svgUnitsPerInch = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(path) || !System.IO.File.Exists(path))
                    return Error($"file not found: {path}");
                if (thickness is { } t && (!double.IsFinite(t) || t <= 0))
                    return Error("thickness must be a number greater than zero.");
                if (name != null && name.Trim().Length == 0)
                    return Error("name cannot be blank.");
                if (revise != null && allowDuplicate)
                    return Error("Pass revise or allowDuplicate, not both.");

                DrawingLibraryRecord target = null;
                if (revise != null)
                {
                    var (found, reviseError) = await ResolveDrawingAsync(revise, cancellationToken);
                    if (found == null)
                        return Error(reviseError);
                    if (found.Archived)
                        return Error($"'{found.Name}' is archived; restore it on the desktop before revising it.");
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
                var (spelled, spellError) = SpellMaterial(choices, materialName,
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
                sb.AppendLine($"Id: {saved.Id}");
                sb.AppendLine($"Name: {saved.Name}");
                sb.AppendLine($"Revision: {saved.Revision}");
                sb.AppendLine($"Bounding box: {Number(size.X)} x {Number(size.Y)} {(drawingUnits == Units.Millimeters ? "mm" : "in")} (X by Y)");
                sb.AppendLine(DescribeDrawing(saved));
                if (target != null)
                    sb.AppendLine("Nests that already hold this drawing keep the revision they copied.");
                return sb.ToString();
            });

        [McpServerTool(Name = "update_nest")]
        [Description("Change any of a saved nest's plain fields on the nest server in one call, as the desktop's Edit Nest dialog does: status, notes, customer, job number, name, material, grade, thickness and thickness name. When a nest's parts were moved into another nest, give mergedInto to mark it Superseded and note which nest took them. Saves one new revision whose archive (nest.json) and server record agree on every field; nothing is saved when nothing differs. Omitted fields keep their current value. Refused if someone saved the nest since it was read or since the given revision, and a new name is refused when another nest already has it. Only material, grade, thickness and thickness name touch anything beyond the nest's own fields: a new material, grade or thickness clears the plates' MaterialLedger stock codes, a new thickness clears the thickness name unless one is given, and every drawing the nest holds gets the nest's material and grade (reports and quote packages group by them), even when the nest itself already had them; their library links still name the revision they were copied from, and the result lists links whose details differ. Material and grade must be spelled as some library drawing already spells them unless newMaterial is true. The result lists each field that changed, old -> new.")]
        public Task<string> UpdateNest(
            [Description("Nest id, or its exact name (e.g. N26-0001)")] string nest,
            [Description("New material name, e.g. 'Stainless Steel' (optional)")] string material = null,
            [Description("New grade, e.g. '304'; empty string clears it (optional)")] string grade = null,
            [Description("New thickness in the nest's units, greater than zero (optional)")] double? thickness = null,
            [Description("The shop's name for the thickness, e.g. '10 ga'; empty string clears it (optional)")] string thicknessName = null,
            [Description("Allow a material or grade no library drawing uses yet (default false)")] bool newMaterial = false,
            [Description("New status: Draft, Quote, ToBeCut (sent out or released to the floor), HasBeenCut (parts came back) or Superseded (parts moved into another nest, or another nest replaced it; never cut as saved); case, spaces, dashes and underscores are ignored ('to be cut') (optional)")] string status = null,
            [Description("New notes (job, PO, parts list...), replacing the current notes; empty string clears them (optional)")] string notes = null,
            [Description("New customer; empty string clears it (optional)")] string customer = null,
            [Description("New job number, or several separated by commas; empty string clears it (optional)")] string jobNumber = null,
            [Description("New nest name; refused if another nest already has it (optional)")] string name = null,
            [Description("The revision you last read (optional); refused if the nest has been saved since")] int? revision = null,
            [Description("Id or exact name of the live nest this one's parts were moved into (optional). Sets the status to Superseded and adds the line 'Superseded: merged into <name>' to the notes (after any new notes given); refused with any other status, or when that nest is not on the server")] string mergedInto = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var materialGiven = material != null || grade != null || thickness != null || thicknessName != null;
                if (!materialGiven && status == null && notes == null && customer == null && jobNumber == null && name == null
                    && mergedInto == null)
                    return Error("Give a field to change: status, notes, customer, jobNumber, name, material, grade, thickness, thicknessName or mergedInto.");
                if (thickness is { } t && (!double.IsFinite(t) || t <= 0))
                    return Error("thickness must be a number greater than zero.");
                NestStatus? newStatus = null;
                if (status != null)
                {
                    if (!TryParseStatus(status, out var parsed))
                        return Error($"'{status}' is not a status; use Draft, Quote, ToBeCut, HasBeenCut or Superseded.");
                    newStatus = parsed;
                }
                if (mergedInto != null)
                {
                    if (string.IsNullOrWhiteSpace(mergedInto))
                        return Error("mergedInto cannot be blank.");
                    if (newStatus is { } other && other != NestStatus.Superseded)
                        return Error($"mergedInto marks the nest Superseded; it cannot also be {NestStatuses.DisplayName(other)}.");
                    newStatus = NestStatus.Superseded;
                }
                var newName = name?.Trim();
                if (newName is { Length: 0 })
                    return Error("name cannot be blank.");

                var (record, error) = await ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                if (revision is { } expected && expected != record.Revision)
                    return Error(SavedSince(record.Name, expected, record.Revision));
                string mergedNote = null;
                if (mergedInto != null)
                {
                    var (target, targetError) = await ResolveNestAsync(mergedInto.Trim(), cancellationToken);
                    if (target == null)
                        return Error($"mergedInto: {targetError}");
                    if (target.Id == record.Id)
                        return Error("mergedInto names this same nest.");
                    mergedNote = NestStatuses.MergedIntoNote(target.Name);
                }
                if (newName != null && !string.Equals(newName, record.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var clash = await FindNestNamedAsync(newName, record.Id, cancellationToken);
                    if (clash != null)
                        return Error($"Another nest is already named '{clash.Name}' (id {clash.Id}); nothing was changed.");
                }
                var archive = await _server.Nests.GetFileAsync(record.Id, cancellationToken);
                if (archive == null)
                    return Error($"'{record.Name}' has no archive on the server.");
                var read = SheetSizeTrials.Read(archive);
                // The archive can lag the record (a metadata-only save); the record is authoritative.
                var archived = NestInfoValues.FromNest(read);
                NestRecordFactory.ApplyMetadata(read, record);
                var before = NestInfoValues.FromNest(read);

                var values = before with
                {
                    Status = newStatus ?? before.Status,
                    Notes = notes ?? before.Notes,
                    Customer = customer?.Trim() ?? before.Customer,
                    JobNumber = jobNumber?.Trim() ?? before.JobNumber,
                    Name = newName ?? before.Name,
                };
                if (mergedNote != null)
                    values = values with { Notes = AppendNoteLine(values.Notes, mergedNote) };
                if (material != null || grade != null)
                {
                    var choices = await DrawingLibraryChoices.LoadAsync(_server.Library, read.Units, null, null, cancellationToken);
                    var (spelled, spellError) = SpellMaterial(choices, material ?? before.MaterialName,
                        grade ?? before.MaterialGrade, newMaterial);
                    if (spellError != null)
                        return Error(spellError);
                    values = values with { MaterialName = spelled.Material, MaterialGrade = spelled.Grade };
                }
                if (thickness != null || thicknessName != null)
                {
                    var newThickness = thickness ?? before.Thickness;
                    values = values with
                    {
                        Thickness = newThickness,
                        // A new thickness clears the name of the old one, as the nest itself does.
                        ThicknessName = thicknessName?.Trim() ?? (newThickness == before.Thickness ? before.ThicknessName : ""),
                    };
                }

                var units = read.Units;
                var changes = new List<string>();
                var caughtUp = new List<string>();
                void Compare(string label, bool given, string archivedText, string old, string now)
                {
                    if (old != now)
                        changes.Add($"- {label}: {old} -> {now}");
                    else if (given && archivedText != now)
                        caughtUp.Add($"{label} (its archive said {archivedText})");
                }
                string Thick(double value) => $"{Number(value)} {(units == Units.Millimeters ? "mm" : "in")}";
                Compare("Name", newName != null, Quoted(archived.Name), Quoted(before.Name), Quoted(values.Name));
                Compare("Status", newStatus != null, NestStatuses.DisplayName(archived.Status),
                    NestStatuses.DisplayName(before.Status), NestStatuses.DisplayName(values.Status));
                Compare("Customer", customer != null, Quoted(archived.Customer), Quoted(before.Customer), Quoted(values.Customer));
                Compare("Job number", jobNumber != null, Quoted(archived.JobNumber), Quoted(before.JobNumber), Quoted(values.JobNumber));
                Compare("Notes", notes != null || mergedNote != null, Quoted(archived.Notes), Quoted(before.Notes), Quoted(values.Notes));
                Compare("Material", material != null, Quoted(archived.MaterialName), Quoted(before.MaterialName), Quoted(values.MaterialName));
                Compare("Grade", grade != null, Quoted(archived.MaterialGrade), Quoted(before.MaterialGrade), Quoted(values.MaterialGrade));
                Compare("Thickness", thickness != null, Thick(archived.Thickness), Thick(before.Thickness), Thick(values.Thickness));
                Compare("Thickness name", thicknessName != null, Quoted(archived.ThicknessName), Quoted(before.ThicknessName), Quoted(values.ThicknessName));

                values.ApplyTo(read);
                // Edit Nest changes only the nest; the drawings it holds follow its material here so
                // they agree with it. Status, notes, customer, job number and name leave them alone.
                var drawingsChanged = materialGiven ? NestMaterialSelection.ApplyToDrawings(read) : Array.Empty<Drawing>();
                if (changes.Count == 0 && caughtUp.Count == 0 && drawingsChanged.Count == 0)
                    return $"Nothing to change; {record.Name} stays at revision {record.Revision} "
                        + $"({NestStatuses.DisplayName(before.Status)}, {Material(before.MaterialName, before.MaterialGrade, before.Thickness, units)}).";

                var bytes = SheetSizeTrials.Write(read);
                NestRecord saved;
                try
                {
                    // If-Match: the server refuses the save when the nest has moved past this revision.
                    saved = await _server.Nests.UpdateFileAsync(record.Id, bytes,
                        NestRecordFactory.FromNest(read, record.Id, bytes.LongLength), record.Revision, cancellationToken);
                }
                catch (IOException)
                {
                    var now = await _server.Nests.GetMetadataAsync(record.Id, cancellationToken);
                    if (now == null || now.Revision == record.Revision)
                        throw;
                    return Error(SavedSince(record.Name, record.Revision, now.Revision));
                }

                var sb = new StringBuilder();
                sb.AppendLine($"Saved {saved.Name} revision {saved.Revision} (id {saved.Id}, {NestStatuses.DisplayName(saved.Status)}).");
                foreach (var change in changes)
                    sb.AppendLine(change);
                if (caughtUp.Count > 0)
                    sb.AppendLine("The archive now agrees with the record on: " + string.Join("; ", caughtUp) + ".");
                if (!materialGiven)
                    return sb.ToString();
                sb.AppendLine($"Now: {Material(saved.Material, saved.MaterialGrade, saved.Thickness, saved.Units)}"
                    + (saved.ThicknessName.Length > 0 ? $" ({saved.ThicknessName})" : ""));
                if (drawingsChanged.Count > 0)
                    sb.AppendLine($"Drawings given the nest's material: {drawingsChanged.Count} of {read.Drawings.Count} ("
                        + string.Join(", ", drawingsChanged.Select(d => d.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)) + ").");
                var differ = read.Drawings
                    .Where(d => !d.IsCutOff && d.Library is { } link && !SameMaterial(link, saved))
                    .OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (differ.Count > 0)
                {
                    sb.AppendLine("These drawings' library links name a revision with other details (update_drawing changes the library copy):");
                    foreach (var d in differ)
                        sb.AppendLine($"- {d.Name}: {Material(d.Library.MaterialName, d.Library.MaterialGrade, d.Library.Thickness, d.Library.Units)} (library rev {d.Library.Revision})");
                }
                return sb.ToString();
            });

        private static string SavedSince(string name, int expected, int now) =>
            $"Someone saved {name} since revision {expected} (now revision {now}); nothing was changed. Read it again and retry.";

        // Adds a line to the notes unless they already hold it, so a repeated call changes nothing.
        private static string AppendNoteLine(string notes, string line)
        {
            var current = (notes ?? "").TrimEnd();
            if (current.Split('\n').Any(l => string.Equals(l.Trim(), line, StringComparison.OrdinalIgnoreCase)))
                return notes;
            return current.Length == 0 ? line : current + Environment.NewLine + line;
        }

        private static string Quoted(string text) => string.IsNullOrEmpty(text) ? "(blank)" : $"\"{text}\"";

        // Another live nest already holding this name, ignoring case; null when none does.
        private async Task<NestRecord> FindNestNamedAsync(string name, Guid exceptId, CancellationToken cancellationToken)
        {
            var page = await _server.Nests.QueryAsync(new NestQuery { Search = name, Limit = NestQuery.MaxLimit }, cancellationToken);
            return page.Items.FirstOrDefault(n => !n.Deleted && n.Id != exceptId
                && string.Equals(n.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// A status as the nest server's queries read one (letters only, case ignored), after
        /// dropping spaces, dashes and underscores so "to be cut" reads as ToBeCut.
        /// </summary>
        private static bool TryParseStatus(string text, out NestStatus status)
        {
            status = default;
            var letters = new string((text ?? "").Where(c => c is not (' ' or '-' or '_')).ToArray());
            return letters.Length > 0
                && letters.All(char.IsAsciiLetter)
                && Enum.TryParse(letters, ignoreCase: true, out status)
                && Enum.IsDefined(status);
        }

        [McpServerTool(Name = "search_sets")]
        [Description("Search the nest server's drawing sets (assemblies/kits of library drawings) by name text and customer.")]
        public Task<string> SearchSets(
            [Description("Text to search for in set names (optional)")] string search = null,
            [Description("Customer (optional)")] string customer = null,
            [Description("Include archived sets (default false)")] bool includeArchived = false,
            [Description("Results to skip (default 0)")] int offset = 0,
            [Description("Most results to return (default 50, at most 500)")] int limit = 50,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var page = await _server.Sets.QueryAsync(new DrawingSetQuery
                {
                    Search = search ?? "",
                    Customer = customer ?? "",
                    IncludeArchived = includeArchived,
                    Offset = System.Math.Max(0, offset),
                    Limit = System.Math.Clamp(limit, 1, DrawingSetQuery.MaxLimit),
                }, cancellationToken);
                return FormatPage(page, page.Items, "sets", DescribeSet);
            });

        [McpServerTool(Name = "get_set")]
        [Description("One drawing set by id or exact name, with every member's drawing, quantity per kit, material and thickness.")]
        public Task<string> GetSet(
            [Description("Set id, or its exact name")] string set,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (record, error) = await ResolveSetAsync(set, cancellationToken);
                return record == null ? Error(error) : FormatSet(record);
            });

        [McpServerTool(Name = "create_set")]
        [Description("Create a drawing set on the nest server from library drawings and per-kit quantities. Refuses a name another set already has.")]
        public Task<string> CreateSet(
            [Description("Set name, e.g. '1003 A21 Lower element rack'")] string name,
            [Description("Members: [{\"drawing\": id or exact name, \"quantity\": per kit}]")] DrawingQuantityInput[] members,
            [Description("Customer (optional)")] string customer = null,
            [Description("Notes (optional)")] string notes = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                    return Error("A set needs a name.");
                var existing = await FindSetsByNameAsync(name.Trim(), cancellationToken);
                if (existing.Count > 0)
                    return Error($"A set named '{existing[0].Name}' already exists (id {existing[0].Id}). Use update_set to change it.");
                var (resolved, error) = await ResolveMembersAsync(members, cancellationToken);
                if (resolved == null)
                    return Error(error);
                var created = await _server.Sets.CreateAsync(new DrawingSetRecord
                {
                    Id = Guid.NewGuid(),
                    Name = name.Trim(),
                    Customer = customer?.Trim() ?? "",
                    Notes = notes ?? "",
                    SavedBy = _server.UserName,
                    Members = resolved,
                }, cancellationToken);
                var stored = await _server.Sets.GetAsync(created.Id, cancellationToken) ?? created;
                return "Created set.\n" + FormatSet(stored);
            });

        [McpServerTool(Name = "update_set")]
        [Description("Change a drawing set: rename it, change its customer, notes or members, or archive or restore it. Omitted fields keep their current value; members, when given, replace the whole list. Archiving hides the set by default and keeps releases already made. An archived set's details can be changed only together with archived: false, which restores it first; details and archiving together save two revisions (the edit, then the archive). Nothing is saved when nothing differs. The result lists each field that changed, old -> new.")]
        public Task<string> UpdateSet(
            [Description("Set id, or its exact name")] string set,
            [Description("New name (optional)")] string name = null,
            [Description("New customer (optional)")] string customer = null,
            [Description("New notes (optional)")] string notes = null,
            [Description("New member list, replacing the current one: [{\"drawing\": id or exact name, \"quantity\": per kit}] (optional)")] DrawingQuantityInput[] members = null,
            [Description("true archives the set, false restores it; omit to leave it as it is (optional)")] bool? archived = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (current, error) = await ResolveSetAsync(set, cancellationToken);
                if (current == null)
                    return Error(error);
                if (name != null && !string.Equals(name.Trim(), current.Name, StringComparison.OrdinalIgnoreCase)
                    && (await FindSetsByNameAsync(name.Trim(), cancellationToken)).FirstOrDefault(s => s.Id != current.Id) is { } clash)
                    return Error($"Another set is already named '{clash.Name}' (id {clash.Id}).");

                IReadOnlyList<DrawingSetMember> newMembers = current.Members
                    .Select(m => new DrawingSetMember { DrawingId = m.DrawingId, Quantity = m.Quantity }).ToList();
                if (members != null)
                {
                    var (resolved, memberError) = await ResolveMembersAsync(members, cancellationToken);
                    if (resolved == null)
                        return Error(memberError);
                    newMembers = resolved;
                }

                var newName = name?.Trim() ?? current.Name;
                var newCustomer = customer?.Trim() ?? current.Customer;
                var newNotes = notes ?? current.Notes;
                var changes = new List<string>();
                if (newName != current.Name)
                    changes.Add($"- Name: {Quoted(current.Name)} -> {Quoted(newName)}");
                if (newCustomer != current.Customer)
                    changes.Add($"- Customer: {Quoted(current.Customer)} -> {Quoted(newCustomer)}");
                if (newNotes != current.Notes)
                    changes.Add($"- Notes: {Quoted(current.Notes)} -> {Quoted(newNotes)}");
                if (!newMembers.Select(m => (m.DrawingId, m.Quantity)).SequenceEqual(current.Members.Select(m => (m.DrawingId, m.Quantity))))
                    changes.Add($"- Members: {current.Members.Count} ({current.Members.Sum(m => m.Quantity)} per kit) -> "
                        + $"{newMembers.Count} ({newMembers.Sum(m => m.Quantity)} per kit)");
                var archive = archived ?? current.Archived;
                var archiveChanged = archive != current.Archived;
                if (changes.Count == 0 && !archiveChanged)
                    return $"Nothing to change; '{current.Name}' stays at revision {current.Revision}"
                        + (current.Archived ? " (archived)." : ".");
                if (changes.Count > 0 && archive && current.Archived)
                    return Error($"'{current.Name}' is archived; pass archived: false to restore it and change its details.");

                // The server edits only a live set: restore before an edit, archive after one.
                var saved = current;
                if (archiveChanged && !archive)
                    saved = await _server.Sets.RestoreAsync(saved.Id, saved.Revision, cancellationToken);
                if (changes.Count > 0)
                    saved = await _server.Sets.UpdateAsync(saved.Id, new DrawingSetRecord
                    {
                        Id = saved.Id,
                        Name = newName,
                        Customer = newCustomer,
                        Notes = newNotes,
                        Archived = saved.Archived,
                        SavedBy = _server.UserName,
                        Members = newMembers,
                    }, saved.Revision, cancellationToken);
                if (archiveChanged && archive)
                    saved = await _server.Sets.ArchiveAsync(saved.Id, saved.Revision, cancellationToken);
                if (archiveChanged)
                    changes.Add($"- Archived: {(current.Archived ? "yes" : "no")} -> {(archive ? "yes" : "no")}");

                var stored = await _server.Sets.GetAsync(saved.Id, cancellationToken) ?? saved;
                return $"Saved revision {stored.Revision}.\n" + string.Join("\n", changes) + "\n" + FormatSet(stored);
            });

        [McpServerTool(Name = "plan_release")]
        [Description("Read-only preview of a release (Make Nests): sets x kits plus drawings on their own x quantity, split into material groups (material, grade, thickness, units, cut type) with each group's parts and quantities, refusals, warnings and the Draft nests it could merge into. Nothing is created.")]
        public Task<string> PlanRelease(
            [Description("Sets to release: [{\"set\": id or exact name, \"quantity\": kits}] (optional)")] ReleaseSetInput[] sets = null,
            [Description("Library drawings to release on their own: [{\"drawing\": id or exact name, \"quantity\": n}] (optional)")] DrawingQuantityInput[] drawings = null,
            [Description("Include archived drawings (default false: they are skipped)")] bool includeArchived = false,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (plan, error) = await BuildPlanAsync(sets, drawings, includeArchived, cancellationToken);
                if (plan == null)
                    return Error(error);
                var sb = new StringBuilder();
                await AppendPlanAsync(sb, plan, cancellationToken);
                return sb.ToString();
            });

        [McpServerTool(Name = "make_nests")]
        [Description("Release sets and drawings as the desktop's Make Nests does: one Draft nest per material group, new (named by the server, set up as File > New) or merged into a named draft, nested after release with the desktop's engine (MaterialLedger stock first when set up on this PC), saved to the nest server and recorded as one release. Returns each group's nest name, id, revision, sheets, utilization and unplaced parts, and the release id (undo_release undoes it). Refuses everything when any group cannot be released, unless skipRefusedGroups.")]
        public Task<string> MakeNests(
            [Description("Sets to release: [{\"set\": id or exact name, \"quantity\": kits}] (optional)")] ReleaseSetInput[] sets = null,
            [Description("Library drawings to release on their own: [{\"drawing\": id or exact name, \"quantity\": n}] (optional)")] DrawingQuantityInput[] drawings = null,
            [Description("Release notes, e.g. job numbers (optional)")] string notes = null,
            [Description(SheetSizesHelp)] string[] sheetSizes = null,
            [Description("Groups to merge into existing Draft nests instead of new nests: [{\"group\": key from plan_release, \"draft\": nest id or exact name}] (optional)")] MergeInput[] merge = null,
            [Description("Include archived drawings (default false: they are skipped)")] bool includeArchived = false,
            [Description("Run Auto Nest on each nest before saving (default true)")] bool nestAfterRelease = true,
            [Description("Offer MaterialLedger stock first when it is set up on this PC (default true)")] bool useLedger = true,
            [Description("Release the groups that can be and leave out refused ones (default false: refuse all)")] bool skipRefusedGroups = false,
            [Description("Whole-job engine name (optional; default: the engine last chosen on the desktop)")] string engine = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var engineName = _server.ResolveEngine(engine, out var engineError);
                if (engineName == null)
                    return Error(engineError);
                var sizes = SheetSizes.Parse(sheetSizes, out var sizeError);
                if (sizes == null)
                    return Error(sizeError);
                var (plan, error) = await BuildPlanAsync(sets, drawings, includeArchived, cancellationToken);
                if (plan == null)
                    return Error(error);
                var refused = plan.Groups.Where(g => !g.CanRelease).ToList();
                var chosen = plan.Groups.Where(g => g.CanRelease).ToList();
                if (chosen.Count == 0 || (refused.Count > 0 && !skipRefusedGroups))
                {
                    var why = new StringBuilder("Error: nothing was released. ");
                    why.AppendLine(chosen.Count == 0 ? "No group can be released." : "Some groups cannot be released (pass skipRefusedGroups to release the rest).");
                    foreach (var group in refused)
                        why.AppendLine($"- {group.Key}: {group.Refusal}");
                    return why.ToString();
                }

                var merges = new Dictionary<SetReleaseGroup, NestRecord>();
                foreach (var target in merge ?? Array.Empty<MergeInput>())
                {
                    var group = chosen.FirstOrDefault(g => string.Equals(g.Key, target?.Group?.Trim(), StringComparison.OrdinalIgnoreCase));
                    if (group == null)
                        return Error($"No releasable group '{target?.Group}'. Groups: {string.Join(", ", chosen.Select(g => g.Key))}.");
                    if (merges.ContainsKey(group))
                        return Error($"Group '{group.Key}' is merged twice.");
                    var (draft, draftError) = await ResolveNestAsync(target.Draft, cancellationToken);
                    if (draft == null)
                        return Error(draftError);
                    merges[group] = draft;
                }

                var ledger = nestAfterRelease && useLedger ? _server.CreateLedger(Guid.Empty) : null;
                var trials = new Dictionary<Nest, SheetTrialOutcome>(ReferenceEqualityComparer.Instance);
                var session = new SetReleaseSession(_server.Sets, _server.Library, _server.Nests, _server.ServerUrl,
                    ReadPackage, SheetSizeTrials.Write,
                    async (group, _) =>
                    {
                        var made = await _server.CreateNestAsync(group);
                        if (made.Warning != null)
                            Warnings(made.Nest).Add(made.Warning);
                        return made.Nest;
                    },
                    SheetSizeTrials.Read,
                    !nestAfterRelease ? null : async (nest, token) =>
                    {
                        var outcome = await SheetSizeTrials.NestAsync(nest, sizes, ledger, engineName, token);
                        trials[nest] = outcome;
                        return new SetReleaseRenest(outcome.Nested, outcome.Note);
                    });

                var result = await session.RunAsync(plan, chosen, _server.UserName, notes ?? "", null, cancellationToken, merges);

                var sb = new StringBuilder();
                if (result.Release != null)
                    sb.AppendLine($"Release {result.Release.Id} recorded ({result.Created.Count} nest(s)).");
                else if (result.ReleaseError.Length > 0)
                    sb.AppendLine($"Release NOT recorded: {result.ReleaseError}");
                else
                    sb.AppendLine(result.Canceled ? "Canceled; the release was not recorded." : "The release was not recorded.");
                if (nestAfterRelease)
                    sb.AppendLine($"Engine: {engineName}. MaterialLedger: {(ledger != null ? "offered first" : useLedger ? "not set up on this PC, sheet sizes only" : "not used")}.");
                foreach (var group in result.Groups)
                {
                    sb.AppendLine();
                    sb.AppendLine($"Group {group.Group.Key}: {group.Outcome}");
                    if (group.Error.Length > 0)
                        sb.AppendLine($"  {group.Error}");
                    if (group.Record != null)
                        sb.AppendLine($"  Nest {group.Record.Name} | id {group.Record.Id} | revision {group.Record.Revision}"
                            + (group.MergedInto != null ? $" | merged into revision {group.MergedInto.Revision}" : " | new"));
                    if (group.Nest != null)
                    {
                        AppendLayout(sb, group.Nest, "  ");
                        if (trials.TryGetValue(group.Nest, out var outcome) && outcome.Trials.Count > 1)
                        {
                            sb.AppendLine($"  Sheet sizes tried (chose {outcome.Chosen.Name}):");
                            foreach (var trial in outcome.Trials)
                                sb.AppendLine("    " + trial.Describe());
                        }
                        foreach (var warning in Warnings(group.Nest))
                            sb.AppendLine($"  Warning: {warning}");
                    }
                    foreach (var warning in group.Warnings)
                        sb.AppendLine($"  Note: {warning}");
                }
                foreach (var group in refused)
                    sb.AppendLine($"\nGroup {group.Key}: not released: {group.Refusal}");
                return sb.ToString();
            });

        [McpServerTool(Name = "renest_nest")]
        [Description("Re-nest a Draft or Quote nest on the nest server from scratch (every plate removed, every drawing's required quantity nested again), optionally on the best of several sheet sizes, and save it as a new revision only when every part is placed and a layout was kept; the save is refused if someone saved the nest since it was read.")]
        public Task<string> RenestNest(
            [Description("Nest id, or its exact name (e.g. N26-0001)")] string nest,
            [Description(SheetSizesHelp)] string[] sheetSizes = null,
            [Description("Save the result as a new revision (default true); false only reports what it would be")] bool save = true,
            [Description("Offer MaterialLedger stock first when it is set up on this PC (default true)")] bool useLedger = true,
            [Description("Whole-job engine name (optional; default: the engine last chosen on the desktop)")] string engine = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var engineName = _server.ResolveEngine(engine, out var engineError);
                if (engineName == null)
                    return Error(engineError);
                var sizes = SheetSizes.Parse(sheetSizes, out var sizeError);
                if (sizes == null)
                    return Error(sizeError);
                var (record, error) = await ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                if (record.Status is not (NestStatus.Draft or NestStatus.Quote))
                    return Error($"'{record.Name}' is {record.Status}; only Draft and Quote nests are re-nested.");
                var archive = await _server.Nests.GetFileAsync(record.Id, cancellationToken);
                if (archive == null)
                    return Error($"'{record.Name}' has no archive on the server.");

                var ledger = useLedger ? _server.CreateLedger(record.Id) : null;
                var (renested, outcome) = await SheetSizeTrials.NestCopyAsync(archive,
                    copy => NestRecordFactory.ApplyMetadata(copy, record), sizes, ledger, engineName, cancellationToken);

                var sb = new StringBuilder();
                sb.AppendLine($"{record.Name} | id {record.Id} | revision {record.Revision} | engine {engineName}");
                if (outcome.Trials.Count > 1)
                {
                    sb.AppendLine($"Sheet sizes tried (chose {outcome.Chosen.Name}):");
                    foreach (var trial in outcome.Trials)
                        sb.AppendLine("  " + trial.Describe());
                }
                if (outcome.Note.Length > 0)
                    sb.AppendLine($"Auto Nest: {outcome.Note}");
                AppendLayout(sb, renested, "");

                if (!save)
                    return sb.AppendLine("Not saved (save=false).").ToString();
                if (!outcome.Nested)
                    return sb.AppendLine("Not saved: no layout was kept.").ToString();
                if (outcome.Chosen.Unplaced > 0)
                    return sb.AppendLine($"Not saved: {outcome.Chosen.Unplaced} part(s) unplaced.").ToString();

                var bytes = SheetSizeTrials.Write(renested);
                var saved = await _server.Nests.UpdateFileAsync(record.Id, bytes,
                    NestRecordFactory.FromNest(renested, record.Id, bytes.LongLength), record.Revision, cancellationToken);
                return sb.AppendLine($"Saved revision {saved.Revision} ({saved.PlateCount} plate(s), {saved.PartCount} part(s)).").ToString();
            });

        [McpServerTool(Name = "nest_summary")]
        [Description("A saved nest on the nest server: status, material, sheets with sizes and utilization, and each drawing's required and nested quantities.")]
        public Task<string> NestSummary(
            [Description("Nest id, or its exact name (e.g. N26-0001)")] string nest,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (record, error) = await ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                var archive = await _server.Nests.GetFileAsync(record.Id, cancellationToken);
                if (archive == null)
                    return Error($"'{record.Name}' has no archive on the server.");
                var read = SheetSizeTrials.Read(archive);
                var sb = new StringBuilder();
                sb.AppendLine($"{record.Name} | id {record.Id} | revision {record.Revision} | {record.Status}");
                sb.AppendLine($"Material: {Material(record.Material, record.MaterialGrade, record.Thickness, read.Units)} | customer {Blank(record.Customer)} | job {Blank(record.JobNumber)} | made by {Blank(record.MadeBy)}");
                if (record.Comments.Length > 0)
                    sb.AppendLine($"Comments: {record.Comments}");
                sb.AppendLine($"Plate defaults: {SheetSizes.Format(read.PlateDefaults.Size)}"
                    + (read.PlateOptions.Count > 0 ? $"; options {string.Join(", ", read.PlateOptions.Select(o => SheetSizes.Format(new Size(o.Width, o.Length))))}" : ""));
                AppendLayout(sb, read, "");
                sb.AppendLine("Drawings (required / nested):");
                foreach (var drawing in read.Drawings.Where(d => !d.IsCutOff).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                    sb.AppendLine($"  {drawing.Name}: {drawing.Quantity.Required} / {drawing.Quantity.Nested}");
                return sb.ToString();
            });

        [McpServerTool(Name = "open_nest")]
        [Description("Open a saved nest from the nest server into the session, replacing the loaded nest, to plan, post or export it as load_nest does a file. The server copy is never changed: save_nest writes a .nest file.")]
        public Task<string> OpenSavedNest(
            [Description("Nest id, or its exact name (e.g. N26-2CM)")] string nest,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                var (record, error) = await ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                var archive = await _server.Nests.GetFileAsync(record.Id, cancellationToken);
                if (archive == null)
                    return Error($"'{record.Name}' has no archive on the server.");
                Nest opened;
                using (var stream = new MemoryStream(archive))
                    opened = new NestReader(stream) { BestFitStore = BestFitCacheStore.Shared }.Read();
                NestRecordFactory.ApplyMetadata(opened, record);
                _session.Nest = opened;
                _session.CuttingProposal = null;

                var sb = new StringBuilder();
                sb.AppendLine($"Opened {record.Name} | id {record.Id} | revision {record.Revision} | {record.Status}");
                sb.AppendLine($"Material: {Material(record.Material, record.MaterialGrade, record.Thickness, opened.Units)} | units {opened.Units}");
                for (var i = 0; i < opened.Plates.Count; i++)
                {
                    var plate = opened.Plates[i];
                    sb.AppendLine($"  Plate {i}: {SheetSizes.Format(plate.Size)}, parts={plate.Parts.Count}, utilization={plate.Utilization():P1}");
                }
                sb.AppendLine($"Drawings: {opened.Drawings.Count(d => !d.IsCutOff)}");
                return sb.ToString();
            });

        [McpServerTool(Name = "get_release")]
        [Description("One release by id: its sets and drawings, notes, and each nest it created or merged into, with undo state.")]
        public Task<string> GetRelease(
            [Description("Release id (make_nests prints it)")] string release,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                if (!Guid.TryParse(release, out var id))
                    return Error($"'{release}' is not a release id.");
                var record = await _server.Sets.GetReleaseAsync(id, cancellationToken);
                return record == null ? Error($"Release {id} is not on the nest server.") : FormatRelease(record);
            });

        [McpServerTool(Name = "undo_release")]
        [Description("Undo a release, all or nothing: nests it created are deleted (recoverable on the server) and drafts it merged into are restored to their earlier revision. Refused when a nest changed since the release unless that nest is listed in skipNests, which leaves it as it is.")]
        public Task<string> UndoRelease(
            [Description("Release id (make_nests prints it)")] string release,
            [Description("Nest ids to leave as they are because they changed since the release (optional)")] string[] skipNests = null,
            CancellationToken cancellationToken = default) =>
            RunAsync(async () =>
            {
                if (!Guid.TryParse(release, out var id))
                    return Error($"'{release}' is not a release id.");
                var skip = new List<Guid>();
                foreach (var text in skipNests ?? Array.Empty<string>())
                {
                    if (!Guid.TryParse(text, out var nestId))
                        return Error($"'{text}' is not a nest id.");
                    skip.Add(nestId);
                }
                try
                {
                    var undone = await _server.Sets.UndoReleaseAsync(id,
                        new SetReleaseUndoRequest { UndoneBy = _server.UserName, SkipNests = skip }, cancellationToken);
                    return "Undone.\n" + FormatRelease(undone);
                }
                catch (SetReleaseUndoConflictException ex)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine(ex.Conflict.Reason == SetReleaseUndoRefusal.AlreadyUndone
                        ? "Error: the release is already undone."
                        : "Error: nothing was undone; these nests changed since the release (list them in skipNests to leave them as they are):");
                    foreach (var changed in ex.Conflict.ChangedNests)
                        sb.AppendLine($"- {changed.Name} | id {changed.Id} | now revision {changed.Revision}{(changed.Deleted ? " (deleted)" : "")}");
                    return sb.ToString();
                }
            });

        // --- Shared steps ---

        /// <summary>
        /// The library <paramref name="sets"/> and <paramref name="drawings"/> as Make Nests takes
        /// them (resolved by id or exact name and checked by <see cref="SetReleasePlan"/>), for a set
        /// estimate, without packages. Only reads the server; null and an error when a set or
        /// drawing cannot be read or the lines break Make Nests' limits.
        /// </summary>
        internal async Task<(Desktop.Estimating.SetEstimateLibrary Library, string Error)> LibraryLinesAsync(
            ReleaseSetInput[] sets, DrawingQuantityInput[] drawings, bool includeArchived, CancellationToken cancellationToken)
        {
            if (_server.Error != null)
                return (null, _server.Error);
            var (plan, error) = await BuildPlanAsync(sets, drawings, includeArchived, cancellationToken);
            if (plan == null)
                return (null, error);
            return (new Desktop.Estimating.SetEstimateLibrary(plan.Lines, plan.Drawings) { IncludeArchived = includeArchived }, null);
        }

        /// <summary>
        /// Each of <paramref name="records"/>' packages read as Make Nests reads it (copied in as
        /// <see cref="LibraryDrawingInsert"/> copies it, onto a blank nest of its units), by drawing
        /// id. Only reads the server; null and an error when a package cannot be read.
        /// </summary>
        internal async Task<(Dictionary<Guid, Drawing> Packages, List<string> Warnings, string Error)> LibraryPackagesAsync(
            IEnumerable<DrawingLibraryRecord> records, CancellationToken cancellationToken)
        {
            var packages = new Dictionary<Guid, Drawing>();
            var warnings = new List<string>();
            foreach (var record in records)
            {
                if (packages.ContainsKey(record.Id))
                    continue;
                var bytes = await _server.Library.GetRevisionPackageAsync(record.Id, record.Revision, cancellationToken);
                if (bytes == null)
                    return (null, null, $"'{record.Name}' revision {record.Revision} is no longer in the library.");
                var insert = LibraryDrawingInsert.Plan(new Nest { Units = record.Units }, _server.ServerUrl, record,
                    ReadPackage(bytes), 1);
                if (insert.IsRefused)
                    return (null, null, insert.Refusal);
                warnings.AddRange(insert.Warnings);
                packages.Add(record.Id, insert.Drawing);
            }
            return (packages, warnings, null);
        }

        private async Task<(SetReleasePlan Plan, string Error)> BuildPlanAsync(ReleaseSetInput[] sets,
            DrawingQuantityInput[] drawings, bool includeArchived, CancellationToken cancellationToken)
        {
            sets ??= Array.Empty<ReleaseSetInput>();
            drawings ??= Array.Empty<DrawingQuantityInput>();
            if (sets.Length == 0 && drawings.Length == 0)
                return (null, "Give at least one set or drawing to release.");
            var lines = new List<SetReleasePlanLine>();
            foreach (var line in sets)
            {
                var (set, error) = await ResolveSetAsync(line?.Set, cancellationToken);
                if (set == null)
                    return (null, error);
                lines.Add(new SetReleasePlanLine(set, line.Quantity));
            }
            var own = new List<SetReleaseDrawingLine>();
            foreach (var line in drawings)
            {
                var (drawing, error) = await ResolveDrawingAsync(line?.Drawing, cancellationToken);
                if (drawing == null)
                    return (null, error);
                own.Add(new SetReleaseDrawingLine(drawing, line.Quantity));
            }
            try
            {
                return (SetReleasePlan.Build(lines, own, includeArchived), null);
            }
            catch (ArgumentException ex)
            {
                return (null, ex.Message);
            }
        }

        private async Task AppendPlanAsync(StringBuilder sb, SetReleasePlan plan, CancellationToken cancellationToken)
        {
            sb.AppendLine($"Customer: {Blank(plan.Customer)}");
            foreach (var line in plan.Lines)
                sb.AppendLine($"Set {line.Set.Name} (rev {line.Set.Revision}) x {line.Quantity}");
            foreach (var line in plan.Drawings)
                sb.AppendLine($"Drawing {line.Drawing.Name} x {line.Quantity}");
            foreach (var skipped in plan.SkippedArchived)
                sb.AppendLine($"Skipped (archived): {skipped.Drawing?.Name ?? skipped.DrawingId.ToString()}");
            foreach (var group in plan.Groups)
            {
                sb.AppendLine();
                sb.AppendLine($"Group {group.Key}: {(group.CanRelease ? "can be released" : "REFUSED: " + group.Refusal)}");
                sb.AppendLine($"  {Material(group.MaterialName, group.MaterialGrade, group.Thickness, group.Units)} {group.CutType.ToString().ToLowerInvariant()}, {group.TotalQuantity} part(s)");
                foreach (var item in group.Items)
                    sb.AppendLine($"  - {item.Drawing.Name} x {item.Quantity} | id {item.Drawing.Id} rev {item.Drawing.Revision}"
                        + Size(item.Drawing.Geometry));
                foreach (var warning in group.Warnings)
                    sb.AppendLine($"  Warning: {warning}");
                if (!group.CanRelease)
                    continue;
                var drafts = await SetReleasePlan.FindDraftsAsync(_server.Nests, group, 20, cancellationToken);
                sb.AppendLine(drafts.Count == 0
                    ? "  Drafts to merge into: none (a new nest is made)"
                    : "  Drafts to merge into (optional): " + string.Join("; ",
                        drafts.Select(d => $"{d.Name} id {d.Id} rev {d.Revision}, {d.PlateCount} plate(s), {d.PartCount} part(s)")));
            }
        }

        private async Task<(List<DrawingSetMember> Members, string Error)> ResolveMembersAsync(
            DrawingQuantityInput[] members, CancellationToken cancellationToken)
        {
            if (members == null || members.Length == 0)
                return (null, "A set needs at least one member.");
            var resolved = new List<DrawingSetMember>();
            foreach (var member in members)
            {
                var (drawing, error) = await ResolveDrawingAsync(member?.Drawing, cancellationToken);
                if (drawing == null)
                    return (null, error);
                if (member.Quantity < 1 || member.Quantity > DrawingSetRules.MaxQuantity)
                    return (null, $"'{drawing.Name}' needs a quantity from 1 to {DrawingSetRules.MaxQuantity}.");
                if (resolved.Any(m => m.DrawingId == drawing.Id))
                    return (null, $"'{drawing.Name}' is listed twice. List it once with a larger quantity.");
                resolved.Add(new DrawingSetMember { DrawingId = drawing.Id, Quantity = member.Quantity });
            }
            return (resolved, null);
        }

        private async Task<(DrawingLibraryRecord Record, string Error)> ResolveDrawingAsync(string drawing,
            CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(drawing))
                return (null, "A drawing id or name is required.");
            drawing = drawing.Trim();
            if (Guid.TryParse(drawing, out var id))
            {
                var record = await _server.Library.GetAsync(id, cancellationToken);
                return record == null ? (null, $"No library drawing has id {id}.") : (record, null);
            }
            var page = await _server.Library.QueryAsync(new DrawingLibraryQuery
            {
                Search = drawing,
                IncludeArchived = true,
                Limit = DrawingLibraryQuery.MaxLimit,
            }, cancellationToken);
            var exact = page.Items.Where(d => string.Equals(d.Name, drawing, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exact.Count > 1 && exact.Count(d => !d.Archived) == 1)
                exact = exact.Where(d => !d.Archived).ToList();
            return exact.Count switch
            {
                1 => (exact[0], null),
                0 => (null, $"No library drawing is named '{drawing}'." + Similar(page.Items.Select(d => d.Name))),
                _ => (null, $"{exact.Count} library drawings are named '{drawing}'; use an id: "
                    + string.Join("; ", exact.Select(DescribeDrawing))),
            };
        }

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

        private async Task<List<DrawingSetRecord>> FindSetsByNameAsync(string name, CancellationToken cancellationToken)
        {
            var page = await _server.Sets.QueryAsync(new DrawingSetQuery
            {
                Search = name,
                IncludeArchived = true,
                Limit = DrawingSetQuery.MaxLimit,
            }, cancellationToken);
            return page.Items.Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        private async Task<(DrawingSetRecord Record, string Error)> ResolveSetAsync(string set, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(set))
                return (null, "A set id or name is required.");
            set = set.Trim();
            Guid id;
            if (!Guid.TryParse(set, out id))
            {
                var exact = await FindSetsByNameAsync(set, cancellationToken);
                if (exact.Count > 1 && exact.Count(s => !s.Archived) == 1)
                    exact = exact.Where(s => !s.Archived).ToList();
                if (exact.Count == 0)
                {
                    var near = await _server.Sets.QueryAsync(new DrawingSetQuery { Search = set, IncludeArchived = true, Limit = 10 }, cancellationToken);
                    return (null, $"No drawing set is named '{set}'." + Similar(near.Items.Select(s => s.Name)));
                }
                if (exact.Count > 1)
                    return (null, $"{exact.Count} sets are named '{set}'; use an id: " + string.Join("; ", exact.Select(DescribeSet)));
                id = exact[0].Id;
            }
            var record = await _server.Sets.GetAsync(id, cancellationToken);
            return record == null ? (null, $"No drawing set has id {id}.") : (record, null);
        }

        private async Task<(NestRecord Record, string Error)> ResolveNestAsync(string nest, CancellationToken cancellationToken)
        {
            if (string.IsNullOrWhiteSpace(nest))
                return (null, "A nest id or name is required.");
            nest = nest.Trim();
            if (Guid.TryParse(nest, out var id))
            {
                var record = await _server.Nests.GetMetadataAsync(id, cancellationToken);
                return record == null || record.Deleted ? (null, $"No nest has id {id}.") : (record, null);
            }
            var page = await _server.Nests.QueryAsync(new NestQuery { Search = nest, Limit = NestQuery.MaxLimit }, cancellationToken);
            var exact = page.Items.Where(n => !n.Deleted && string.Equals(n.Name, nest, StringComparison.OrdinalIgnoreCase)).ToList();
            return exact.Count switch
            {
                1 => (exact[0], null),
                0 => (null, $"No nest is named '{nest}'." + Similar(page.Items.Select(n => n.Name))),
                _ => (null, $"{exact.Count} nests are named '{nest}'; use an id: "
                    + string.Join("; ", exact.Select(n => $"{n.Name} id {n.Id} ({n.Status}, saved {n.SavedAt:yyyy-MM-dd})"))),
            };
        }

        // The material and grade as the library spells them (matched by SharedListNames.Key), or an
        // error when the library has no such material or grade and newMaterial does not allow one.
        private static ((string Material, string Grade) Spelled, string Error) SpellMaterial(
            DrawingLibraryChoices choices, string material, string grade, bool newMaterial)
        {
            material = (material ?? "").Trim();
            grade = (grade ?? "").Trim();
            if (material.Length == 0)
                return (default, "material cannot be blank.");
            var knownMaterial = choices.FindMaterial(material);
            if (knownMaterial == null && !newMaterial)
                return (default, $"No library drawing uses the material '{material}'. Library materials: "
                    + string.Join(", ", choices.Materials) + ". Pass newMaterial to use a new one.");
            material = knownMaterial ?? material;
            if (grade.Length == 0)
                return ((material, ""), null);
            var grades = choices.GradesOf(material);
            var knownGrade = choices.FindGrade(material, grade);
            if (knownGrade == null && !newMaterial)
                return (default, $"No library drawing of {material} uses the grade '{grade}'. Its grades: "
                    + (grades.Count == 0 ? "(none)" : string.Join(", ", grades)) + ". Pass newMaterial to use a new one.");
            return ((material, knownGrade ?? grade), null);
        }

        private static bool SameMaterial(DrawingLibraryLink link, NestRecord nest) =>
            SharedListNames.Key(link.MaterialName) == SharedListNames.Key(nest.Material)
            && SharedListNames.Key(link.MaterialGrade) == SharedListNames.Key(nest.MaterialGrade)
            && link.Units == nest.Units
            && DrawingLibraryRules.NormalizeThickness(link.Thickness) == DrawingLibraryRules.NormalizeThickness(nest.Thickness);

        private static LibraryPackage ReadPackage(byte[] bytes)
        {
            var contents = OpenNest.IO.DrawingPackage.Read(bytes);
            return new LibraryPackage(bytes, contents.Drawing, contents.Units, contents.Warnings);
        }

        // Warnings raised while making a nest (File > New's unreadable defaults), by nest.
        private readonly Dictionary<Nest, List<string>> _nestWarnings = new(ReferenceEqualityComparer.Instance);

        private List<string> Warnings(Nest nest)
        {
            if (!_nestWarnings.TryGetValue(nest, out var list))
                _nestWarnings[nest] = list = new List<string>();
            return list;
        }

        private async Task<string> RunAsync(Func<Task<string>> action)
        {
            if (_server.Error != null)
                return Error(_server.Error);
            try
            {
                return await action();
            }
            catch (DrawingSetSaveConflictException ex)
            {
                return Error($"Someone saved the set since it was read (now revision {ex.Current.Revision}); nothing was changed. Try again.");
            }
            catch (DrawingLibraryConflictException ex)
            {
                return Error($"Someone saved the drawing since it was read (now revision {ex.Current.Revision}); nothing was changed. Try again.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                return Error(ex.Message);
            }
            finally
            {
                _nestWarnings.Clear();
            }
        }

        // --- Formatting ---

        private static string Error(string message) => "Error: " + message;

        private static string Blank(string text) => string.IsNullOrWhiteSpace(text) ? "(none)" : text;

        private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

        private static string Material(string name, string grade, double thickness, Units units) =>
            string.Join(" ", new[] { name, grade, $"{Number(thickness)} {(units == Units.Millimeters ? "mm" : "in")}" }
                .Where(s => !string.IsNullOrWhiteSpace(s)));

        private static string Size(DrawingGeometrySummary geometry) =>
            geometry is { IsMeasured: true } ? $" | {Number(geometry.Length)} x {Number(geometry.Width)}" : "";

        private static string Similar(IEnumerable<string> names)
        {
            var list = names.Distinct(StringComparer.OrdinalIgnoreCase).Take(10).ToList();
            return list.Count == 0 ? "" : " Similar: " + string.Join(", ", list) + ".";
        }

        // A search result: the page's position in the matches, then one line per record.
        private static string FormatPage<T>(IBrowsePage page, IEnumerable<T> items, string noun, Func<T, string> describe)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{page.ItemCount} of {page.Total} {noun} (offset {page.Offset}):");
            foreach (var item in items)
                sb.AppendLine("- " + describe(item));
            return sb.ToString();
        }

        private static string DescribeDrawing(DrawingLibraryRecord d) =>
            $"{d.Name} | id {d.Id} rev {d.Revision} | customer {Blank(d.Customer)} | "
            + $"{Material(d.MaterialName, d.MaterialGrade, d.Thickness, d.Units)} {d.CutType.ToString().ToLowerInvariant()}"
            + Size(d.Geometry) + (d.Archived ? " | archived" : "");

        private static string DescribeSet(DrawingSetRecord s) =>
            $"{s.Name} | id {s.Id} rev {s.Revision} | customer {Blank(s.Customer)} | {s.MemberCount} member(s)"
            + (s.Archived ? " | archived" : "");

        private static string FormatSet(DrawingSetRecord set)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{set.Name} | id {set.Id} | revision {set.Revision} | customer {Blank(set.Customer)}{(set.Archived ? " | archived" : "")}");
            sb.AppendLine($"Saved {set.SavedAt:yyyy-MM-dd HH:mm} by {Blank(set.SavedBy)}");
            if (set.Notes.Length > 0)
                sb.AppendLine($"Notes: {set.Notes}");
            sb.AppendLine($"Members ({set.Members.Count}), quantity per kit:");
            foreach (var member in set.Members)
                sb.AppendLine(member.Drawing == null
                    ? $"- x{member.Quantity} drawing {member.DrawingId} (not in the library)"
                    : $"- x{member.Quantity} {DescribeDrawing(member.Drawing)}");
            return sb.ToString();
        }

        private static string FormatRelease(SetReleaseRecord release)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"Release {release.Id} | {release.ReleasedAt:yyyy-MM-dd HH:mm} by {Blank(release.ReleasedBy)}"
                + (release.IsUndone ? $" | undone {release.UndoneAt:yyyy-MM-dd HH:mm} by {Blank(release.UndoneBy)}" : ""));
            if (release.Notes.Length > 0)
                sb.AppendLine($"Notes: {release.Notes}");
            foreach (var line in release.Sets)
                sb.AppendLine($"Set {Blank(line.SetName)} (id {line.SetId} rev {line.SetRevision}) x {line.Quantity}");
            foreach (var line in release.Drawings)
                sb.AppendLine($"Drawing {Blank(line.DrawingName)} (id {line.DrawingId}) x {line.Quantity}");
            foreach (var nest in release.Nests)
                sb.AppendLine($"Nest {nest.Nest?.Name ?? "?"} | id {nest.NestId} | {nest.Kind} | revision {(nest.RevisionBefore is { } before ? before + " -> " : "")}{nest.RevisionAfter}"
                    + $" | {Material(nest.MaterialName, nest.MaterialGrade, nest.Thickness, nest.Units)}"
                    + (nest.Undo is { } undo ? $" | undo: {undo}" : ""));
            return sb.ToString();
        }

        private static void AppendLayout(StringBuilder sb, Nest nest, string indent)
        {
            var trial = SheetSizeTrials.Measure(nest, null, nest.Plates.Count > 0, "");
            if (nest.Plates.Count == 0)
                sb.AppendLine($"{indent}Not nested: no sheets.");
            else
            {
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "{0}Sheets: {1} physical, {2:0.##} sq total, {3:P1} used", indent, trial.Sheets, trial.SheetArea, trial.Utilization));
                for (var i = 0; i < nest.Plates.Count; i++)
                {
                    var plate = nest.Plates[i];
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "{0}  Plate {1}: {2} x{3}, {4} part(s) each, {5:P1} used{6}", indent, i + 1,
                        SheetSizes.Format(plate.Size), plate.Quantity, plate.Parts.Count(p => !p.BaseDrawing.IsCutOff),
                        plate.Utilization(),
                        plate.StockItemCodes.Count > 0 ? $", ledger {string.Join(",", plate.StockItemCodes)}" : ""));
                }
            }
            var drawings = nest.Drawings.Where(d => !d.IsCutOff).ToList();
            sb.AppendLine($"{indent}Parts: {drawings.Sum(d => d.Quantity.Required)} required, {drawings.Sum(d => System.Math.Min(d.Quantity.Nested, d.Quantity.Required))} nested");
            var unplaced = drawings.Where(d => d.Quantity.Remaining > 0).ToList();
            if (unplaced.Count > 0)
                sb.AppendLine($"{indent}Unplaced: " + string.Join(", ", unplaced.Select(d => $"{d.Name} x{d.Quantity.Remaining}")));
        }
    }
}
