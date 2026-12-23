using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Database-mode tools for releases (Make Nests): previewing one, making its nests through the
    /// release session the desktop uses, reading a recorded release and undoing one.
    /// </summary>
    [McpServerToolType]
    public class ReleaseTools
    {
        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;

        public ReleaseTools(NestServerContext server)
        {
            _server = server;
            _lookup = new NestServerLookup(server);
        }

        [McpServerTool(Name = "plan_release", Title = "Plan Release", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Read-only preview of a release (Make Nests): sets x kits plus drawings on their own x quantity, split into material groups (material, grade, thickness, units, cut type) with each group's parts and quantities, refusals, warnings and the Draft nests it could merge into. Nothing is created.")]
        public Task<string> PlanRelease(
            [Description("Sets to release: [{\"set\": id or exact name, \"quantity\": kits}] (optional)")] ReleaseSetInput[] sets = null,
            [Description("Library drawings to release on their own: [{\"drawing\": id or exact name, \"quantity\": n}] (optional)")] DrawingQuantityInput[] drawings = null,
            [Description("Include archived drawings (default false: they are skipped)")] bool includeArchived = false,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (plan, error) = await _lookup.BuildPlanAsync(sets, drawings, includeArchived, cancellationToken);
                if (plan == null)
                    return Error(error);
                var sb = new StringBuilder();
                await AppendPlanAsync(sb, plan, cancellationToken);
                return sb.ToString();
            });

        [McpServerTool(Name = "make_nests", Title = "Make Nests", ReadOnly = false, Destructive = true, Idempotent = false, OpenWorld = false)]
        [Description("Release library sets and drawings as the desktop's Make Nests does: one Draft nest per material group, new or merged into a named Draft, auto-nested, saved to the nest server and recorded as one release (undo_release undoes it). Nothing is released when any group is refused, unless skipRefusedGroups. timeLimitSeconds limits the searching; saving comes after it. Returns the release id and each group's nest name, id, revision, sheets, utilization and unplaced parts.")]
        public Task<string> MakeNests(
            [Description("Sets to release, by id or exact name; quantity counts kits")] ReleaseSetInput[] sets = null,
            [Description("Library drawings to release on their own, by id or exact name")] DrawingQuantityInput[] drawings = null,
            [Description("Release notes, e.g. job numbers")] string notes = null,
            [Description(SheetSizesHelp)] string[] sheetSizes = null,
            [Description("Groups to merge into existing Draft nests instead of new ones: group is the key plan_release prints, draft a nest id or exact name")] MergeInput[] merge = null,
            [Description("Include archived drawings, which are otherwise skipped")] bool includeArchived = false,
            [Description("Run Auto Nest on each nest before saving (default true)")] bool nestAfterRelease = true,
            [Description("Offer MaterialLedger stock first when it is set up on this PC (default true)")] bool useLedger = true,
            [Description("Release the groups that can be and leave out the refused ones")] bool skipRefusedGroups = false,
            [Description("Whole-job engine name (default: the engine last chosen on the desktop)")] string engine = null,
            [Description("Optional wall-clock limit in seconds for the whole call, shared by its groups: each gets an equal share "
                + "of the time left, split over its sheet-size trials, and keeps the best valid layout found by then, which may be partial. Fitting "
                + "parts into other parts' cutouts counts too. Every search gets at least a second, so many groups and sizes can overrun a short "
                + "limit, and saving comes after it. A group with none by then is still saved, without sheets. Omit to run every search to the end, which for a "
                + "few hundred parts and several sizes can take many minutes.")] double? timeLimitSeconds = null,
            [Description("Merge into a Draft although parts of it could not be read (the warnings load_nest lists), which loses them for good")] bool acceptReadWarnings = false,
            IProgress<ProgressNotificationValue> progress = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var clock = Stopwatch.StartNew();
                if (TimeLimitRefusal(timeLimitSeconds) is { } limitError)
                    return limitError;
                var engineName = _server.ResolveEngine(engine, out var engineError);
                if (engineName == null)
                    return Error(engineError);
                var sizes = SheetSizes.Parse(sheetSizes, out var sizeError);
                if (sizes == null)
                    return Error(sizeError);
                var (plan, error) = await _lookup.BuildPlanAsync(sets, drawings, includeArchived, cancellationToken);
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
                    var (draft, draftError) = await _lookup.ResolveNestAsync(target.Draft, cancellationToken);
                    if (draft == null)
                        return Error(draftError);
                    if (!acceptReadWarnings && await DraftLossRefusalAsync(draft, cancellationToken) is { } lossError)
                        return Error(lossError);
                    merges[group] = draft;
                }

                // Warnings raised while making a nest (File > New's unreadable defaults), by nest.
                var nestWarnings = new Dictionary<Nest, List<string>>(ReferenceEqualityComparer.Instance);
                List<string> Warnings(Nest nest)
                {
                    if (!nestWarnings.TryGetValue(nest, out var list))
                        nestWarnings[nest] = list = new List<string>();
                    return list;
                }

                var ledger = nestAfterRelease && useLedger ? _server.CreateLedger(Guid.Empty) : null;
                var trials = new Dictionary<Nest, SheetTrialOutcome>(ReferenceEqualityComparer.Instance);
                var limit = timeLimitSeconds is { } total ? TimeSpan.FromSeconds(total) : (TimeSpan?)null;
                var groupBudget = new SolveBudget(limit, chosen.Count, clock);
                var groupsStarted = 0;
                using var notifier = nestAfterRelease ? new JobProgressNotifier(progress, "Make Nests", limit) : null;
                var session = new SetReleaseSession(_server.Sets, _server.Library, _server.Nests, _server.ServerUrl,
                    NestServerLookup.ReadPackage, SheetSizeTrials.Write,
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
                        // The session nests the chosen groups one at a time, in this order.
                        var group = $"{chosen[groupsStarted].Key} (group {++groupsStarted} of {chosen.Count}), ";
                        var outcome = await SheetSizeTrials.NestAsync(nest, sizes, ledger, engineName, token,
                            groupBudget.Next(), notifier, group);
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
                        trials.TryGetValue(group.Nest, out var outcome);
                        if (outcome is { Nested: false })
                            sb.AppendLine("  No layout was kept" + (limit is { } l ? $" within its share of the {l.TotalSeconds:0.###} s limit" : "")
                                + ", so its parts are not nested; renest_server_nest nests them.");
                        if (outcome is { Nested: true, Chosen.Unplaced: > 0 })
                            AppendPartialLayout(sb, group.Nest);
                        if (outcome is { Trials.Count: > 1 })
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

        [McpServerTool(Name = "get_release", Title = "Get Release", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("One release by id: its sets and drawings, notes, and each nest it created or merged into, with undo state.")]
        public Task<string> GetRelease(
            [Description("Release id (make_nests prints it)")] string release,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (!Guid.TryParse(release, out var id))
                    return Error($"'{release}' is not a release id.");
                var record = await _server.Sets.GetReleaseAsync(id, cancellationToken);
                return record == null ? Error($"Release {id} is not on the nest server.") : FormatRelease(record);
            });

        [McpServerTool(Name = "undo_release", Title = "Undo Release", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Undo a release, all or nothing: nests it created are deleted (recoverable on the server) and drafts it merged into are restored to their earlier revision. Refused when a nest changed since the release unless that nest is listed in skipNests, which leaves it as it is.")]
        public Task<string> UndoRelease(
            [Description("Release id (make_nests prints it)")] string release,
            [Description("Nest ids to leave as they are because they changed since the release (optional)")] string[] skipNests = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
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

        // Why a merge would lose part of the draft it saves over; null when all of it can be read.
        private async Task<string> DraftLossRefusalAsync(NestRecord draft, CancellationToken cancellationToken)
        {
            var (archive, error) = await _lookup.ReadArchiveAsync(draft, cancellationToken);
            if (archive == null)
                return error;
            SheetSizeTrials.Read(archive, out var warnings);
            return ReadWarningsRefusal(draft.Name, warnings, accepted: false);
        }

        // What a layout that does not place every part holds, so it is never taken for a finished one.
        private static void AppendPartialLayout(StringBuilder sb, Nest nest)
        {
            sb.AppendLine("  Partial layout: saved with parts left to nest; renest_server_nest nests them all again.");
            foreach (var drawing in nest.Drawings.Where(d => !d.IsCutOff && d.Quantity.Required > 0))
                sb.AppendLine($"    {drawing.Name}: {drawing.Quantity.Required - drawing.Quantity.Remaining} placed, "
                    + $"{drawing.Quantity.Remaining} unplaced");
            var codes = nest.Plates.SelectMany(plate => plate.StockItemCodes).Distinct(StringComparer.Ordinal).ToList();
            if (codes.Count > 0)
                sb.AppendLine($"    MaterialLedger codes on its plates: {string.Join(", ", codes)}");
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
    }
}
