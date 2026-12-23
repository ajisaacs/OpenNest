using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.IO;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp.Database;

/// <summary>
/// What the nest server tools look up before they act: a drawing, set or nest by id or exact
/// name, a saved nest's contents, a material as the library spells it, the plan of a release and
/// the library lines and packages of a set estimate. Only reads the server.
/// </summary>
public sealed class NestServerLookup
{
    private readonly NestServerContext _server;

    public NestServerLookup(NestServerContext server)
    {
        _server = server;
    }

    /// <summary>
    /// The library drawing with this id or exact name; when several share the name, the one that
    /// is not archived. Null and an error when none matches or the name stays ambiguous.
    /// </summary>
    public async Task<(DrawingLibraryRecord Record, string Error)> ResolveDrawingAsync(string drawing,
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

    /// <summary>Every drawing set, archived ones included, with exactly this name, ignoring case.</summary>
    public async Task<List<DrawingSetRecord>> FindSetsByNameAsync(string name, CancellationToken cancellationToken)
    {
        var page = await _server.Sets.QueryAsync(new DrawingSetQuery
        {
            Search = name,
            IncludeArchived = true,
            Limit = DrawingSetQuery.MaxLimit,
        }, cancellationToken);
        return page.Items.Where(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    /// <summary>
    /// The drawing set with this id or exact name, read with its members; when several share the
    /// name, the one that is not archived. Null and an error when none matches or the name stays
    /// ambiguous.
    /// </summary>
    public async Task<(DrawingSetRecord Record, string Error)> ResolveSetAsync(string set, CancellationToken cancellationToken)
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

    /// <summary>
    /// The nest with this id or exact name, deleted nests left out. Null and an error when none
    /// or several match.
    /// </summary>
    public async Task<(NestRecord Record, string Error)> ResolveNestAsync(string nest, CancellationToken cancellationToken)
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

    /// <summary>Another live nest already holding this name, ignoring case; null when none does.</summary>
    public async Task<NestRecord> FindNestNamedAsync(string name, Guid exceptId, CancellationToken cancellationToken)
    {
        var page = await _server.Nests.QueryAsync(new NestQuery { Search = name, Limit = NestQuery.MaxLimit }, cancellationToken);
        return page.Items.FirstOrDefault(n => !n.Deleted && n.Id != exceptId
            && string.Equals(n.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The nest with this id or exact name, read from its archive with the record's fields
    /// applied to it (the archive can lag the record, which is authoritative). Null and an error
    /// when no single nest matches or it has no archive. The warnings name what could not be read,
    /// which a save over the record would lose.
    /// </summary>
    public async Task<(Nest Nest, NestRecord Record, IReadOnlyList<string> Warnings, string Error)> ReadNestAsync(string nest,
        CancellationToken cancellationToken)
    {
        var (record, error) = await ResolveNestAsync(nest, cancellationToken);
        if (record == null)
            return (null, null, null, error);
        var (archive, archiveError) = await ReadArchiveAsync(record, cancellationToken);
        if (archive == null)
            return (null, null, null, archiveError);
        var read = SheetSizeTrials.Read(archive, out var warnings);
        NestRecordFactory.ApplyMetadata(read, record);
        return (read, record, warnings, null);
    }

    /// <summary>
    /// The nests a tool was given as saved nests' ids or names and <c>.nest</c> file paths mixed
    /// (told apart by <see cref="Tools.InputTools.IsNestFile"/>), in that order. Null and the
    /// answer refusing them when one cannot be read or is given twice. Files need no nest server.
    /// </summary>
    public async Task<(List<Nest> Nests, string Refusal)> ReadNestsOrFilesAsync(IEnumerable<string> given,
        CancellationToken cancellationToken)
    {
        var nests = new List<Nest>();
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in given)
        {
            var (nest, source, refusal) = Tools.InputTools.IsNestFile(name)
                ? ReadNestFile(name)
                : await ReadServerNestAsync(name, cancellationToken);
            if (nest == null)
                return (null, refusal);
            if (!sources.Add(source))
                return (null, Error($"'{name}' is named twice."));
            nests.Add(nest);
        }
        return (nests, null);
    }

    private async Task<(Nest Nest, string Source, string Refusal)> ReadServerNestAsync(string name,
        CancellationToken cancellationToken)
    {
        var (nest, record, _, error) = await ReadNestAsync(name, cancellationToken);
        return nest == null ? (null, null, Error(error)) : (nest, record.Id.ToString(), null);
    }

    private static (Nest Nest, string Source, string Refusal) ReadNestFile(string path)
    {
        if (ToolRefusals.MissingFile(path) is { } missing)
            return (null, null, missing);
        try
        {
            var source = Path.GetFullPath(path);
            return (new NestReader(source).Read(), source, null);
        }
        catch (Exception ex)
        {
            return (null, null, Error($"'{path}' could not be read as a nest ({ex.Message})."));
        }
    }

    /// <summary>The nest's saved archive. Null and an error when the server holds none for it.</summary>
    public async Task<(byte[] Archive, string Error)> ReadArchiveAsync(NestRecord record, CancellationToken cancellationToken)
    {
        var archive = await _server.Nests.GetFileAsync(record.Id, cancellationToken);
        return archive == null ? (null, $"'{record.Name}' has no archive on the server.") : (archive, null);
    }

    // The material and grade as the library spells them (matched by SharedListNames.Key), or an
    // error when the library has no such material or grade and newMaterial does not allow one.
    public static ((string Material, string Grade) Spelled, string Error) SpellMaterial(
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

    /// <summary>
    /// The release plan of these sets and drawings, each resolved by id or exact name. Null and
    /// an error when a set or drawing cannot be read or the lines break Make Nests' limits.
    /// </summary>
    public async Task<(SetReleasePlan Plan, string Error)> BuildPlanAsync(ReleaseSetInput[] sets,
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

    /// <summary>
    /// The library <paramref name="sets"/> and <paramref name="drawings"/> as Make Nests takes
    /// them (resolved by id or exact name and checked by <see cref="SetReleasePlan"/>), for a set
    /// estimate, without packages. Only reads the server; null and an error when a set or
    /// drawing cannot be read or the lines break Make Nests' limits.
    /// </summary>
    public async Task<(Desktop.Estimating.SetEstimateLibrary Library, string Error)> LibraryLinesAsync(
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
    public async Task<(Dictionary<Guid, Drawing> Packages, List<string> Warnings, string Error)> LibraryPackagesAsync(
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

    /// <summary>A library drawing's package as Make Nests reads it.</summary>
    public static LibraryPackage ReadPackage(byte[] bytes)
    {
        var contents = DrawingPackage.Read(bytes);
        return new LibraryPackage(bytes, contents.Drawing, contents.Units, contents.Warnings);
    }
}
