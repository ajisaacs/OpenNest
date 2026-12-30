using System.Collections.Immutable;
using System.Globalization;
using OpenNest.Converters;
using OpenNest.Labels;

namespace OpenNest.Reporting;

/// <summary>How a drawing's parts are labeled; see docs/part-labels.md.</summary>
public enum PartLabelChoice
{
    /// <summary>A label on each part when one fits on its flat material, else one box label.</summary>
    Auto,

    /// <summary>A label on each part, whether it fits or not.</summary>
    PerPart,

    /// <summary>One label for the box (tote) the parts go in.</summary>
    Box,

    /// <summary>No labels in this print, such as parts labeled already; the desktops do not remember it.</summary>
    SkipOnce,

    /// <summary>No labels in any print, such as test cuts that go to scrap; remembered.</summary>
    Never,
}

/// <summary>What a printed label is for.</summary>
public enum PartLabelKind
{
    /// <summary>Stuck on one part.</summary>
    Part,

    /// <summary>Stuck on the box its drawing's parts go in.</summary>
    Box,

    /// <summary>The drawing gets no labels; never the kind of a printed label.</summary>
    None,
}

/// <summary>What to print on a label sheet; see docs/part-labels.md.</summary>
public sealed record PartLabelOptions
{
    public LabelSheetLayout Layout { get; init; } = LabelSheetLayout.Avery5160;

    /// <summary>Plate numbers (1-based, as the report numbers them) to print; null or empty prints every plate.</summary>
    public IReadOnlyCollection<int>? Plates { get; init; }

    /// <summary>Print the drawing name as a Code 128 barcode. Off by default: nothing scans it yet.</summary>
    public bool Barcode { get; init; }

    /// <summary>
    /// The first label to use on the first sheet, row and column counted from 1, so a partly used
    /// sheet gets used up. Later sheets start at their first label.
    /// </summary>
    public int StartRow { get; init; } = 1;

    public int StartColumn { get; init; } = 1;

    /// <summary>Labels per part, and per box label; each label's copies print together.</summary>
    public int CopiesPerPart { get; init; } = 1;

    /// <summary>
    /// Each drawing's choice by name (case ignored); a drawing not named is
    /// <see cref="PartLabelChoice.Auto"/>.
    /// </summary>
    public IReadOnlyDictionary<string, PartLabelChoice>? Choices { get; init; }

    /// <summary>
    /// Box labels per plate, each printed just before that plate's part labels with that plate's
    /// count; otherwise one per drawing, all printed first, with the count over the printed plates.
    /// </summary>
    public bool BoxLabelsPerPlate { get; init; }

    /// <summary>Whether a label fits each drawing; shared by a dialog so each drawing is checked once per layout.</summary>
    public PartLabelFit? Fit { get; init; }

    /// <summary>
    /// The most a box label's parts may weigh, in pounds: a box-labeled drawing's quantity is split
    /// over as many box labels as that takes (<see cref="BoxLabelSplit"/>). Zero, the default,
    /// does not split.
    /// </summary>
    public double MaxBoxWeight { get; init; }

    /// <summary>
    /// The machine catalog's density (lb/in^3) for the nest material, used when the material has
    /// none of its own, as the nest report weighs parts; zero when unknown.
    /// </summary>
    public double CatalogDensity { get; init; }

    /// <summary>
    /// How far to move everything printed to the right, in inches (negative moves it left), to
    /// correct a printer's offset; see <see cref="MaximumOffset"/>.
    /// </summary>
    public double OffsetX { get; init; }

    /// <summary>How far to move everything printed down, in inches (negative moves it up).</summary>
    public double OffsetY { get; init; }

    /// <summary>The largest print offset either way, in inches.</summary>
    public const double MaximumOffset = 0.5;

    /// <summary>The choice for <paramref name="name"/>: its own, else Auto.</summary>
    public PartLabelChoice ChoiceFor(string? name)
    {
        if (Choices == null || name == null)
            return PartLabelChoice.Auto;
        foreach (var (key, choice) in Choices)
        {
            if (string.Equals(key?.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase))
                return choice;
        }
        return PartLabelChoice.Auto;
    }
}

