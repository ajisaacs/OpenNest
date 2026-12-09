using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using OpenNest.Data;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Desktop.Estimating;

public static partial class NestEstimator
{
    /// <summary>
    /// A dry run of Make Nests for a quote over session items only; see
    /// <see cref="EstimateSet(IReadOnlyList{SetEstimateItem}, SetEstimateLibrary, SetEstimateOptions, IProgress{SetEstimateProgress}, CancellationToken)"/>.
    /// </summary>
    public static SetEstimate EstimateSet(IReadOnlyList<SetEstimateItem> items, SetEstimateOptions options = null,
        IProgress<SetEstimateProgress> progress = null, CancellationToken token = default) =>
        EstimateSet(items, null, options, progress, token);

    /// <summary>
    /// A dry run of Make Nests for a quote: groups the items and the library's sets and drawings
    /// as Make Nests groups them (<see cref="SetReleasePlan"/>, with its limits), nests each group
    /// on a throwaway nest made as File &gt; New makes Make Nests' nests, with Make Nests' Auto Nest
    /// (<see cref="ReleaseRenest.RunHeadlessAsync"/>, no MaterialLedger stock) and engine, then
    /// estimates each nest with <see cref="Estimate"/>, which plans its plates on a copy. Every
    /// group is nested fresh: unlike Make Nests, nothing is merged into an existing Draft nest.
    /// Nothing is saved, recorded or numbered, no server is written, and the input drawings are
    /// copied, never changed. Runs on the caller's thread.
    /// </summary>
    /// <param name="items">Drawings outside the library (session drawings); may be empty.</param>
    /// <param name="library">Library sets and drawings with the packages of every drawing whose group is nested; null for none.</param>
    /// <exception cref="ArgumentException">
    /// An item has no drawing, lists a drawing listed before or a cut-off, or a quantity, sheet
    /// size, engine name or time limit is not valid; there are more sets, or more drawings
    /// outside sets, than Make Nests takes; a library drawing of a nested group has no package;
    /// or the estimate's cut parameters are not in a nested group's units, or its cutting
    /// parameters meet nested groups in two unit systems.
    /// </exception>
    public static SetEstimate EstimateSet(IReadOnlyList<SetEstimateItem> items, SetEstimateLibrary library,
        SetEstimateOptions options = null, IProgress<SetEstimateProgress> progress = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        options ??= new SetEstimateOptions();
        CheckSizes(options);
        if (options.TimeLimit is { } limit && (limit <= TimeSpan.Zero || limit > DeadlineNestingEngine.MaxLimit))
            throw new ArgumentOutOfRangeException(nameof(options), limit,
                $"The time limit must be positive and at most {DeadlineNestingEngine.MaxLimit}.");
        var warnings = new List<string>();
        var engineName = EngineFor(options, warnings);
        var (plan, itemOf) = Plan(items, library);
        var nestedGroups = plan.Groups.Where(g => g.CanRelease).ToList();
        var packages = Packages(nestedGroups, itemOf, library);
        token.ThrowIfCancellationRequested();

        var (defaults, machines, supportGrid) = SetSettings(options, warnings);
        var machine = MachineSettingsSource.DefaultMachine(defaults, machines);
        var estimateOptions = (options.Estimate ?? new NestEstimateOptions()) with { Machine = machine, PlateIndices = null };
        if (estimateOptions.CutParameters is { } feeds
            && nestedGroups.FirstOrDefault(g => g.Units != feeds.Units) is { } other)
            throw new ArgumentException($"The cut parameters are in {feeds.Units}, but {Describe(other)} is in {other.Units}.",
                nameof(options));
        if (estimateOptions.CuttingParameters != null && nestedGroups.Select(g => g.Units).Distinct().Count() > 1)
            throw new ArgumentException("The cutting parameters carry no units, but the groups to nest are in "
                + string.Join(" and ", nestedGroups.Select(g => g.Units).Distinct()) + "; leave them out.", nameof(options));
        if (estimateOptions.ShopRates == null)
        {
            // Read once for every group.
            estimateOptions = estimateOptions with { ShopRates = LoadShopRates(out var ratesStatus) };
            if (ratesStatus == ShopRatesStatus.Invalid)
                warnings.Add("The shop rates could not be read, so no money was estimated.");
        }
        estimateOptions = estimateOptions with
        {
            Materials = estimateOptions.Materials ?? machines.SelectMany(m => m.Materials).ToList(),
        };
        warnings.AddRange(plan.SkippedArchived.Select(m =>
            $"'{m.Drawing?.Name ?? m.DrawingId.ToString()}' is archived in the library, so it was left out."));

        var lines = new SetEstimateDrawing[items.Count];
        var libraryLines = new List<SetEstimateDrawing>();
        SetEstimateDrawing Line(SetReleaseItem item, string key, DrawingEstimate estimate)
        {
            if (itemOf.TryGetValue(item.Drawing, out var i))
                return lines[i] = new SetEstimateDrawing(items[i], null, items[i].Drawing, key, estimate);
            var line = new SetEstimateDrawing(null, item, packages.GetValueOrDefault(item.Drawing.Id), key, estimate);
            libraryLines.Add(line);
            return line;
        }

        var groups = new List<SetEstimateGroup>(plan.Groups.Count);
        for (var g = 0; g < plan.Groups.Count; g++)
        {
            token.ThrowIfCancellationRequested();
            var group = plan.Groups[g];
            var text = Describe(group);
            warnings.AddRange(group.Warnings.Select(w => $"{text}: {w}"));
            if (!group.CanRelease)
            {
                warnings.Add($"{text}: not nested, as Make Nests would refuse it: {group.Refusal}");
                var refused = group.Items.Select(item => Line(item, group.Key, null)).ToList();
                groups.Add(new SetEstimateGroup(group, refused, null, null, null, null, null, group.Warnings));
                continue;
            }

            var nest = NewNestSource.CreateDefaultNest(defaults, machines, group, supportGrid);
            nest.Name = $"Estimate {g + 1}";
            nest.Status = NestStatus.Quote;
            if (plan.Customer.Length > 0)
                nest.Customer = plan.Customer;
            var copies = new Dictionary<SetReleaseItem, Drawing>(ReferenceEqualityComparer.Instance);
            foreach (var item in group.Items)
            {
                var source = itemOf.TryGetValue(item.Drawing, out var i) ? items[i].Drawing : packages[item.Drawing.Id];
                var copy = CopyDrawing(source, group.Units);
                copy.Quantity.Required = item.Quantity;
                copy.Material = new Material(Text(item.Drawing.MaterialName, group.MaterialName),
                    Text(item.Drawing.MaterialGrade, group.MaterialGrade), copy.Material?.Density ?? 0);
                nest.Drawings.Add(copy);
                copies.Add(item, copy);
            }
            ApplyStock(nest, machine, SizesFor(options, group.Key));

            progress?.Report(new SetEstimateProgress(g, plan.Groups.Count, group.Key, SetEstimateStage.Nesting));
            string note = null;
            string error = null;
            var nested = false;
            try
            {
                INestingEngine engine = NestingEngineRegistry.Create(engineName);
                if (options.TimeLimit is { } timeLimit)
                    engine = new DeadlineNestingEngine(engine, timeLimit);
                // No ledger: no MaterialLedger codes, and the solve completes on this thread.
                var renested = ReleaseRenest.RunHeadlessAsync(nest, null, engine, engineName,
                    Nest.DefaultMinimumRemnantDimension, token).GetAwaiter().GetResult();
                note = renested.Note;
                nested = renested.Nested;
                if (!nested)
                    warnings.Add($"{text}: {note}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // As Make Nests: the nest is kept without plates.
                nest.Plates.Clear();
                nest.UpdateDrawingQuantities();
                error = $"Auto Nest failed: {ex.Message}";
                warnings.Add($"{text}: {error}");
            }

            // A group with no layout has no estimate, so its money and time read as unknown, not zero.
            NestEstimate estimate = null;
            if (nested)
            {
                progress?.Report(new SetEstimateProgress(g, plan.Groups.Count, group.Key, SetEstimateStage.Estimating));
                estimate = Estimate(nest, estimateOptions, token);
                warnings.AddRange(estimate.Warnings.Select(w => $"{text}: {w}"));
            }
            var byCopy = estimate?.Drawings.ToDictionary(d => d.Drawing, ReferenceEqualityComparer.Instance);
            var drawings = group.Items.Select(item => Line(item, group.Key, byCopy?.GetValueOrDefault(copies[item]))).ToList();
            groups.Add(new SetEstimateGroup(group, drawings, nest, estimate, engineName, note, error, group.Warnings));
        }

        var firstListed = FirstListed(library);
        return new SetEstimate(groups,
            lines.Concat(libraryLines.OrderBy(l => firstListed[l.LibraryItem.Drawing.Id])).ToList(), warnings);
    }

    /// <summary>
    /// The Make Nests groups <see cref="EstimateSet(IReadOnlyList{SetEstimateItem}, SetEstimateLibrary, SetEstimateOptions, IProgress{SetEstimateProgress}, CancellationToken)"/>
    /// would make of <paramref name="items"/> and <paramref name="library"/>, without nesting or
    /// reading any package: which groups it nests (<see cref="SetReleaseGroup.CanRelease"/>) and
    /// in which units, so a caller reads only the packages and settings those need. The records
    /// standing for the items get new ids on every call.
    /// </summary>
    /// <exception cref="ArgumentException">As <see cref="EstimateSet(IReadOnlyList{SetEstimateItem}, SetEstimateLibrary, SetEstimateOptions, IProgress{SetEstimateProgress}, CancellationToken)"/> for the items and library lines.</exception>
    public static SetReleasePlan PlanSet(IReadOnlyList<SetEstimateItem> items, SetEstimateLibrary library = null)
    {
        ArgumentNullException.ThrowIfNull(items);
        return Plan(items, library).Plan;
    }

    // Make Nests' own grouping: the library's sets and drawings as Make Nests takes them, with
    // records standing for the items as drawings on their own, and each such record's item index.
    private static (SetReleasePlan Plan, Dictionary<DrawingLibraryRecord, int> ItemOf) Plan(
        IReadOnlyList<SetEstimateItem> items, SetEstimateLibrary library)
    {
        CheckItems(items);
        var sets = library?.Sets ?? Array.Empty<SetReleasePlanLine>();
        var own = library?.Drawings ?? Array.Empty<SetReleaseDrawingLine>();
        if (items.Count + own.Count > SetReleaseRules.MaxDrawingLines)
            throw new ArgumentException($"Estimate at most {SetReleaseRules.MaxDrawingLines} drawings outside sets: "
                + $"{items.Count} session drawing(s) and {own.Count} library drawing(s) on their own were given. "
                + "A set's members do not count.", nameof(items));
        var records = items.Select(RecordFor).ToList();
        var itemOf = new Dictionary<DrawingLibraryRecord, int>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < records.Count; i++)
            itemOf.Add(records[i], i);
        var plan = SetReleasePlan.Build(sets,
            own.Concat(records.Select((record, index) => new SetReleaseDrawingLine(record, items[index].Quantity))).ToList(),
            library?.IncludeArchived ?? false);
        return (plan, itemOf);
    }

