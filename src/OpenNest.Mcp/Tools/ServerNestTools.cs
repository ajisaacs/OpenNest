using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Database-mode tools for the nests saved on the nest server: changing a nest's fields,
    /// updating its drawings from the library, re-nesting it and summarizing it. <c>load_nest</c>
    /// (<see cref="InputTools"/>) loads one into the session, and <c>save_server_nest</c>
    /// (<see cref="SessionServerTools"/>) saves the session's nest back.
    /// </summary>
    [McpServerToolType]
    public class ServerNestTools
    {
        private const string SortHelp =
            "Column to sort by: SavedAt (default), Name, Customer, JobNumber, Status, Material, MaterialGrade, Thickness, "
            + "PlateCount, PartCount, DateCreated, DateModified, MadeBy, Comments or FileSize";

        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;
        private readonly MachineSettingsSource _machines;

        /// <param name="machines">Gives a re-nest the kerf of the nest's machine for common lines; null when there is none.</param>
        public ServerNestTools(NestServerContext server, MachineSettingsSource machines = null)
        {
            _server = server;
            _machines = machines;
            _lookup = new NestServerLookup(server);
        }

        [McpServerTool(Name = "update_server_nest", Title = "Update Server Nest", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Change a saved nest's fields on the nest server, saving one new revision: status, notes, customer, job number, name, material, grade, thickness and thickness name. Omitted fields keep their value, and nothing is saved when nothing differs. Refused when the nest was saved since it was read or since the given revision, when another nest has the new name, or when no library drawing uses the material or grade yet (unless newMaterial). Giving material, grade, thickness or thicknessName also sets every drawing in the nest to the nest's material and grade, even when the nest's own did not change; a new material, grade or thickness clears the plates' MaterialLedger stock codes.")]
        public Task<string> UpdateServerNest(
            [Description("Nest id or exact name (e.g. N26-0001)")] string nest,
            [Description("New material name")] string material = null,
            [Description("New grade; empty string clears it")] string grade = null,
            [Description("New thickness in the nest's units, greater than zero")] double? thickness = null,
            [Description("The shop's name for the thickness, e.g. '10 ga'; empty string clears it")] string thicknessName = null,
            [Description("Allow a material or grade no library drawing uses yet")] bool newMaterial = false,
            [Description("New status: Draft, Quote, ToBeCut (sent out or released to the floor), HasBeenCut (parts came back) or Superseded (replaced by or merged into another nest); case, spaces, dashes and underscores are ignored")] string status = null,
            [Description("New notes, replacing the current ones; empty string clears them")] string notes = null,
            [Description("New customer; empty string clears it")] string customer = null,
            [Description("New job number, or several separated by commas; empty string clears it")] string jobNumber = null,
            [Description("New nest name")] string name = null,
            [Description("The revision you last read; refused if the nest has been saved since")] int? revision = null,
            [Description("Id or exact name of the live nest this one's parts were moved into: sets the status to Superseded and adds 'Superseded: merged into <name>' to the notes. Refused with any other status")] string mergedInto = null,
            [Description(AcceptReadWarningsHelp)] bool acceptReadWarnings = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var materialGiven = material != null || grade != null || thickness != null || thicknessName != null;
                if (!materialGiven && status == null && notes == null && customer == null && jobNumber == null && name == null
                    && mergedInto == null)
                    return Error("Give a field to change: status, notes, customer, jobNumber, name, material, grade, thickness, thicknessName or mergedInto.");
                if (ThicknessRefusal(thickness) is { } thicknessError)
                    return thicknessError;
                NestStatus? newStatus = null;
                if (status != null)
                {
                    if (!TryParseName<NestStatus>(status, out var parsed))
                        return Error(NotAStatus(status));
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
                if (BlankNameRefusal(name) is { } nameError)
                    return nameError;

                var (record, error) = await _lookup.ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                if (revision is { } expected && expected != record.Revision)
                    return Error(SavedSince(record.Name, expected, record.Revision));
                string mergedNote = null;
                if (mergedInto != null)
                {
                    var (target, targetError) = await _lookup.ResolveNestAsync(mergedInto.Trim(), cancellationToken);
                    if (target == null)
                        return Error($"mergedInto: {targetError}");
                    if (target.Id == record.Id)
                        return Error("mergedInto names this same nest.");
                    mergedNote = NestStatuses.MergedIntoNote(target.Name);
                }
                if (newName != null && !string.Equals(newName, record.Name, StringComparison.OrdinalIgnoreCase))
                {
                    var clash = await _lookup.FindNestNamedAsync(newName, record.Id, cancellationToken);
                    if (clash != null)
                        return Error($"Another nest is already named '{clash.Name}' (id {clash.Id}); nothing was changed.");
                }
                var (archive, archiveError) = await _lookup.ReadArchiveAsync(record, cancellationToken);
                if (archive == null)
                    return Error(archiveError);
                var read = SheetSizeTrials.Read(archive, out var warnings);
                if (ReadWarningsRefusal(record.Name, warnings, acceptReadWarnings) is { } lossError)
                    return Error(lossError);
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
                    var (spelled, spellError) = NestServerLookup.SpellMaterial(choices, material ?? before.MaterialName,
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

                var (saved, saveError) = await SaveRevisionAsync(read, record, cancellationToken);
                if (saved == null)
                    return Error(saveError);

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
                    sb.AppendLine("These drawings' library links name a revision with other details (update_library_drawing changes the library copy):");
                    foreach (var d in differ)
                        sb.AppendLine($"- {d.Name}: {Material(d.Library.MaterialName, d.Library.MaterialGrade, d.Library.Thickness, d.Library.Units)} (library rev {d.Library.Revision})");
                }
                return sb.ToString();
            });

        [McpServerTool(Name = "update_server_nest_drawings", Title = "Update Server Nest Drawings", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Update drawings in a saved nest to their latest library revision, keeping the layout: each placed part is replaced at the same place, without its lead-ins. By default a dry run on a copy that saves nothing; save: true saves one new nest revision, also when the layout check finds problems. Returns each drawing's nest and latest revision, why any is skipped, warnings, and the check of the changed plates (overlaps, part spacing, edges, clamps, and whether the check was incomplete). The save is refused when the nest was saved since it was read or since the given revision.")]
        public Task<string> UpdateServerNestDrawings(
            [Description("Nest id or exact name (e.g. N26-0001)")] string nest,
            [Description("Exact names of the nest's drawings to update; omit for every drawing with a newer library revision")] string[] drawings = null,
            [Description("Save the update to the nest server (default false: only report what it would do)")] bool save = false,
            [Description("The nest revision you last read, e.g. from the dry run; refused if the nest has been saved since")] int? revision = null,
            [Description(AcceptReadWarningsHelp)] bool acceptReadWarnings = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (read, record, warnings, error) = await _lookup.ReadNestAsync(nest, cancellationToken);
                if (read == null)
                    return Error(error);
                if (save && ReadWarningsRefusal(record.Name, warnings, acceptReadWarnings) is { } lossError)
                    return Error(lossError);
                if (revision is { } expected && expected != record.Revision)
                    return Error(SavedSince(record.Name, expected, record.Revision));

                var candidates = await LibraryDrawingUpdate.FindAsync(read, _server.ServerUrl, _server.Library, cancellationToken);
                var chosen = candidates;
                if (drawings is { Length: > 0 })
                {
                    var names = drawings.Select(name => name?.Trim() ?? "").ToHashSet(StringComparer.OrdinalIgnoreCase);
                    chosen = candidates.Where(c => names.Contains(c.Drawing.Name)).ToList();
                    names.ExceptWith(chosen.Select(c => c.Drawing.Name));
                    if (names.Count > 0)
                        return Error($"{record.Name} has no drawing named {string.Join(", ", names.Select(name => $"'{name}'"))}. "
                            + $"Its drawings: {string.Join(", ", candidates.Select(c => c.Drawing.Name))}.");
                }

                var update = await LibraryUpdateDownload.PlanAsync(read, _server.ServerUrl, _server.Library, chosen, cancellationToken);
                var sb = new StringBuilder(WarningLines(warnings));
                sb.AppendLine("Drawings (revision in the nest, latest in the library, copies nested):");
                // Listed before the update, which replaces the parts it counts.
                foreach (var candidate in candidates)
                    AppendCandidate(sb, candidate, update.Items.FirstOrDefault(i => ReferenceEquals(i.Previous, candidate.Drawing)));

                var header = $"{record.Name} | id {record.Id} | revision {record.Revision} | {NestStatuses.DisplayName(record.Status)}{Environment.NewLine}";
                if (!update.Updates.Any())
                    return $"Nothing to update; {record.Name} stays at revision {record.Revision}.{Environment.NewLine}{header}{sb}";

                update.Apply();
                var checks = await update.CheckAsync(cancellationToken);
                sb.AppendLine(save ? "Result:" : "Result on a copy of the nest:");
                sb.AppendLine(Echo(update.Describe(checks)));
                if (checks.Count == 0)
                    sb.AppendLine("No placed part changed, so there was no plate to check.");
                var incomplete = checks.Where(check => !check.IsComplete).Select(check => check.PlateNumber).ToList();
                if (incomplete.Count > 0)
                    sb.AppendLine($"The check is incomplete on plate {string.Join(", ", incomplete)}: those plates may have problems it did not find.");
                if (record.Status is not (NestStatus.Draft or NestStatus.Quote))
                    sb.AppendLine($"Note: this nest is {NestStatuses.DisplayName(record.Status)}, so its sheets may already be posted or cut with the old revision.");
                if (!save)
                    return $"Dry run: nothing was saved. Call again with save: true and revision: {record.Revision} to save it.{Environment.NewLine}{header}{sb}";

                var (saved, saveError) = await SaveRevisionAsync(read, record, cancellationToken);
                if (saved == null)
                    return Error(saveError);
                return $"Saved {saved.Name} revision {saved.Revision} (was {record.Revision}).{Environment.NewLine}{header}{sb}";
            });

        [McpServerTool(Name = "renest_server_nest", Title = "Re-nest Server Nest", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Re-nest a Draft or Quote nest on the nest server from scratch (every plate removed, every drawing's required quantity nested again), optionally on the best of several sheet sizes, and save it as a new revision only when every part is placed and a layout was kept; the save is refused if someone saved the nest since it was read.")]
        public Task<string> RenestServerNest(
            [Description("Nest id, or its exact name (e.g. N26-0001)")] string nest,
            [Description(SheetSizesHelp)] string[] sheetSizes = null,
            [Description("Save the result as a new revision (default true); false only reports what it would be")] bool save = true,
            [Description("Offer MaterialLedger stock first when it is set up on this PC (default true)")] bool useLedger = true,
            [Description("Whole-job engine name (optional; default: the engine last chosen on the desktop)")] string engine = null,
            [Description("Optional wall-clock limit in seconds for the whole re-nest, shared by the sheet-size trials (each size "
                + "alone, all together, then the chosen one again on MaterialLedger stock): each trial gets an equal share of the "
                + "time left, at least a second, and keeps the best valid layout it found by then. Fitting parts into other parts' "
                + "cutouts counts too; saving comes after the limit. Omit to run every trial to the end, which for a "
                + "job of a few hundred parts and several sizes can take many minutes.")] double? timeLimitSeconds = null,
            [Description(AcceptReadWarningsHelp)] bool acceptReadWarnings = false,
            IProgress<ProgressNotificationValue> progress = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var engineName = _server.ResolveEngine(engine, out var engineError);
                if (engineName == null)
                    return Error(engineError);
                if (TimeLimitRefusal(timeLimitSeconds) is { } limitError)
                    return limitError;
                var sizes = SheetSizes.Parse(sheetSizes, out var sizeError);
                if (sizes == null)
                    return Error(sizeError);
                var (record, error) = await _lookup.ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                if (record.Status is not (NestStatus.Draft or NestStatus.Quote))
                    return Error($"'{record.Name}' is {record.Status}; only Draft and Quote nests are re-nested.");
                var (archive, archiveError) = await _lookup.ReadArchiveAsync(record, cancellationToken);
                if (archive == null)
                    return Error(archiveError);
                // Asked before the search, which can take minutes.
                SheetSizeTrials.Read(archive, out var warnings);
                if (save && ReadWarningsRefusal(record.Name, warnings, acceptReadWarnings) is { } lossError)
                    return Error(lossError);

                var ledger = useLedger ? _server.CreateLedger(record.Id) : null;
                var limit = timeLimitSeconds is double total ? TimeSpan.FromSeconds(total) : (TimeSpan?)null;
                using var notifier = new JobProgressNotifier(progress, $"Re-nest {record.Name}", limit);
                var kerf = 0.0;
                void Prepare(Nest copy)
                {
                    NestRecordFactory.ApplyMetadata(copy, record);
                    kerf = CommonLineSettings.GiveToRenest(copy, _machines);
                }
                var (renested, outcome) = await SheetSizeTrials.NestCopyAsync(archive, Prepare, sizes, ledger, engineName, cancellationToken,
                    limit, notifier);

                var sb = new StringBuilder();
                sb.AppendLine($"{record.Name} | id {record.Id} | revision {record.Revision} | engine {engineName}");
                sb.Append(WarningLines(warnings));
                if (outcome.Trials.Count > 1)
                {
                    sb.AppendLine($"Sheet sizes tried (chose {outcome.Chosen.Name}):");
                    foreach (var trial in outcome.Trials)
                        sb.AppendLine("  " + trial.Describe());
                }
                if (outcome.Note.Length > 0)
                    sb.AppendLine($"Auto Nest: {outcome.Note}");
                if (outcome.Nested
                    && CommonLineSettings.Describe(renested, renested.Drawings, renested.Plates, kerf) is { } commonLines)
                    sb.AppendLine(commonLines);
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

        [McpServerTool(Name = "search_server_nests", Title = "Search Server Nests", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Search the nests saved on the nest server, newest saved first. Returns each nest's name, id, revision, status, customer, job number, material, plate and part counts and save date; load_nest and get_server_nest take the id or name. Deleted nests are left out.")]
        public Task<string> SearchServerNests(
            [Description("Text to find in the name, customer, job number, material, grade, thickness name, made by, notes or status (optional)")] string search = null,
            [Description("Only this status: Draft, Quote, ToBeCut, HasBeenCut or Superseded (optional)")] string status = null,
            [Description("Material name, e.g. 'Stainless' (optional)")] string material = null,
            [Description("Material grade, e.g. '304'; empty string finds nests with none (optional)")] string grade = null,
            [Description("Thickness in the nest's units (optional)")] double? thickness = null,
            [Description("Leave out Superseded nests (default false)")] bool hideSuperseded = false,
            [Description(SortHelp)] string sort = null,
            [Description("Newest, largest or Z first (default true)")] bool descending = true,
            [Description("Results to skip (default 0)")] int offset = 0,
            [Description("Most results to return (default 50, at most 500)")] int limit = 50,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                NestStatus? onlyStatus = null;
                if (!string.IsNullOrWhiteSpace(status))
                {
                    if (!TryParseName<NestStatus>(status, out var parsed))
                        return Error(NotAStatus(status));
                    onlyStatus = parsed;
                }
                var sortField = NestSortField.SavedAt;
                if (!string.IsNullOrWhiteSpace(sort) && !TryParseName(sort, out sortField))
                    return Error($"'{sort}' is not a column to sort by; use {string.Join(", ", Enum.GetNames<NestSortField>())}.");

                var query = new NestQuery
                {
                    Search = search ?? "",
                    Status = onlyStatus,
                    Material = string.IsNullOrWhiteSpace(material) ? null : material,
                    MaterialGrade = grade,
                    Thickness = thickness,
                    HideSuperseded = hideSuperseded,
                    Sort = sortField,
                    Descending = descending,
                    Offset = System.Math.Max(0, offset),
                    Limit = System.Math.Clamp(limit, 1, NestQuery.MaxLimit),
                };
                if (query.GetValidationError() is { } invalid)
                    return Error(invalid);
                var page = await _server.Nests.QueryAsync(query, cancellationToken);
                return FormatPage(page, page.Items, "nests", DescribeNest);
            });

        [McpServerTool(Name = "get_server_nest", Title = "Get Server Nest", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("A saved nest on the nest server: status, material, sheets with sizes and utilization, and each drawing's required and nested quantities.")]
        public Task<string> GetServerNest(
            [Description("Nest id, or its exact name (e.g. N26-0001)")] string nest,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (record, error) = await _lookup.ResolveNestAsync(nest, cancellationToken);
                if (record == null)
                    return Error(error);
                var (archive, archiveError) = await _lookup.ReadArchiveAsync(record, cancellationToken);
                if (archive == null)
                    return Error(archiveError);
                var read = SheetSizeTrials.Read(archive);
                var sb = new StringBuilder();
                sb.AppendLine($"{record.Name} | id {record.Id} | revision {record.Revision} | {record.Status}");
                sb.AppendLine($"Material: {Material(record.Material, record.MaterialGrade, record.Thickness, read.Units)} | customer {Blank(record.Customer)} | job {Blank(record.JobNumber)} | made by {Blank(record.MadeBy)}");
                if (record.Comments.Length > 0)
                    sb.AppendLine($"Comments: {Echo(record.Comments)}");
                sb.AppendLine($"Plate defaults: {SheetSizes.Format(read.PlateDefaults.Size)}"
                    + (read.PlateOptions.Count > 0 ? $"; options {string.Join(", ", read.PlateOptions.Select(o => SheetSizes.Format(new Size(o.Width, o.Length))))}" : ""));
                AppendLayout(sb, read, "");
                sb.AppendLine("Drawings (required / nested):");
                foreach (var drawing in read.Drawings.Where(d => !d.IsCutOff).OrderBy(d => d.Name, StringComparer.OrdinalIgnoreCase))
                    sb.AppendLine($"  {drawing.Name}: {drawing.Quantity.Required} / {drawing.Quantity.Nested}");
                return sb.ToString();
            });

        // One drawing of an update: its revisions, what happens to it and the warnings to read first.
        // planned is null for a drawing that is skipped or was not asked for.
        private static void AppendCandidate(StringBuilder sb, LibraryUpdateCandidate candidate, LibraryUpdateItem planned)
        {
            var outcome = planned switch
            {
                { IsRefused: true } => "not updated: " + Echo(planned.Refusal),
                not null => "update",
                null when candidate.CanUpdate => "newer revision available, not asked for",
                null => "skipped: " + Echo(candidate.Reason),
            };
            sb.AppendLine($"- {candidate.Drawing.Name}: rev {candidate.NestRevision?.ToString() ?? "(none)"}, "
                + $"latest {candidate.LatestRevision?.ToString() ?? "(unknown)"}, {candidate.Drawing.Quantity.Nested} nested | {outcome}");
            foreach (var warning in planned?.Warnings ?? Array.Empty<string>())
                sb.AppendLine("  Warning: " + Echo(warning));
        }

        /// <summary>
        /// Saves <paramref name="nest"/> over the revision <paramref name="read"/> names. Null and an
        /// error when someone saved the nest since; any other failure is thrown.
        /// </summary>
        private async Task<(NestRecord Saved, string Error)> SaveRevisionAsync(Nest nest, NestRecord read,
            CancellationToken cancellationToken)
        {
            var bytes = SheetSizeTrials.Write(nest);
            try
            {
                // If-Match: the server refuses the save when the nest has moved past this revision.
                return (await _server.Nests.UpdateFileAsync(read.Id, bytes,
                    NestRecordFactory.FromNest(nest, read.Id, bytes.LongLength), read.Revision, cancellationToken), null);
            }
            catch (IOException)
            {
                var now = await _server.Nests.GetMetadataAsync(read.Id, cancellationToken);
                if (now == null || now.Revision == read.Revision)
                    throw;
                return (null, SavedSince(read.Name, read.Revision, now.Revision));
            }
        }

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

        private static bool SameMaterial(DrawingLibraryLink link, NestRecord nest) =>
            SharedListNames.Key(link.MaterialName) == SharedListNames.Key(nest.Material)
            && SharedListNames.Key(link.MaterialGrade) == SharedListNames.Key(nest.MaterialGrade)
            && link.Units == nest.Units
            && DrawingLibraryRules.NormalizeThickness(link.Thickness) == DrawingLibraryRules.NormalizeThickness(nest.Thickness);
    }
}