/// <summary>
/// One printed label. A part label is a part as it comes off one sheet: <paramref name="Index"/>
/// of <paramref name="Total"/> counts this drawing's part-labeled parts across every plate and
/// plate copy of the nest, in unload order. A box label has an <paramref name="Index"/> of 0 and
/// its quantity in <paramref name="Total"/>.
/// A box label split by weight (<see cref="PartLabelOptions.MaxBoxWeight"/>) is one of
/// <see cref="BoxCount"/>, with that label's quantity in <paramref name="Total"/>.
/// </summary>
/// <param name="PlateNumber">The report's plate number; 0 for a box label for the whole nest.</param>
/// <param name="SheetCopy">Which copy of the plate (1 to <paramref name="SheetCopies"/>) this part comes off.</param>
/// <param name="PartIndex">The part's index in its <see cref="ReportPlate.Parts"/>, for the thumbnail; -1 for a box label.</param>
public sealed record PartLabel(string PartName, string Customer, int PlateNumber, int SheetCopy, int SheetCopies,
    int PartIndex, long Index, long Total, bool Formed)
{
    public PartLabelKind Kind { get; init; } = PartLabelKind.Part;

    /// <summary>The drawing's report ID, for a box label's part picture.</summary>
    public string DrawingId { get; init; } = "";

    /// <summary>The barcode's symbols (start to stop), or empty when the label has none.</summary>
    public ImmutableArray<int> Barcode { get; init; } = [];

    /// <summary>Which of its drawing's box labels this is (from 1); 0 on a part label.</summary>
    public int BoxIndex { get; init; }

    /// <summary>How many box labels its drawing's quantity was split over; 0 on a part label.</summary>
    public int BoxCount { get; init; }

    /// <summary>A weight limit was set but the part's weight is unknown, so the quantity was not split.</summary>
    public bool NoWeight { get; init; }

    /// <summary>One part weighs more than the limit, so each box label has one part.</summary>
    public bool OverLimit { get; init; }

    /// <summary>
    /// This label's thickness and material line, for labels whose drawings differ in material
    /// (library labels); null uses the snapshot's <see cref="PartLabelSnapshot.Material"/>.
    /// </summary>
    public string? Material { get; init; }

    /// <summary>"TREAD UP" or "TREAD DOWN" for a tread plate part whose side is set; otherwise empty.</summary>
    public string Tread { get; init; } = "";
}

/// <summary>
/// How a box-labeled drawing's quantity is split so each label's parts weigh at most
/// <paramref name="Limit"/> pounds: full labels, the last taking the remainder. With no limit
/// (zero) or no weight it is not split; a part heavier than the limit goes one per label.
/// </summary>
/// <param name="PartWeight">One part's net weight in pounds; null when unknown.</param>
public sealed record BoxLabelSplit(double? PartWeight, double Limit)
{
    private const double Slack = 1e-9;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private bool Limited => double.IsFinite(Limit) && Limit > 0;

    /// <summary>Parts on each full label; zero when not split.</summary>
    public long PerLabel => Limited && PartWeight is { } weight && double.IsFinite(weight) && weight > 0
        ? System.Math.Max(1, (long)System.Math.Min(System.Math.Floor(Limit / weight + Slack), long.MaxValue / 2))
        : 0;

    /// <summary>A limit is set but the weight is unknown (no density or thickness): not split.</summary>
    public bool NoWeight => Limited && PerLabel == 0;

    /// <summary>One part weighs more than the limit: one part per label.</summary>
    public bool OverLimit => Limited && PartWeight > Limit + Slack;

    /// <summary>Each label's quantity for <paramref name="quantity"/> parts.</summary>
    public IReadOnlyList<long> Split(long quantity)
    {
        if (quantity <= 0)
            return [];
        var per = PerLabel;
        if (per <= 0 || per >= quantity)
            return [quantity];
        var result = new List<long>();
        for (var left = quantity; left > 0; left -= per)
            result.Add(System.Math.Min(left, per));
        return result;
    }

    /// <summary>
    /// What the dialogs show for <paramref name="quantity"/> parts: "3 (40 each)", "1",
    /// "1 (no weight: not split)" or "15 (1 each: a part weighs over 40 lb)".
    /// </summary>
    public string Describe(long quantity)
    {
        var count = Split(quantity).Count.ToString(Invariant);
        if (NoWeight)
            return $"{count} (no weight: not split)";
        if (OverLimit)
            return $"{count} (1 each: a part weighs over {Limit.ToString("0.##", Invariant)} lb)";
        return Split(quantity).Count > 1 ? $"{count} ({PerLabel.ToString(Invariant)} each)" : count;
    }
}