    // The package of every library drawing in a group that will be nested.
    private static IReadOnlyDictionary<Guid, Drawing> Packages(IEnumerable<SetReleaseGroup> nested,
        Dictionary<DrawingLibraryRecord, int> itemOf, SetEstimateLibrary library)
    {
        var packages = library?.Packages ?? new Dictionary<Guid, Drawing>();
        foreach (var item in nested.SelectMany(g => g.Items).Where(i => !itemOf.ContainsKey(i.Drawing)))
        {
            if (!packages.TryGetValue(item.Drawing.Id, out var drawing) || drawing == null)
                throw new ArgumentException($"Library drawing '{item.Drawing.Name}' (id {item.Drawing.Id}) has no package, "
                    + "but its group is nested.", nameof(library));
            if (drawing.IsCutOff)
                throw new ArgumentException($"'{drawing.Name}' is a cut-off, not a part.", nameof(library));
        }
        return packages;
    }

    // Each library drawing's position as the sets, then the drawings on their own, first list it.
    private static Dictionary<Guid, int> FirstListed(SetEstimateLibrary library)
    {
        var order = new Dictionary<Guid, int>();
        if (library == null)
            return order;
        var ids = (library.Sets ?? Array.Empty<SetReleasePlanLine>()).SelectMany(l => l.Set.Members.Select(m => m.DrawingId))
            .Concat((library.Drawings ?? Array.Empty<SetReleaseDrawingLine>()).Select(d => d.Drawing.Id));
        foreach (var id in ids)
            order.TryAdd(id, order.Count);
        return order;
    }

