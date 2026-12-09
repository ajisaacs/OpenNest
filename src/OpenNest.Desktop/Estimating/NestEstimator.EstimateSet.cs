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
    /// A dry run of Make Nests for a quote: groups the lines as Make Nests groups library drawings
    /// (<see cref="SetReleasePlan"/>), nests each group on a throwaway nest made as File &gt; New
    /// makes Make Nests' nests, with Make Nests' Auto Nest (<see cref="ReleaseRenest.RunHeadlessAsync"/>,
    /// no MaterialLedger stock) and engine, then estimates each nest with <see cref="Estimate"/>,
    /// which plans its plates on a copy. Nothing is saved, recorded or numbered, no server is
    /// written, and the input drawings are copied, never changed. Runs on the caller's thread.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// A line has no drawing, lists a drawing listed before or a cut-off, or a quantity, sheet
    /// size, engine name or time limit is not valid; the estimate's cut parameters are not in a
    /// group's units; or there are more lines than Make Nests takes.
    /// </exception>
    public static SetEstimate EstimateSet(IReadOnlyList<SetEstimateItem> items, SetEstimateOptions options = null,
        IProgress<SetEstimateProgress> progress = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        options ??= new SetEstimateOptions();
        CheckItems(items);
        CheckSizes(options);
        if (options.TimeLimit is { } limit && (limit <= TimeSpan.Zero || limit > DeadlineNestingEngine.MaxLimit))
            throw new ArgumentOutOfRangeException(nameof(options), limit,
                $"The time limit must be positive and at most {DeadlineNestingEngine.MaxLimit}.");
        var engineName = EngineFor(options.EngineName);
        token.ThrowIfCancellationRequested();

        var warnings = new List<string>();
        var (defaults, machines, supportGrid) = SetSettings(options, warnings);
        var machine = MachineSettingsSource.DefaultMachine(defaults, machines);
        var estimateOptions = (options.Estimate ?? new NestEstimateOptions()) with { Machine = machine, PlateIndices = null };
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

        // Make Nests' own grouping, over records that stand for the lines.
        var records = items.Select(RecordFor).ToList();
        var line = records.Select((record, index) => (record, index))
            .ToDictionary(x => x.record, x => x.index, ReferenceEqualityComparer.Instance);
        var plan = SetReleasePlan.Build(Array.Empty<SetReleasePlanLine>(),
            records.Select((record, index) => new SetReleaseDrawingLine(record, items[index].Quantity)).ToList(),
            includeArchived: true);
        if (estimateOptions.CutParameters is { } feeds
            && plan.Groups.FirstOrDefault(g => g.CanRelease && g.Units != feeds.Units) is { } other)
            throw new ArgumentException($"The cut parameters are in {feeds.Units}, but {Describe(other)} is in {other.Units}.",
                nameof(options));

        var lines = new SetEstimateDrawing[items.Count];
        var groups = new List<SetEstimateGroup>(plan.Groups.Count);
        for (var g = 0; g < plan.Groups.Count; g++)
        {
            token.ThrowIfCancellationRequested();
            var group = plan.Groups[g];
            var indices = group.Items.Select(item => line[item.Drawing]).ToList();
            var text = Describe(group);
            if (!group.CanRelease)
            {
                warnings.Add($"{text}: not nested, as Make Nests would refuse it: {group.Refusal}");
                var refused = indices.Select(i => lines[i] = new SetEstimateDrawing(items[i], group.Key, null)).ToList();
                groups.Add(new SetEstimateGroup(group, refused, null, null, null, null, null));
                continue;
            }

            var nest = NewNestSource.CreateDefaultNest(defaults, machines, group, supportGrid);
            nest.Name = $"Estimate {g + 1}";
            nest.Status = NestStatus.Quote;
            if (plan.Customer.Length > 0)
                nest.Customer = plan.Customer;
            var copies = new Dictionary<int, Drawing>();
            foreach (var i in indices)
            {
                var copy = CopyDrawing(items[i].Drawing, group.Units);
                copy.Quantity.Required = items[i].Quantity;
                copy.Material = new Material(Text(records[i].MaterialName, group.MaterialName),
                    Text(records[i].MaterialGrade, group.MaterialGrade), copy.Material?.Density ?? 0);
                nest.Drawings.Add(copy);
                copies.Add(i, copy);
            }
            ApplyStock(nest, machine, SizesFor(options, group.Key));

            progress?.Report(new SetEstimateProgress(g, plan.Groups.Count, group.Key, SetEstimateStage.Nesting));
            string note = null;
            string error = null;
            try
            {
                INestingEngine engine = NestingEngineRegistry.Create(engineName);
                if (options.TimeLimit is { } timeLimit)
                    engine = new DeadlineNestingEngine(engine, timeLimit);
                // No ledger: no MaterialLedger codes, and the solve completes on this thread.
                var renested = ReleaseRenest.RunHeadlessAsync(nest, null, engine, engineName,
                    Nest.DefaultMinimumRemnantDimension, token).GetAwaiter().GetResult();
                note = renested.Note;
                if (!renested.Nested)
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

            progress?.Report(new SetEstimateProgress(g, plan.Groups.Count, group.Key, SetEstimateStage.Estimating));
            var estimate = Estimate(nest, estimateOptions, token);
            warnings.AddRange(estimate.Warnings.Select(w => $"{text}: {w}"));
            var byCopy = estimate.Drawings.ToDictionary(d => d.Drawing, ReferenceEqualityComparer.Instance);
            var drawings = indices.Select(i => lines[i] = new SetEstimateDrawing(items[i], group.Key,
                byCopy.GetValueOrDefault(copies[i]))).ToList();
            groups.Add(new SetEstimateGroup(group, drawings, nest, estimate, engineName, note, error));
        }

        return new SetEstimate(groups, lines, warnings);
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

    // The registry's spelling of the engine, else the one last chosen on the desktop.
    private static string EngineFor(string requested)
    {
        if (string.IsNullOrWhiteSpace(requested))
            return EngineSelectionSettings.Load(EngineSelectionSettings.DefaultPath)
                .Resolve(NestingEngineRegistry.AvailableEngines.Select(e => e.Name), out _, NestingEngineRegistry.ResolveName);
        return NestingEngineRegistry.ResolveName(requested.Trim())
            ?? throw new ArgumentException($"Unknown engine '{requested}'. Available: "
                + string.Join(", ", NestingEngineRegistry.AvailableEngines.Select(e => e.Name)) + ".", nameof(requested));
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