/// <summary>A box-labeled drawing, its nest-wide quantity and how its box labels split.</summary>
public sealed record PartBoxSplit(Drawing Drawing, long Quantity, BoxLabelSplit Split)
{
    /// <summary>The box labels its nest-wide quantity takes.</summary>
    public int LabelCount => Split.Split(Quantity).Count;

    /// <summary>What the dialogs show; see <see cref="BoxLabelSplit.Describe"/>.</summary>
    public string Text => Split.Describe(Quantity);
}

/// <summary>A detached set of labels in print order, with the plates and drawings their pictures draw.</summary>
/// <param name="StartPosition">The first sheet's first used label, counted from 0, left to right then down.</param>
public sealed record PartLabelSnapshot(string NestName, string JobNumber, string Material, DateTimeOffset GeneratedAt,
    LabelSheetLayout Layout, int StartPosition, ImmutableArray<PartLabel> Labels, ImmutableArray<ReportPlate> Plates)
{
    /// <summary>True when barcodes were asked for.</summary>
    public bool BarcodeRequested { get; init; }

    /// <summary>Why a label that should carry a barcode does not, one line per drawing name.</summary>
    public ImmutableArray<string> BarcodeProblems { get; init; } = [];

    /// <summary>How far everything is printed right of its place, in inches (<see cref="PartLabelOptions.OffsetX"/>).</summary>
    public double OffsetX { get; init; }

    /// <summary>How far everything is printed below its place, in inches (<see cref="PartLabelOptions.OffsetY"/>).</summary>
    public double OffsetY { get; init; }

    /// <summary>The nest's drawings as the report captured them, for box labels' part pictures.</summary>
    public ImmutableArray<ReportDrawing> Drawings { get; init; } = [];

    /// <summary>Sheets the labels use, the partly used first sheet included.</summary>
    public int SheetCount => Labels.IsDefaultOrEmpty
        ? 0
        : (StartPosition + Labels.Length + Layout.LabelsPerSheet - 1) / Layout.LabelsPerSheet;

    public int PartLabelCount => Labels.Count(label => label.Kind == PartLabelKind.Part);

    public int BoxLabelCount => Labels.Count(label => label.Kind == PartLabelKind.Box);

    /// <summary>Box labels left unsplit because their parts' weight is unknown.</summary>
    public int NoWeightBoxLabelCount => Labels.Count(label => label.Kind == PartLabelKind.Box && label.NoWeight);

    /// <summary>The plate a part label's thumbnail draws.</summary>
    public ReportPlate PlateOf(PartLabel label) => Plates.First(plate => plate.Number == label.PlateNumber);

    /// <summary>The drawing a box label's picture draws, or null.</summary>
    public ReportDrawing? DrawingOf(PartLabel label) =>
        Drawings.FirstOrDefault(drawing => drawing.Id == label.DrawingId);
}

/// <summary>How many part and box labels options print.</summary>
public readonly record struct PartLabelCount(int Parts, int Boxes)
{
    public int Total => Parts + Boxes;
}

/// <summary>
/// Whether a stick-on label fits on a drawing's flat material: <see cref="LabelBoxFinder"/> must
/// find a clear spot the label's size (1" x 2-5/8", or 2" x 4"), with the etched label box's
/// clearances and material rules. The finder is deterministic, so each drawing is checked once
/// per layout and kept, by reference.
/// </summary>
public sealed class PartLabelFit
{
    private const double MillimetersPerInch = 25.4;
    private readonly Dictionary<(Drawing, string, Units), bool> fits = new();

    /// <summary>
    /// True when a label of <paramref name="layout"/>'s size fits on <paramref name="drawing"/>,
    /// whose geometry is in <paramref name="units"/> (the nest's).
    /// </summary>
    public bool Fits(Drawing drawing, LabelSheetLayout layout, Units units)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(layout);
        units = units == Units.Millimeters ? Units.Millimeters : Units.Inches;
        var key = (drawing, layout.Id, units);
        lock (fits)
        {
            if (fits.TryGetValue(key, out var known))
                return known;
        }
        var result = Check(drawing, layout, units);
        lock (fits)
            fits[key] = result;
        return result;
    }

    private static bool Check(Drawing drawing, LabelSheetLayout layout, Units units)
    {
        if (drawing.Program == null)
            return false;
        var scale = units == Units.Millimeters ? MillimetersPerInch : 1;
        var etched = LabelBoxOptions.Default(units);
        var options = new LabelBoxOptions
        {
            Width = layout.LabelWidth * scale,
            Height = layout.LabelHeight * scale,
            Clearance = etched.Clearance,
            BendClearance = etched.BendClearance,
        };
        var entities = ConvertProgram.ToGeometry(drawing.Program);
        return LabelBoxFinder.Find(entities, drawing.Bends, options) != null;
    }
}