    private static void CheckItems(IReadOnlyList<SetEstimateItem> items)
    {
        var seen = new HashSet<Drawing>(ReferenceEqualityComparer.Instance);
        foreach (var item in items)
        {
            if (item?.Drawing == null)
                throw new ArgumentException("Every line needs a drawing.", nameof(items));
            if (item.Drawing.IsCutOff)
                throw new ArgumentException($"'{item.Drawing.Name}' is a cut-off, not a part.", nameof(items));
            if (item.Quantity < 1 || item.Quantity > SetReleaseRules.MaxDrawingQuantity)
                throw new ArgumentOutOfRangeException(nameof(items), item.Quantity,
                    $"The quantity of '{item.Drawing.Name}' must be between 1 and {SetReleaseRules.MaxDrawingQuantity}.");
            if (!seen.Add(item.Drawing))
                throw new ArgumentException($"'{item.Drawing.Name}' is listed twice. List it once with a larger quantity.",
                    nameof(items));
            if (item.Thickness is { } thickness && !(double.IsFinite(thickness) && thickness >= 0))
                throw new ArgumentException($"The thickness of '{item.Drawing.Name}' must be zero or more.", nameof(items));
            if (item.Units is { } units && !Enum.IsDefined(units))
                throw new ArgumentException($"The units of '{item.Drawing.Name}' are not supported.", nameof(items));
            if (item.CutType is { } cutType && !Enum.IsDefined(cutType))
                throw new ArgumentException($"The cut type of '{item.Drawing.Name}' is not supported.", nameof(items));
        }
    }

