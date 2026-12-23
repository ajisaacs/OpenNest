using System;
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
    /// Tools between the session's nest and the nest server: saving it there.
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
        [Description("Save the session's nest, with its layout and applied cutting plans, to the nest server. A nest loaded from the server is saved as its next revision; any other becomes a new nest. Refused when the nest was saved on the server since the session read it, when it is Has Been Cut there, when another nest has the name, or when the nest has no drawings, material or thickness. Returns the name, id, revision, and each plate's plan status.")]
        public Task<string> SaveServerNest(
            [Description("Name to save it under (default: the nest's own). A new nest with no name, or given an empty one, gets the server's next nest number")] string name = null,
            [Description("New notes, replacing the current ones; empty string clears them")] string notes = null,
            [Description("Save a nest loaded from the server as a new nest instead, leaving the original as it is; needs a name no other nest has")] bool asNew = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (SaveRefusal(_session.Nest) is { } refusal)
                    return Error(refusal);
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

                var (oldId, oldRevision) = (save.Id, save.Revision);
                var (saved, error) = await save.SaveAsync(_server, saveName, notes ?? _session.Nest.Notes, asNew, cancellationToken);
                if (saved == null)
                    return Error(error);

                var sb = new StringBuilder();
                sb.AppendLine(isNew
                    ? $"Created {saved.Name} revision {saved.Revision}."
                    : $"Saved {saved.Name} revision {saved.Revision} (was {oldRevision}).");
                if (isNew && oldId != Guid.Empty)
                    sb.AppendLine($"The session now holds this new nest; the one it came from (id {oldId}) is unchanged.");
                AppendSaved(sb, saved);
                return sb.ToString();
            });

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