/// <summary>
/// Builds part labels from a nest: one plate at a time, each plate's parts in its part order
/// (the cut order once Plan Cutting has run, so labels peel off in unload order), each plate copy
/// repeating them. Drawings with no room for a label get box labels instead (see
/// <see cref="PartLabelChoice"/>). Cut-offs get no label. Reads the nest only.
/// </summary>
public static class PartLabelBuilder
{
    /// <summary>Thinnest bar a laser printer and a handheld scanner both handle reliably, in inches.</summary>
    internal const double MinimumModule = 0.0075;

    /// <summary>
    /// Captures synchronously while the caller keeps the nest stable. <paramref name="thicknessName"/>
    /// is the machine's name for the thickness ("16 ga"), as the nest report gets it; empty when none.
    /// </summary>
    public static PartLabelSnapshot Capture(Nest nest, DateTimeOffset generatedAt, PartLabelOptions? options = null,
        string thicknessName = "")
    {
        ArgumentNullException.ThrowIfNull(nest);
        options ??= new PartLabelOptions();
        var layout = Validate(options);

        // The report's capture validates the plates and keeps their geometry for the pictures.
        var report = NestReportBuilder.Capture(nest, generatedAt, drawingMarksOnly: true);
        var chosen = options.Plates is { Count: > 0 } plates ? plates.ToHashSet() : null;
        foreach (var number in chosen ?? [])
        {
            if (report.Plates.All(plate => plate.Number != number))
                throw new ArgumentException($"The nest has no plate {number} with parts.", nameof(options));
        }

        // Each drawing's report ID, from the placement beside each part.
        var ids = new Dictionary<Drawing, string>(ReferenceEqualityComparer.Instance);
        foreach (var reported in report.Plates)
        {
            var parts = Parts(nest.Plates[reported.Number - 1]);
            for (var index = 0; index < parts.Count; index++)
                ids.TryAdd(parts[index].BaseDrawing, reported.Parts[index].ReportId);
        }

        var labels = ImmutableArray.CreateBuilder<PartLabel>();
        var barcodes = new Dictionary<string, ImmutableArray<int>>(StringComparer.Ordinal);
        var problems = new List<string>();
        foreach (var entry in Plan(nest, report.Plates.Select(plate => plate.Number).ToList(), options))
        {
            var drawing = entry.Drawing;
            var name = drawing.Name ?? "";
            var customer = string.IsNullOrWhiteSpace(drawing.Customer) ? nest.Customer : drawing.Customer;
            var label = new PartLabel(name, customer?.Trim() ?? "", entry.Plate, entry.Copy, entry.Copies,
                entry.PartIndex, entry.Index, entry.Total, drawing.IsFormed)
            {
                Kind = entry.Kind,
                DrawingId = ids.GetValueOrDefault(drawing, ""),
                Barcode = options.Barcode ? Barcode(name, layout, barcodes, problems) : [],
                BoxIndex = entry.BoxIndex,
                BoxCount = entry.BoxCount,
                NoWeight = entry.Split?.NoWeight ?? false,
                OverLimit = entry.Split?.OverLimit ?? false,
                Tread = Tread(TreadPlate.IsTreadPlate(nest, drawing), drawing),
            };
            for (var labelCopy = 0; labelCopy < options.CopiesPerPart; labelCopy++)
                labels.Add(label);
        }

        return new PartLabelSnapshot(nest.Name ?? "", nest.JobNumber?.Trim() ?? "", MaterialText(nest, thicknessName),
            generatedAt, layout, (options.StartRow - 1) * layout.Columns + options.StartColumn - 1,
            labels.ToImmutable(), report.Plates)
        {
            BarcodeRequested = options.Barcode,
            BarcodeProblems = [.. problems],
            Drawings = report.Drawings,
            OffsetX = options.OffsetX,
            OffsetY = options.OffsetY,
        };
    }