    private static void CheckSizes(SetEstimateOptions options)
    {
        var lists = new[] { options.SheetSizes }.Concat(options.GroupSheetSizes?.Values ?? Enumerable.Empty<IReadOnlyList<Size>>());
        foreach (var size in lists.Where(sizes => sizes != null).SelectMany(sizes => sizes))
        {
            if (!(double.IsFinite(size.Width) && double.IsFinite(size.Length) && size.Width > 0 && size.Length > 0))
                throw new ArgumentException($"Sheet size {size.Width}x{size.Length} is not two positive dimensions.", nameof(options));
        }
    }

    // The registry's spelling of the engine, else the one last chosen on the desktop (Default,
    // with the desktop's warning, when that one is not available).
    private static string EngineFor(SetEstimateOptions options, List<string> warnings)
    {
        var requested = options.EngineName;
        if (string.IsNullOrWhiteSpace(requested))
        {
            var selection = options.EngineSelection ?? EngineSelectionSettings.Load(EngineSelectionSettings.DefaultPath);
            var name = selection.Resolve(NestingEngineRegistry.AvailableEngines.Select(e => e.Name), out var status,
                NestingEngineRegistry.ResolveName);
            if (!string.IsNullOrEmpty(status))
                warnings.Add(status);
            return name;
        }
        return NestingEngineRegistry.ResolveName(requested.Trim())
            ?? throw new ArgumentException($"Unknown engine '{requested}'. Available: "
                + string.Join(", ", NestingEngineRegistry.AvailableEngines.Select(e => e.Name)) + ".", nameof(options));
    }

