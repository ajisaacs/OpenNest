using System.Globalization;
using OpenNest;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Converters;
using OpenNest.CutOffs;
using OpenNest.Geometry;

namespace OpenNest.Data;

/// <summary>Whether a nest drawing can be updated to its library drawing's latest revision, or why not.</summary>
public enum LibraryUpdateState
{
    /// <summary>The library holds a newer revision the nest can take.</summary>
    Available,

    /// <summary>The nest already has the latest revision.</summary>
    Current,

    /// <summary>The drawing has no library link.</summary>
    NotFromLibrary,

    /// <summary>The drawing came from the library on another server.</summary>
    OtherServer,

    /// <summary>The library drawing is archived.</summary>
    Archived,

    /// <summary>The library no longer holds the drawing.</summary>
    Missing,

    /// <summary>The latest revision is drawn in other units than the nest.</summary>
    OtherUnits,
}

/// <summary>One nest drawing compared with the library: its revision here, the latest one, and whether it can be updated.</summary>
public sealed class LibraryUpdateCandidate
{
    internal LibraryUpdateCandidate(Drawing drawing, LibraryUpdateState state, DrawingLibraryRecord? record, string reason)
    {
        Drawing = drawing;
        State = state;
        Record = record;
        Reason = reason;
    }

    public Drawing Drawing { get; }

    public LibraryUpdateState State { get; }

    /// <summary>The library's current record, or null when there is none to compare with.</summary>
    public DrawingLibraryRecord? Record { get; }

    /// <summary>The library revision the nest holds, or null for a drawing that is not from a library.</summary>
    public int? NestRevision => Drawing.Library?.Revision;

    public int? LatestRevision => Record?.Revision;

    /// <summary>Why the drawing is skipped; empty when it can be updated.</summary>
    public string Reason { get; }

    public bool CanUpdate => State == LibraryUpdateState.Available;
}

/// <summary>One drawing to update: the nest's drawing, the library's current record and that revision's package.</summary>
public sealed record LibraryUpdateRequest(Drawing Drawing, DrawingLibraryRecord Record, LibraryPackage Package);

/// <summary>One drawing of a planned update: the revision that replaces it, or why it is left alone.</summary>
public sealed class LibraryUpdateItem
{
    internal LibraryUpdateItem(Drawing previous, DrawingLibraryRecord record, Drawing? drawing, Vector cornerShift,
        IReadOnlyList<string> warnings, string refusal)
    {
        Previous = previous;
        Record = record;
        Drawing = drawing;
        CornerShift = cornerShift;
        Warnings = warnings;
        Refusal = refusal;
    }

    /// <summary>The nest's drawing before the update.</summary>
    public Drawing Previous { get; }

    public DrawingLibraryRecord Record { get; }

    /// <summary>The new revision that replaces <see cref="Previous"/>; null when refused.</summary>
    public Drawing? Drawing { get; }

    /// <summary>Operator-facing notes to show before the update.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Why this drawing is not updated; empty when it is.</summary>
    public string Refusal { get; }

    public bool IsRefused => Refusal.Length > 0;

    /// <summary>
    /// From the new outline's lower-left corner to the old one's, in the drawings' own frame: what a
    /// part's location moves by, turned with the part, so that corner stays where it was on the sheet.
    /// Zero when the revisions agree on their origin.
    /// </summary>
    internal Vector CornerShift { get; }
}

/// <summary>
/// Updates drawings of a nest to the library's latest revision and keeps the layout.
/// <see cref="FindAsync"/> compares the nest with the library, <see cref="Plan"/> decides what
/// each update does before anything changes, and <see cref="Apply"/> does it: the new revision
/// takes the old drawing's place, and every placed part is replaced at the same place in the cut
/// sequence, location and rotation. <see cref="CheckAsync"/> then runs the layout check on the plates it
/// changed. The rules, also in docs/nest-storage.md:
/// <list type="bullet">
/// <item>The nest keeps its required quantity, color and common-line permission. Everything else
/// comes from the library, as an insert takes it, so edits made to the nest's copy are replaced.</item>
/// <item>The drawing's lower-left corner stays where it was on the sheet, so a revision with another
/// origin does not move its parts, and one with another size grows or shrinks from that corner.</item>
/// <item>Lead-ins of replaced parts are removed (they belong to the old outline), which leaves their
/// plates' cutting plans out of date. Common-line groups are kept and re-checked.</item>
/// <item>Another material, grade or thickness drops the cut pins, as an insert does; other units are refused.</item>
/// </list>
/// </summary>
public sealed class LibraryDrawingUpdate
{
    private readonly List<(int Number, Plate Plate)> _changed = new();
    private bool _applied;