    /// <summary>How many part and box labels the options print, without building them; for the dialog's count.</summary>
    public static PartLabelCount Count(Nest nest, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        var plates = Enumerable.Range(1, ReportedPlateCount(nest)).ToList();
        var parts = 0;
        var boxes = 0;
        foreach (var entry in Plan(nest, plates, options))
        {
            if (entry.Kind == PartLabelKind.Box)
                boxes++;
            else
                parts++;
        }
        var copies = System.Math.Max(options.CopiesPerPart, 1);
        return new PartLabelCount(checked(parts * copies), checked(boxes * copies));
    }

    /// <summary>
    /// How each part drawing of the nest is labeled with these options: its choice, or for Auto
    /// whether a label of the layout fits on it. Cut-offs are left out; nest order.
    /// </summary>
    public static IReadOnlyList<(Drawing Drawing, PartLabelChoice Choice, PartLabelKind Kind)> Decisions(Nest nest,
        PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        var fit = options.Fit ?? new PartLabelFit();
        var result = new List<(Drawing, PartLabelChoice, PartLabelKind)>();
        var seen = new HashSet<Drawing>(ReferenceEqualityComparer.Instance);
        foreach (var drawing in nest.Drawings.Concat(nest.Plates.Where(plate => plate != null).SelectMany(Parts)
            .Select(part => part.BaseDrawing)))
        {
            if (drawing == null || drawing.IsCutOff || !seen.Add(drawing))
                continue;
            var choice = options.ChoiceFor(drawing.Name);
            result.Add((drawing, choice, KindOf(drawing, choice, options.Layout, nest.Units, fit)));
        }
        return result;
    }

    /// <summary>
    /// The drawings with parts on the printed plates that get no labels because their choice is
    /// <see cref="PartLabelChoice.SkipOnce"/> or <see cref="PartLabelChoice.Never"/>. Nest order.
    /// </summary>
    public static IReadOnlyList<Drawing> Skipped(Nest nest, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        var chosen = options.Plates is { Count: > 0 } plates ? plates.ToHashSet() : null;
        var printed = nest.Plates
            .Where((plate, index) => plate != null && (chosen == null || chosen.Contains(index + 1)))
            .SelectMany(Parts)
            .Select(part => part.BaseDrawing)
            .ToHashSet(ReferenceEqualityComparer.Instance);
        return Decisions(nest, options)
            .Where(item => item.Kind == PartLabelKind.None && printed.Contains(item.Drawing))
            .Select(item => item.Drawing)
            .ToList();
    }

    /// <summary>
    /// Each box-labeled part drawing of the nest with its nest-wide quantity (every plate and
    /// plate copy) and how its box labels split by weight with these options: for the dialogs.
    /// Nest order.
    /// </summary>
    public static IReadOnlyList<PartBoxSplit> BoxSplits(Nest nest, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        var quantities = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
        foreach (var plate in nest.Plates.Where(plate => plate != null))
        {
            foreach (var part in Parts(plate))
                quantities[part.BaseDrawing] = checked(quantities.GetValueOrDefault(part.BaseDrawing) + plate.Quantity);
        }
        return Decisions(nest, options)
            .Where(item => item.Kind == PartLabelKind.Box && quantities.ContainsKey(item.Drawing))
            .Select(item => new PartBoxSplit(item.Drawing, quantities[item.Drawing], SplitFor(item.Drawing, nest, options)))
            .ToList();
    }

    /// <summary>How <paramref name="drawing"/>'s box labels split: its net weight in pounds, as the nest report weighs it.</summary>
    public static BoxLabelSplit SplitFor(Drawing drawing, Nest nest, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        var weight = NestReportBuilder.PartWeight(drawing, nest, options.CatalogDensity);
        double? pounds = weight is { } value && double.IsFinite(value) && value > 0
            ? nest.Units == Units.Millimeters ? value / WeightUnitHelper.KilogramsPerPound : value
            : null;
        return new BoxLabelSplit(pounds, options.MaxBoxWeight);
    }

    internal static LabelSheetLayout Validate(PartLabelOptions options)
    {
        var layout = options.Layout ?? throw new ArgumentException("A label layout is required.", nameof(options));
        if (options.StartRow < 1 || options.StartRow > layout.Rows)
            throw new ArgumentOutOfRangeException(nameof(options), $"The start row must be 1 to {layout.Rows}.");
        if (options.StartColumn < 1 || options.StartColumn > layout.Columns)
            throw new ArgumentOutOfRangeException(nameof(options), $"The start column must be 1 to {layout.Columns}.");
        if (options.CopiesPerPart < 1)
            throw new ArgumentOutOfRangeException(nameof(options), "Each part needs at least one label.");
        if (!IsOffset(options.OffsetX) || !IsOffset(options.OffsetY))
            throw new ArgumentOutOfRangeException(nameof(options),
                $"The print offset must be {PartLabelOptions.MaximumOffset} in or less either way.");
        return layout;
    }