    // The nest defaults and machines given, else the stored ones read without writing.
    private static (NestDefaults Defaults, IReadOnlyList<MachineConfig> Machines, Func<MachineConfig, SupportGridSettings> SupportGrid)
        SetSettings(SetEstimateOptions options, List<string> warnings)
    {
        if (options.NestDefaults != null && options.Machines != null)
            return (options.NestDefaults, options.Machines, options.SupportGrid);
        using var shared = SharedSettingsSource.FromStorageFile();
        var source = new MachineSettingsSource(shared, new MachineUserSettingsFile(UserSettingsFile.DefaultPath));
        var defaults = options.NestDefaults;
        if (defaults == null)
        {
            defaults = source.LoadSavedNestDefaults(out var status);
            if (status == NestDefaultsStatus.Invalid)
                warnings.Add("The nest defaults could not be read, so built-in defaults were used.");
        }
        return options.Machines != null
            ? (defaults, options.Machines, options.SupportGrid)
            : (defaults, source.LoadSavedMachines(), options.SupportGrid ?? source.LoadSupportGridSettings);
    }

    // A library record standing for the line, carrying what Make Nests groups by.
    private static DrawingLibraryRecord RecordFor(SetEstimateItem item)
    {
        var drawing = item.Drawing;
        var link = drawing.Library;
        return new DrawingLibraryRecord
        {
            Id = Guid.NewGuid(),
            Revision = 1,
            Name = drawing.Name ?? "",
            Customer = drawing.Customer ?? "",
            MaterialName = Text(item.MaterialName, link?.MaterialName, drawing.Material?.Name),
            MaterialGrade = Text(item.MaterialGrade, link?.MaterialGrade, drawing.Material?.Grade),
            Thickness = item.Thickness ?? (link is { Thickness: > 0 } ? link.Thickness : 0),
            Units = item.Units ?? link?.Units ?? Units.Inches,
            CutType = item.CutType ?? link?.CutType ?? CutType.Laser,
        };
    }

    // The first value that is not blank, trimmed; blank when none is.
    private static string Text(params string[] values) =>
        values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? "";

    // An exact copy, as a nest file saves it, so nothing the flow does reaches the caller's drawing.
    private static Drawing CopyDrawing(Drawing drawing, Units units)
    {
        var holder = new Nest(drawing.Name ?? "") { Units = units };
        holder.Drawings.Add(drawing);
        return NestSnapshot.Capture(holder).Restore().Drawings.Single();
    }

    private static IReadOnlyList<Size> SizesFor(SetEstimateOptions options, string key) =>
        options.GroupSheetSizes != null && options.GroupSheetSizes.TryGetValue(key, out var sizes) && sizes is { Count: > 0 }
            ? sizes
            : options.SheetSizes;

    // Explicit sizes win: one is the only sheet, several are offered together. Otherwise Make
    // Nests' stock: the machine's Plate Sizes, else the nest defaults' plate.
    private static void ApplyStock(Nest nest, MachineConfig machine, IReadOnlyList<Size> sizes)
    {
        if (sizes is not { Count: > 0 })
        {
            MachineCuttingDefaults.ApplyPlateSizesTo(nest, machine);
            return;
        }
        if (sizes.Count == 1)
        {
            nest.PlateDefaults.Size = sizes[0];
            nest.PlateOptions = new List<PlateOption>();
            return;
        }
        nest.PlateOptions = sizes.Select(s => new PlateOption { Width = s.Width, Length = s.Length }).ToList();
    }

    // "Mild Steel A36 0.25 in, laser".
    private static string Describe(SetReleaseGroup group)
    {
        if (group.IsUnassigned)
            return "No material or thickness";
        var thickness = group.Thickness.ToString("0.####", CultureInfo.InvariantCulture)
            + (group.Units == Units.Millimeters ? " mm" : " in");
        return string.Join(" ", new[] { group.MaterialName, group.MaterialGrade, thickness }.Where(s => !string.IsNullOrWhiteSpace(s)))
            + ", " + group.CutType.ToString().ToLowerInvariant();
    }
}