    private LibraryDrawingUpdate(Nest nest, IReadOnlyList<LibraryUpdateItem> items)
    {
        Nest = nest;
        Items = items;
    }

    public Nest Nest { get; }

    public IReadOnlyList<LibraryUpdateItem> Items { get; }

    /// <summary>The drawings that will change.</summary>
    public IEnumerable<LibraryUpdateItem> Updates => Items.Where(item => !item.IsRefused);

    /// <summary>The plates <see cref="Apply"/> changed, with their 1-based numbers; empty before it.</summary>
    public IReadOnlyList<(int Number, Plate Plate)> ChangedPlates => _changed;

    /// <summary>How many placed parts <see cref="Apply"/> replaced.</summary>
    public int ReplacedParts { get; private set; }

    /// <summary>
    /// Compares every drawing of <paramref name="nest"/> (cut-offs excluded) with the library on
    /// <paramref name="serverUrl"/>, in name order. The nest is read before the first request.
    /// </summary>
    public static async Task<IReadOnlyList<LibraryUpdateCandidate>> FindAsync(Nest nest, string serverUrl,
        IDrawingLibraryStore library, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(library);
        var serverKey = ServerKey(serverUrl);
        var records = new Dictionary<Guid, DrawingLibraryRecord?>();
        var candidates = new List<LibraryUpdateCandidate>();
        foreach (var drawing in nest.Drawings.Where(d => d is { IsCutOff: false })
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ToList())
        {
            DrawingLibraryRecord? record = null;
            if (drawing.Library is { } link && link.ServerKey == serverKey
                && !records.TryGetValue(link.Id, out record))
                records[link.Id] = record = await library.GetAsync(link.Id, cancellationToken);
            candidates.Add(Compare(nest, serverKey, drawing, record));
        }

        return candidates;
    }

    /// <summary>
    /// Plans updating the requested drawings together. Nothing in the nest changes; the packages'
    /// drawings become the nest's copies, so each package serves one plan.
    /// </summary>
    public static LibraryDrawingUpdate Plan(Nest nest, string serverUrl, IReadOnlyList<LibraryUpdateRequest> requests)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(requests);
        var serverKey = ServerKey(serverUrl);
        // Every present name stays reserved, also a drawing's own that is about to change, so no
        // two drawings of one update can end up with the same name.
        var names = nest.Drawings.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
        var items = new List<LibraryUpdateItem>();
        foreach (var request in requests)
        {
            if (!nest.Drawings.Any(d => ReferenceEquals(d, request.Drawing))
                || items.Any(item => ReferenceEquals(item.Previous, request.Drawing)))
                throw new ArgumentException("Each drawing must be in the nest and listed once.", nameof(requests));
            if (request.Drawing.Library is { } link && link.Id != request.Record.Id)
                throw new ArgumentException("The record is for another library drawing.", nameof(requests));
            items.Add(PlanOne(nest, serverKey, request, names));
        }