    /// <summary>True for a print offset the options take: finite and at most <see cref="PartLabelOptions.MaximumOffset"/> either way.</summary>
    public static bool IsOffset(double inches) =>
        double.IsFinite(inches) && System.Math.Abs(inches) <= PartLabelOptions.MaximumOffset;

    internal static PartLabelKind KindOf(Drawing drawing, PartLabelChoice choice, LabelSheetLayout layout, Units units,
        PartLabelFit fit) =>
        choice switch
        {
            PartLabelChoice.Box => PartLabelKind.Box,
            PartLabelChoice.PerPart => PartLabelKind.Part,
            PartLabelChoice.SkipOnce or PartLabelChoice.Never => PartLabelKind.None,
            _ => fit.Fits(drawing, layout, units) ? PartLabelKind.Part : PartLabelKind.Box,
        };

    private sealed record Entry(PartLabelKind Kind, Drawing Drawing, int Plate, int Copy, int Copies, int PartIndex,
        long Index, long Total)
    {
        public BoxLabelSplit? Split { get; init; }

        public int BoxIndex { get; init; }

        public int BoxCount { get; init; }
    }

    /// <summary>A box label entry as one entry per label its weight split takes, the last taking the remainder.</summary>
    private static IEnumerable<Entry> SplitBox(Entry box, long quantity, BoxLabelSplit split)
    {
        var counts = split.Split(quantity);
        for (var index = 0; index < counts.Count; index++)
            yield return box with { Total = counts[index], Split = split, BoxIndex = index + 1, BoxCount = counts.Count };
    }

    /// <summary>
    /// The labels in print order over the reported plates (<paramref name="plateNumbers"/>):
    /// box labels first (or, per plate, before each plate's part labels), then each printed
    /// plate's part labels copy by copy.
    /// </summary>
    private static List<Entry> Plan(Nest nest, IReadOnlyList<int> plateNumbers, PartLabelOptions options)
    {
        var layout = Validate(options);
        var fit = options.Fit ?? new PartLabelFit();
        var chosen = options.Plates is { Count: > 0 } plates ? plates.ToHashSet() : null;
        var kinds = new Dictionary<Drawing, PartLabelKind>(ReferenceEqualityComparer.Instance);
        PartLabelKind Kind(Drawing drawing)
        {
            if (!kinds.TryGetValue(drawing, out var kind))
                kinds[drawing] = kind = KindOf(drawing, options.ChoiceFor(drawing.Name), layout, nest.Units, fit);
            return kind;
        }
        var splits = new Dictionary<Drawing, BoxLabelSplit>(ReferenceEqualityComparer.Instance);
        BoxLabelSplit Split(Drawing drawing)
        {
            if (!splits.TryGetValue(drawing, out var split))
                splits[drawing] = split = SplitFor(drawing, nest, options);
            return split;
        }

        // Each part-labeled drawing's parts across the whole nest, plate copies included, so "n of N"
        // reads the same whichever plates are printed.
        var totals = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
        foreach (var number in plateNumbers)
        {
            var plate = nest.Plates[number - 1];
            foreach (var part in Parts(plate))
            {
                totals.TryGetValue(part.BaseDrawing, out var total);
                totals[part.BaseDrawing] = checked(total + plate.Quantity);
            }
        }

        var boxes = new List<Entry>();
        var nestBoxes = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
        var labels = new List<Entry>();
        var counters = new Dictionary<Drawing, long>(ReferenceEqualityComparer.Instance);
        foreach (var number in plateNumbers)
        {
            var plate = nest.Plates[number - 1];
            var printed = chosen == null || chosen.Contains(number);
            var parts = Parts(plate);
            if (printed)
            {
                // Box-labeled drawings on this plate in order of first appearance, with this plate's count.
                var onPlate = new List<(Drawing Drawing, long Count)>();
                foreach (var drawing in parts.Select(part => part.BaseDrawing).Where(drawing => Kind(drawing) == PartLabelKind.Box))
                {
                    var at = onPlate.FindIndex(item => ReferenceEquals(item.Drawing, drawing));
                    if (at < 0)
                        onPlate.Add((drawing, plate.Quantity));
                    else
                        onPlate[at] = (drawing, checked(onPlate[at].Count + plate.Quantity));
                }
                foreach (var (drawing, count) in onPlate)
                {
                    if (options.BoxLabelsPerPlate)
                    {
                        labels.AddRange(SplitBox(new Entry(PartLabelKind.Box, drawing, number, 1, plate.Quantity, -1, 0, count),
                            count, Split(drawing)));
                    }
                    else if (nestBoxes.TryGetValue(drawing, out var sum))
                    {
                        nestBoxes[drawing] = checked(sum + count);
                    }
                    else
                    {
                        nestBoxes[drawing] = count;
                        boxes.Add(new Entry(PartLabelKind.Box, drawing, 0, 1, 1, -1, 0, 0));
                    }
                }
            }
            for (var copy = 1; copy <= plate.Quantity; copy++)
            {
                for (var index = 0; index < parts.Count; index++)
                {
                    var drawing = parts[index].BaseDrawing;
                    if (Kind(drawing) != PartLabelKind.Part)
                        continue;
                    counters.TryGetValue(drawing, out var count);
                    counters[drawing] = ++count;
                    if (printed)
                        labels.Add(new Entry(PartLabelKind.Part, drawing, number, copy, plate.Quantity, index, count, totals[drawing]));
                }
            }
        }
        return [.. boxes.SelectMany(box => SplitBox(box, nestBoxes[box.Drawing], Split(box.Drawing))), .. labels];
    }

