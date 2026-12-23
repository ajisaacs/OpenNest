using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Net.Http;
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
    /// Tools between the session's nest and the nest server: saving it there and adding library drawings to it.
    /// <c>load_nest</c> (<see cref="InputTools"/>) reads one into the session.
    /// </summary>
    [McpServerToolType]
    public class SessionServerTools
    {
        private readonly NestSession _session;
        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;

        public SessionServerTools(NestSession session, NestServerContext server)
        {
            _session = session;
            _server = server;
            _lookup = new NestServerLookup(server);
        }

        [McpServerTool(Name = "save_server_nest", Title = "Save Nest to Server", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Save the session's nest, with its layout and applied cutting plans, to the nest server. A nest loaded from the server is saved as its next revision; any other becomes a new nest. Refused when the nest was saved on the server since the session read it, when it is Has Been Cut there, when load_nest could not read all of it (unless acceptReadWarnings), when another nest has the name, when a MaterialLedger stock code on its plates is on another open nest or no longer free (unless stockCodes says what to do), or when the nest has no drawings, material or thickness. Returns the name, id, revision, and each plate's plan status.")]
        public Task<string> SaveServerNest(
            [Description("Name to save it under (default: the nest's own). A new nest with no name, or given an empty one, gets the server's next nest number")] string name = null,
            [Description("New notes, replacing the current ones; empty string clears them")] string notes = null,
            [Description("Save a nest loaded from the server as a new nest instead, leaving the original as it is; needs a name no other nest has. A copy of a Has Been Cut nest starts as Draft")] bool asNew = false,
            [Description("What to do with MaterialLedger stock codes another nest holds or the ledger no longer has free: remove takes them off the plates, keep saves with them. Omit to be refused with the list")] string stockCodes = null,
            [Description(AcceptReadWarningsHelp)] bool acceptReadWarnings = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (SaveRefusal(_session.Nest) is { } refusal)
                    return Error(refusal);
                if (SaveStockCodes.ChoiceRefusal(stockCodes) is { } choiceError)
                    return Error(choiceError);
                var (earlier, settleError) = await SettleEarlierSaveAsync(cancellationToken);
                if (settleError != null)
                    return Error(settleError);
                if (earlier != null)
                    return DescribeEarlierSave(earlier);

                var save = _session.ServerSave;
                var isNew = asNew || !save.IsBound;
                var (saveName, nameError) = isNew
                    ? await NewNestNameAsync(name, asNew && save.IsBound, cancellationToken)
                    : await NextRevisionNameAsync(name, cancellationToken);
                if (nameError != null)
                    return Error(nameError);
                // A new nest leaves the record the warnings came from as it is.
                if (!isNew && ReadWarningsRefusal(saveName, save.ReadWarnings, acceptReadWarnings) is { } lossError)
                    return Error(lossError + " Or pass asNew with a new name, which leaves the saved nest as it is.");

                var nest = _session.Nest;
                // A cut nest cannot be saved again, so its copy is a new one to work on.
                var reopened = asNew && NestStatuses.IsReadOnly(nest.Status);
                var status = reopened ? NestStatus.Draft : nest.Status;
                var codes = await SaveStockCodes.ReviewAsync(_server, nest, isNew ? Guid.Empty : save.Id, status, stockCodes,
                    cancellationToken);
                if (codes.Refusal != null)
                    return Error(codes.Refusal);

                var (oldId, oldRevision) = (save.Id, save.Revision);
                var values = new SaveValues(saveName, notes ?? nest.Notes, status, codes.Removed);
                var (saved, error) = await save.SaveAsync(_server, values, asNew, cancellationToken);
                if (saved == null)
                    return Error(error);

                var sb = new StringBuilder();
                sb.AppendLine(isNew
                    ? $"Created {saved.Name} revision {saved.Revision}."
                    : $"Saved {saved.Name} revision {saved.Revision} (was {oldRevision}).");
                if (isNew && oldId != Guid.Empty)
                    sb.AppendLine($"The session now holds this new nest; the one it came from (id {oldId}) is unchanged.");
                if (reopened)
                    sb.AppendLine("It starts as Draft: the nest it was copied from Has Been Cut, which is read-only.");
                sb.Append(codes.Report);
                AppendSaved(sb, saved);
                return sb.ToString();
            });

        [McpServerTool(Name = "insert_library_drawings", Title = "Insert Library Drawings", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Add drawings from the nest server's library to the session's nest with required quantities, all or none; nothing is placed on a plate. A drawing revision the nest already holds gets the quantity added. A nest without material and thickness takes the first drawing's; a drawing of another material, grade or thickness is added with a warning and without its own cut pins. Refused for other units, another revision of a drawing in the nest, or a name the nest already has.")]
        public Task<string> InsertLibraryDrawings(
            [Description("Library drawings to add, each once: [{\"drawing\": id or exact name, \"quantity\": n}]")] DrawingQuantityInput[] drawings,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (SessionEdits.ReadOnlyRefusal(_session) is { } readOnly)
                    return readOnly;
                var (items, error) = await ReadLibraryItemsAsync(drawings, cancellationToken);
                if (items == null)
                    return Error(error + " Nothing was added.");
                var nest = _session.Nest;
                // Every drawing is checked against the unchanged nest first, so a refusal adds none.
                var refused = items.Select(item => PlanInsert(nest, item)).Where(insert => insert.IsRefused).ToList();
                if (refused.Count > 0)
                    return Error(string.Join(" ", refused.Select(insert => insert.Refusal)) + " Nothing was added.");

                var before = MaterialOf(nest);
                var sb = new StringBuilder();
                sb.AppendLine($"Added {items.Count} library drawing(s) to the session's nest:");
                foreach (var item in items)
                {
                    // Planned again here because the first one may have given the nest its material.
                    var insert = PlanInsert(nest, item);
                    insert.Apply();
                    AppendInsert(sb, item.Record, insert);
                }
                var after = MaterialOf(nest);
                sb.AppendLine(after == before
                    ? $"Nest material: {after}"
                    : $"The nest had no material or thickness; from these drawings it is now {after}");
                return sb.ToString();
            });

        private sealed record LibraryItem(DrawingLibraryRecord Record, byte[] Package, int Quantity);

        // The drawings asked for with their packages, or an error naming the first that cannot be added.
        private async Task<(List<LibraryItem> Items, string Error)> ReadLibraryItemsAsync(DrawingQuantityInput[] drawings,
            CancellationToken cancellationToken)
        {
            if (drawings is not { Length: > 0 })
                return (null, "Give at least one library drawing.");
            var items = new List<LibraryItem>();
            foreach (var line in drawings)
            {
                var (record, error) = await _lookup.ResolveDrawingAsync(line?.Drawing, cancellationToken);
                if (record == null)
                    return (null, error);
                if (line.Quantity is < 1 or > DrawingSetRules.MaxQuantity)
                    return (null, $"The quantity of '{record.Name}' must be 1 to {DrawingSetRules.MaxQuantity}.");
                if (items.Any(item => item.Record.Id == record.Id))
                    return (null, $"'{record.Name}' is listed twice; give it once with the whole quantity.");
                if (items.Any(item => item.Record.Name == record.Name))
                    return (null, $"Two of these library drawings are named '{record.Name}', and a nest keeps one drawing per name.");
                var package = await _server.Library.GetRevisionPackageAsync(record.Id, record.Revision, cancellationToken);
                if (package == null)
                    return (null, $"'{record.Name}' revision {record.Revision} is no longer in the library.");
                items.Add(new LibraryItem(record, package, line.Quantity));
            }
            return (items, null);
        }

        private LibraryDrawingInsert PlanInsert(Nest nest, LibraryItem item) =>
            LibraryDrawingInsert.Plan(nest, _server.ServerUrl, item.Record, NestServerLookup.ReadPackage(item.Package), item.Quantity);

        private static void AppendInsert(StringBuilder sb, DrawingLibraryRecord record, LibraryDrawingInsert insert)
        {
            var drawing = insert.Drawing;
            var box = drawing.Program.BoundingBox();
            var quantity = insert.Kind == LibraryInsertKind.AddQuantity
                ? $"{insert.Quantity} more, {drawing.Quantity.Required} required"
                : $"{drawing.Quantity.Required} required";
            sb.AppendLine($"- {drawing.Name} rev {record.Revision}: {Number(box.Length)} x {Number(box.Width)} (X by Y), "
                + $"{Material(record.MaterialName, record.MaterialGrade, record.Thickness, record.Units)}, {quantity}");
            foreach (var warning in insert.Warnings)
                sb.AppendLine("  Warning: " + Echo(warning));
        }

        private static string MaterialOf(Nest nest) =>
            Material(nest.Material?.Name, nest.Material?.Grade, nest.Thickness, nest.Units);

        // Why the session's nest cannot be a nest on the server; null when it can.
        private static string SaveRefusal(Nest nest)
        {
            if (nest.Drawings.All(d => d.IsCutOff))
                return "The session's nest has no drawings, so there is nothing to save.";
            if (string.IsNullOrWhiteSpace(nest.Material?.Name) || !(nest.Thickness > 0))
                return "The session's nest needs a material and a thickness before it is saved to the nest server; "
                    + "set them with update_nest. Nothing was saved.";
            return null;
        }

        // The record of an earlier save whose reply was lost, or an error when the server cannot say.
        private async Task<(NestRecord Earlier, string Error)> SettleEarlierSaveAsync(CancellationToken cancellationToken)
        {
            var newId = _session.ServerSave.UnconfirmedNewId;
            try
            {
                return (await _session.ServerSave.FindUnconfirmedAsync(_server, cancellationToken), null);
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or System.Text.Json.JsonException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                var where = newId == Guid.Empty ? "" : $" (new nest id {newId})";
                return (null, $"An earlier save was not confirmed{where}, and it could not be checked: {ex.Message} "
                    + "This call saved nothing. Try again, or load_nest the server's copy, which replaces the session's nest.");
            }
        }

        // The save is not repeated: the session's nest may have changed since, and this call may name another one.
        private static string DescribeEarlierSave(NestRecord saved)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"The earlier save, whose reply was lost, did reach the nest server: {saved.Name} revision {saved.Revision}, id {saved.Id}.");
            sb.AppendLine("This call saved nothing more, and the session's nest is now that one. Call save_server_nest again to save anything changed since.");
            return sb.ToString();
        }

        /// <summary>
        /// The name a new nest is saved under. An unnamed nest takes the server's next number and
        /// keeps it even when the save then fails, so a retry does not use up another.
        /// </summary>
        private async Task<(string Name, string Error)> NewNestNameAsync(string given, bool copy, CancellationToken cancellationToken)
        {
            if (copy && string.IsNullOrWhiteSpace(given))
                return (null, "asNew needs a name for the new nest. Nothing was saved.");
            var name = (given ?? _session.Nest.Name ?? "").Trim();
            if (name.Length > 0)
                return (name, await NameClashAsync(name, Guid.Empty, cancellationToken));
            try
            {
                var year = DateTime.Now.Year;
                name = NestNames.Format(year, await _server.Nests.AllocateNestNumberAsync(year, cancellationToken));
            }
            catch (Exception ex) when (ex is IOException or HttpRequestException or NotSupportedException)
            {
                return (null, $"The nest server gave no nest number, so give a name. Nothing was saved. {ex.Message}");
            }
            _session.Nest.Name = name;
            return (name, await NameClashAsync(name, Guid.Empty, cancellationToken));
        }

        // The name the nest's next revision is saved under, once its record may be saved over.
        private async Task<(string Name, string Error)> NextRevisionNameAsync(string given, CancellationToken cancellationToken)
        {
            if (given != null && given.Trim().Length == 0)
                return (null, "name cannot be blank. Nothing was saved.");
            var save = _session.ServerSave;
            var now = await _server.Nests.GetMetadataAsync(save.Id, cancellationToken);
            if (RecordRefusal(now, save) is { } refusal)
                return (null, refusal);

            var name = (given ?? _session.Nest.Name ?? "").Trim();
            if (name.Length == 0)
                name = now.Name;
            var renamed = !string.Equals(name, now.Name, StringComparison.OrdinalIgnoreCase);
            return (name, renamed ? await NameClashAsync(name, now.Id, cancellationToken) : null);
        }

        // Why the session's nest may not be saved over its record as the server holds it now; null when it may.
        private static string RecordRefusal(NestRecord now, SessionNestSave save)
        {
            const string KeepAsNew = "pass asNew with a new name to keep the session's nest as a new one";
            if (now == null || now.Deleted)
                return $"The nest (id {save.Id}) is no longer on the nest server. Nothing was saved; {KeepAsNew}.";
            if (now.Revision != save.Revision)
                return $"{now.Name} was saved on the nest server since the session read revision {save.Revision} "
                    + $"(now revision {now.Revision}). Nothing was saved; load_nest it again and redo the change, or {KeepAsNew}.";
            if (NestStatuses.IsReadOnly(now.Status))
                return $"{now.Name} is {NestStatuses.DisplayName(now.Status)}, so it is read-only. Nothing was saved; "
                    + $"change its status with update_server_nest and load_nest it again first, or {KeepAsNew}.";
            return null;
        }

        private async Task<string> NameClashAsync(string name, Guid exceptId, CancellationToken cancellationToken)
        {
            var clash = await _lookup.FindNestNamedAsync(name, exceptId, cancellationToken);
            return clash == null ? null
                : $"Another nest is already named '{clash.Name}' (id {clash.Id}). Nothing was saved; give another name.";
        }

        private void AppendSaved(StringBuilder sb, NestRecord saved)
        {
            sb.AppendLine($"Id: {saved.Id} | {NestStatuses.DisplayName(saved.Status)} | "
                + Material(saved.Material, saved.MaterialGrade, saved.Thickness, saved.Units));
            sb.AppendLine($"Plates: {saved.PlateCount}, parts: {saved.PartCount}");
            var plates = _session.Nest.Plates;
            for (var i = 0; i < plates.Count; i++)
            {
                if (plates[i].Parts.Count > 0)
                    sb.AppendLine($"  Plate {i}: {SheetSizes.Format(plates[i].Size)} x{plates[i].Quantity}, "
                        + $"{plates[i].Parts.Count(p => p.IsProduced)} part(s) each | {PlatePlanStatus.Of(plates[i]).Text}");
            }
        }
    }
}
