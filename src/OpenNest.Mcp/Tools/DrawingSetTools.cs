using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ModelContextProtocol.Server;
using OpenNest.Data;
using OpenNest.Mcp.Database;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Tools
{
    /// <summary>
    /// Database-mode tools for the nest server's drawing sets (assemblies/kits of library drawings):
    /// searching them, reading one, creating one and changing or archiving one.
    /// </summary>
    [McpServerToolType]
    public class DrawingSetTools
    {
        private readonly NestServerContext _server;
        private readonly NestServerLookup _lookup;

        public DrawingSetTools(NestServerContext server)
        {
            _server = server;
            _lookup = new NestServerLookup(server);
        }

        [McpServerTool(Name = "search_sets", Title = "Search Drawing Sets", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Search the nest server's drawing sets (assemblies/kits of library drawings) by name text and customer.")]
        public Task<string> SearchSets(
            [Description("Text to search for in set names (optional)")] string search = null,
            [Description("Customer (optional)")] string customer = null,
            [Description("Include archived sets (default false)")] bool includeArchived = false,
            [Description("Results to skip (default 0)")] int offset = 0,
            [Description("Most results to return (default 50, at most 500)")] int limit = 50,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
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

        [McpServerTool(Name = "get_set", Title = "Get Drawing Set", ReadOnly = true, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("One drawing set by id or exact name, with every member's drawing, quantity per kit, material and thickness.")]
        public Task<string> GetSet(
            [Description("Set id, or its exact name")] string set,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (record, error) = await _lookup.ResolveSetAsync(set, cancellationToken);
                return record == null ? Error(error) : FormatSet(record);
            });

        [McpServerTool(Name = "create_set", Title = "Create Drawing Set", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false)]
        [Description("Create a drawing set on the nest server from library drawings and per-kit quantities. Refuses a name another set already has.")]
        public Task<string> CreateSet(
            [Description("Set name, e.g. '1001 A01 Rack'")] string name,
            [Description("Members: [{\"drawing\": id or exact name, \"quantity\": per kit}]")] DrawingQuantityInput[] members,
            [Description("Customer (optional)")] string customer = null,
            [Description("Notes (optional)")] string notes = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                if (string.IsNullOrWhiteSpace(name))
                    return Error("A set needs a name.");
                var existing = await _lookup.FindSetsByNameAsync(name.Trim(), cancellationToken);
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

        [McpServerTool(Name = "update_set", Title = "Update Drawing Set", ReadOnly = false, Destructive = true, Idempotent = true, OpenWorld = false)]
        [Description("Change a drawing set: rename it, change its customer, notes or members, or archive or restore it. Omitted fields keep their current value; members, when given, replace the whole list. Archiving hides the set by default and keeps releases already made. An archived set's details can be changed only together with archived: false, which restores it first; details and archiving together save two revisions (the edit, then the archive). Nothing is saved when nothing differs. The result lists each field that changed, old -> new.")]
        public Task<string> UpdateSet(
            [Description("Set id, or its exact name")] string set,
            [Description("New name (optional)")] string name = null,
            [Description("New customer (optional)")] string customer = null,
            [Description("New notes (optional)")] string notes = null,
            [Description("New member list, replacing the current one: [{\"drawing\": id or exact name, \"quantity\": per kit}] (optional)")] DrawingQuantityInput[] members = null,
            [Description("true archives the set, false restores it; omit to leave it as it is (optional)")] bool? archived = null,
            CancellationToken cancellationToken = default) =>
            _server.RunAsync(async () =>
            {
                var (current, error) = await _lookup.ResolveSetAsync(set, cancellationToken);
                if (current == null)
                    return Error(error);
                if (name != null && !string.Equals(name.Trim(), current.Name, StringComparison.OrdinalIgnoreCase)
                    && (await _lookup.FindSetsByNameAsync(name.Trim(), cancellationToken)).FirstOrDefault(s => s.Id != current.Id) is { } clash)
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

        private async Task<(List<DrawingSetMember> Members, string Error)> ResolveMembersAsync(
            DrawingQuantityInput[] members, CancellationToken cancellationToken)
        {
            if (members == null || members.Length == 0)
                return (null, "A set needs at least one member.");
            var resolved = new List<DrawingSetMember>();
            foreach (var member in members)
            {
                var (drawing, error) = await _lookup.ResolveDrawingAsync(member?.Drawing, cancellationToken);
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
    }
}