    /// <summary>A plate's parts that get labels: every part but cut-offs and display-only parts, in the plate's order.</summary>
    private static List<Part> Parts(Plate plate) =>
        plate.Parts.Where(part => part?.IsProduced == true).ToList();

    /// <summary>Plates the report numbers: every plate but trailing empty stock.</summary>
    private static int ReportedPlateCount(Nest nest)
    {
        var count = nest.Plates.Count;
        while (count > 0 && (nest.Plates[count - 1] == null || nest.Plates[count - 1].Parts.Count == 0))
            count--;
        return count;
    }

    /// <summary>The label's tread side; a side not set says nothing to someone holding the part.</summary>
    internal static string Tread(bool isTreadPlate, Drawing drawing) =>
        isTreadPlate && drawing.TreadSide != TreadSide.NotSet
            ? TreadPlate.Label(drawing.TreadSide)
            : "";

    /// <summary>"16 ga (0.0598") Steel A36": the thickness, then the material.</summary>
    internal static string MaterialText(Nest nest, string thicknessName) =>
        MaterialText(nest.Thickness, nest.Units, thicknessName, nest.Material?.Name, nest.Material?.Grade);

    /// <summary>"16 ga (0.0598") Steel A36", or "0.25" Steel A36" with no thickness name.</summary>
    public static string MaterialText(double thickness, Units units, string? thicknessName, string? material,
        string? grade)
    {
        var parts = new List<string>();
        if (thickness > 0 && double.IsFinite(thickness))
        {
            var suffix = units == Units.Millimeters ? " mm" : "\"";
            var value = thickness.ToString("0.####", CultureInfo.InvariantCulture) + suffix;
            parts.Add(string.IsNullOrWhiteSpace(thicknessName) ? value : $"{thicknessName.Trim()} ({value})");
        }
        if (!string.IsNullOrWhiteSpace(material))
            parts.Add(material.Trim());
        if (!string.IsNullOrWhiteSpace(grade))
            parts.Add(grade.Trim());
        return string.Join(" ", parts);
    }

    internal static ImmutableArray<int> Barcode(string name, LabelSheetLayout layout,
        Dictionary<string, ImmutableArray<int>> cache, List<string> problems)
    {
        if (cache.TryGetValue(name, out var cached))
            return cached;
        ImmutableArray<int> symbols = [];
        if (!Code128.CanEncode(name))
        {
            problems.Add($"'{name}': only printable ASCII can be a barcode.");
        }
        else
        {
            symbols = Code128.Encode(name);
            var modules = Code128.Modules(symbols) + 2 * Code128.QuietZone;
            if (modules * MinimumModule > PartLabelWriter.BarcodeWidth(layout))
            {
                problems.Add($"'{name}': too long for a readable barcode on this label.");
                symbols = [];
            }
        }
        cache[name] = symbols;
        return symbols;
    }
}