        return new LibraryDrawingUpdate(nest, items);
    }

    /// <summary>
    /// Changes the nest; call at most once. The caller records it as one undo step and rolls back if it throws.
    /// </summary>
    public void Apply()
    {
        if (_applied)
            throw new InvalidOperationException("This library update was already applied.");
        var updates = Updates.ToList();
        if (updates.FirstOrDefault(item => !Nest.Drawings.Any(d => ReferenceEquals(d, item.Previous))) is { } gone)
            throw new InvalidOperationException($"'{gone.Previous.Name}' is no longer in this nest.");
        _applied = true;
        if (updates.Count == 0)
            return;

        // By reference: drawings are equal when their names are.
        var byDrawing = new Dictionary<Drawing, LibraryUpdateItem>(ReferenceEqualityComparer.Instance);
        foreach (var item in updates)
            byDrawing.Add(item.Previous, item);
        // A name in the set can be stale after a rename, so the set is rebuilt; that also keeps the order.
        var drawings = Nest.Drawings.Select(d => byDrawing.TryGetValue(d, out var item) ? item.Drawing! : d).ToList();
        Nest.Drawings.Clear();
        foreach (var drawing in drawings)
            Nest.Drawings.Add(drawing);

        // The list can gain a trailing empty plate while plates change, so walk a copy.
        var plates = Nest.Plates.ToList();
        for (var i = 0; i < plates.Count; i++)
        {
            var replaced = ReplaceParts(plates[i], byDrawing);
            if (replaced == 0)
                continue;
            ReplacedParts += replaced;
            _changed.Add((i + 1, plates[i]));
        }
    }

    /// <summary>
    /// Checks the plates <see cref="Apply"/> changed for overlaps, part and edge spacing, clamps and
    /// broken common lines. The plates are read before the first await; the analysis runs on a worker.
    /// </summary>
    public Task<IReadOnlyList<LibraryUpdatePlateCheck>> CheckAsync(CancellationToken cancellationToken = default)
    {
        var captured = _changed.Select(p => LibraryUpdatePlateCheck.Capture(p.Number, p.Plate, cancellationToken)).ToList();
        return Task.Run<IReadOnlyList<LibraryUpdatePlateCheck>>(
            () => captured.Select(analyze => analyze(cancellationToken)).ToList(), cancellationToken);
    }

    /// <summary>What <see cref="Apply"/> changed, then what <paramref name="checks"/> found, for the operator.</summary>
    public string Describe(IReadOnlyList<LibraryUpdatePlateCheck> checks)
    {
        ArgumentNullException.ThrowIfNull(checks);
        var lines = new List<string>();
        foreach (var item in Updates)
            lines.Add($"Updated '{item.Drawing!.Name}' from revision {item.Previous.Library!.Revision} to {item.Record.Revision}.");
        foreach (var item in Items.Where(item => item.IsRefused))
            lines.Add($"Not updated: '{item.Previous.Name}'. {item.Refusal}");
        if (_changed.Count == 0)
            return string.Join(Environment.NewLine, lines);

        lines.Add($"Replaced {Count(ReplacedParts, "placed part")} on {Count(_changed.Count, "plate")}.");
        lines.Add("");
        if (checks.Count > 0 && checks.All(check => check.IsClear))
            lines.Add("The layout check found no problems on those plates.");
        else
        {
            lines.Add("The layout check needs your attention:");
            lines.AddRange(checks.Where(check => !check.IsClear)
                .Select(check => $"- Plate {check.PlateNumber}: {string.Join("; ", check.Findings)}."));
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static LibraryUpdateCandidate Compare(Nest nest, string serverKey, Drawing drawing, DrawingLibraryRecord? record)
    {
        LibraryUpdateCandidate Skip(LibraryUpdateState state, string reason) => new(drawing, state, record, reason);

        if (drawing.Library is not { } link)
            return Skip(LibraryUpdateState.NotFromLibrary, "Not from the library");
        if (link.ServerKey != serverKey)
            return Skip(LibraryUpdateState.OtherServer, $"From the drawing library on another server ({link.ServerKey})");
        if (record == null)
            return Skip(LibraryUpdateState.Missing, "No longer in the drawing library on this server");
        if (record.Archived)
            return Skip(LibraryUpdateState.Archived, "Archived in the library");
        if (record.Revision <= link.Revision)
            return Skip(LibraryUpdateState.Current, record.Revision == link.Revision
                ? "Already the latest revision"
                : "The library holds an older revision");
        if (LibraryDrawingInsert.UnitsRefusal(nest, record) is { } refusal)
            return Skip(LibraryUpdateState.OtherUnits, refusal);
        return new LibraryUpdateCandidate(drawing, LibraryUpdateState.Available, record, "");
    }

    private static LibraryUpdateItem PlanOne(Nest nest, string serverKey, LibraryUpdateRequest request, HashSet<string> names)
    {
        var (previous, record, package) = request;
        LibraryUpdateItem Refuse(string reason) => new(previous, record, null, Vector.Zero, Array.Empty<string>(), reason);

        var candidate = Compare(nest, serverKey, previous, record);
        if (!candidate.CanUpdate)
            return Refuse(candidate.Reason.EndsWith('.') ? candidate.Reason : candidate.Reason + ".");
        // The drawing set is keyed by name, so rebuilding it would lose one of the two and its parts.
        if (nest.Drawings.GroupBy(d => d.Name, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1) is { } twins)
            return Refuse($"This nest has more than one drawing named '{twins.Key}'. Rename one of them first.");
        if (LibraryDrawingInsert.PackageRefusal(nest, record, package) is { } refusal)
            return Refuse(refusal);

        var drawing = package.Drawing;
        var warnings = package.Warnings.ToList();
        var differences = LibraryDrawingInsert.AdoptRecord(nest, record, drawing,
            LibraryDrawingInsert.LinkTo(serverKey, record));
        if (differences.Count > 0)
            warnings.Add($"It differs from this nest: {string.Join("; ", differences)}. "
                + "Its drawing cut pins are dropped and the nest's cutting settings apply.");

        // These are the nest's own choices; the library never stores the common-line permission.
        drawing.Quantity.Required = previous.Quantity.Required;
        drawing.Color = previous.Color;
        drawing.HasCustomColor = previous.HasCustomColor;
        drawing.AllowCommonLine = previous.AllowCommonLine;
        drawing.UnloadOverride ??= previous.UnloadOverride;
        if (drawing.FormedOverride == null && previous.FormedOverride is { } formed)
            drawing.SetFormed(formed);
        if (drawing.TreadSide == TreadSide.NotSet)
            drawing.TreadSide = previous.IsFlipped == drawing.IsFlipped
                ? previous.TreadSide
                : TreadPlate.Flipped(previous.TreadSide);

        if (drawing.Name != previous.Name)
        {
            if (names.Add(drawing.Name))
                warnings.Add($"The library now calls it '{drawing.Name}', and so will this nest.");
            else
            {
                warnings.Add($"The library calls it '{drawing.Name}', but another drawing in this nest has that name, "
                    + $"so it stays '{previous.Name}' here.");
                drawing.Name = previous.Name;
            }
        }

        if (previous.IsFlipped != drawing.IsFlipped)
            warnings.Add(previous.IsFlipped
                ? "It is flipped to cut bottom side up in this nest, and the library's revision is "
                    + "not. Flip it again in the CAD Converter after updating."
                : "The library's revision is flipped to cut bottom side up, and this nest's is "
                    + "not.");

        var before = MaterialBox(previous);
        var after = MaterialBox(drawing);
        var tolerance = nest.Units == Units.Millimeters ? 0.025 : 0.001;
        if (System.Math.Abs(before.Length - after.Length) > tolerance || System.Math.Abs(before.Width - after.Width) > tolerance)
            warnings.Add($"Its size changes from {Number(before.Length)} x {Number(before.Width)} to "
                + $"{Number(after.Length)} x {Number(after.Width)}. Each placed part keeps the drawing's lower-left "
                + "corner where it is, so it can now overlap its neighbors or leave a gap.");
        // Below the tolerance the corner only moved with a cleaned-up outline: keep the location exactly.
        var shift = before.Location - after.Location;
        if (shift.DistanceTo(Vector.Zero) <= tolerance)
            shift = Vector.Zero;

        var placed = nest.Plates.SelectMany(plate => plate.Parts).Where(part => ReferenceEquals(part.BaseDrawing, previous)).ToList();
        var withLeadIns = placed.Count(part => part.HasManualLeadIns);
        if (withLeadIns > 0)
            warnings.Add($"{Count(withLeadIns, "placed part")} {(withLeadIns == 1 ? "has" : "have")} lead-ins, which are "
                + "removed. Run Plan Cutting again before posting.");

        return new LibraryUpdateItem(previous, record, drawing, shift, warnings, "");
    }

    private static int ReplaceParts(Plate plate, Dictionary<Drawing, LibraryUpdateItem> byDrawing)
    {
        var replacements = new Dictionary<Part, Part>(ReferenceEqualityComparer.Instance);
        foreach (var part in plate.Parts)
            if (byDrawing.TryGetValue(part.BaseDrawing, out var item))
                replacements.TryAdd(part, Replacement(part, item));
        if (replacements.Count == 0)
            return 0;

        // Removing a part takes it out of its common-line group, so rebuild the groups afterwards.
        var groups = plate.CommonLines
            .Select((group, index) => (Index: index, group.Kerf, Members: group.Members.ToList()))
            .Where(group => group.Members.Any(replacements.ContainsKey))
            .ToList();
        foreach (var group in Enumerable.Reverse(groups))
            plate.CommonLines.RemoveAt(group.Index);

        var replaced = 0;
        for (var i = 0; i < plate.Parts.Count; i++)
        {
            if (!replacements.TryGetValue(plate.Parts[i], out var replacement))
                continue;
            // Insert first: the plate must never be empty, or its window drops it.
            plate.Parts.Insert(i, replacement);
            plate.Parts.RemoveAt(i + 1);
            replaced++;
        }

        foreach (var group in groups)
            plate.CommonLines.Insert(group.Index, new CommonLines.CommonLineGroup(
                group.Members.Select(member => replacements.GetValueOrDefault(member, member)), group.Kerf));

        // As Remove Lead-Ins does: a plan's raises go with the last of its lead-ins.
        if (!plate.Parts.Any(part => part.HasManualLeadIns))
            plate.ClearCutOffRaises();

        // Cut-offs are trimmed to the parts beside them.
        if (plate.CutOffs.Count > 0)
            plate.RegenerateCutOffs(plate.CutOffSettings ?? new CutOffSettings());

        // Both stamps leave the parts' programs out, so the plate could read as planned or posted with
        // the old outline: now without lead-ins, or later once lead-ins are placed at the same poses.
        if (plate.CuttingPlan is { } plan)
            plate.CuttingPlan = plan with { Fingerprint = CuttingPlanStamp.Supersede(plan.Fingerprint) };
        if (plate.PostedLayout is { } posted)
            plate.PostedLayout = CuttingPlanStamp.Supersede(posted);
        return replaced;
    }

    private static Part Replacement(Part part, LibraryUpdateItem item)
    {
        // The turn from the drawing as drawn, as a saved nest stores it.
        var turn = part.Rotation - item.Previous.Program.Rotation;
        var replacement = new Part(item.Drawing)
        {
            DrawingPinsOff = part.DrawingPinsOff,
            DisplayOnly = part.DisplayOnly,
        };
        if (!OpenNest.Math.Tolerance.IsEqualTo(turn, 0))
            replacement.Rotate(turn);
        replacement.Location = item.CornerShift == Vector.Zero
            ? part.Location
            : part.Location + item.CornerShift.Rotate(turn);
        return replacement;
    }

    // Marks and rapids say nothing about where the material is.
    private static Box MaterialBox(Drawing drawing)
    {
        var material = ConvertProgram.ToGeometry(drawing.Program).Where(e => SpecialLayers.IsMaterial(e.Layer)).ToList();
        return material.Count > 0 ? material.GetBoundingBox() : drawing.Program.BoundingBox();
    }

    private static string ServerKey(string serverUrl)
    {
        var key = ServerUrl.Key(serverUrl);
        return key.Length > 0 ? key
            : throw new ArgumentException("A library update needs the server in use.", nameof(serverUrl));
    }

    internal static string Count(int count, string noun) => $"{count:N0} {noun}{(count == 1 ? "" : "s")}";

    private static string Number(double value) => value.ToString("0.####", CultureInfo.CurrentCulture);
}
