using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenNest.Data;
using OpenNest.Reporting;

namespace OpenNest.Desktop;

/// <summary>
/// File &gt; Part Labels for both desktop apps: the labels' file name, capturing and writing the
/// label PDF and its alignment test page, and the dialog's label count. Viewed labels use the
/// report viewer's temporary folders (<see cref="NestReportExport.CreateViewPath"/>); see
/// docs/part-labels.md.
/// </summary>
public static class PartLabelExport
{
    /// <summary>
    /// "&lt;nest name&gt;.labels.pdf". Throws <see cref="InvalidOperationException"/> when there is
    /// no nest or its name cannot be a file name, as <see cref="NestReportExport.ReportFileName"/>.
    /// </summary>
    public static string LabelFileName(Nest nest)
    {
        var report = NestReportExport.ReportFileName(nest);
        return report[..^".report.pdf".Length] + ".labels.pdf";
    }

    /// <summary>"label-alignment-5160.pdf".</summary>
    public static string AlignmentFileName(LabelSheetLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        return $"label-alignment-{layout.Id}.pdf";
    }

    /// <summary>
    /// The labels of <paramref name="nest"/>, captured synchronously while the caller keeps the
    /// nest stable, with the thickness named as the nest report names it from
    /// <paramref name="machine"/> (the nest's machine, may be null). Reads the nest only.
    /// </summary>
    public static PartLabelSnapshot Capture(Nest nest, DateTimeOffset generatedAt, MachineConfig machine,
        PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(options);
        if (!(options.CatalogDensity > 0))
            options = options with { CatalogDensity = CatalogDensity(nest, machine, null) };
        return PartLabelBuilder.Capture(nest, generatedAt, options, NestReportExport.ThicknessName(machine, nest));
    }

    /// <summary>
    /// The density (lb/in^3) the nest report weighs the nest material with when it has none of its
    /// own: <paramref name="machine"/>'s (the nest's) material defaults, then <paramref name="materials"/>
    /// (every machine's); zero when none has one. Box labels are split by the weight it gives.
    /// </summary>
    public static double CatalogDensity(Nest nest, MachineConfig machine, IEnumerable<MaterialConfig> materials)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return MaterialDensityLookup.Resolve(nest.Material?.Name, nest.Material?.Grade, machine, materials);
    }

    /// <summary>As <see cref="Capture(Nest, DateTimeOffset, MachineConfig, PartLabelOptions)"/>, finding the nest's machine by id.</summary>
    public static PartLabelSnapshot Capture(Nest nest, DateTimeOffset generatedAt, IEnumerable<MachineConfig> machines,
        PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(machines);
        ArgumentNullException.ThrowIfNull(options);
        var known = machines.Where(m => m != null).ToList();
        var machine = nest.Machine == null ? null : known.FirstOrDefault(m => m.Id == nest.Machine.Id);
        if (!(options.CatalogDensity > 0))
            options = options with
            {
                CatalogDensity = CatalogDensity(nest, machine, known.SelectMany(m => m.Materials ?? new List<MaterialConfig>())),
            };
        return Capture(nest, generatedAt, machine, options);
    }

    /// <summary>Writes captured labels; an existing destination is replaced only once the new file is complete.</summary>
    public static void Write(PartLabelSnapshot snapshot, string destination) =>
        PartLabelWriter.Write(snapshot, destination);

    /// <summary>Writes the layout's alignment test page, moved by the print offset (inches right and down) as labels are.</summary>
    public static void WriteAlignmentPage(LabelSheetLayout layout, string destination, double offsetX = 0, double offsetY = 0) =>
        PartLabelWriter.WriteAlignmentPage(layout, destination, DateTimeOffset.Now, offsetX, offsetY);

    /// <summary>
    /// What the dialog says the options print: "47 labels on 2 sheets", or with box labels
    /// "112 part labels + 6 box labels on 4 sheets", counting the partly used first sheet and
    /// every box label a weight split adds. With <paramref name="unweighed"/> (box labels whose
    /// parts have no weight, so a weight limit could not split them) it says so, and with
    /// <paramref name="skipped"/> drawings set to Skip once or Never it counts them, so a
    /// remembered Never does not go unnoticed.
    /// </summary>
    public static string Summary(PartLabelCount count, LabelSheetLayout layout, int startRow, int startColumn,
        bool unweighed = false, int skipped = 0)
    {
        ArgumentNullException.ThrowIfNull(layout);
        var labels = count.Total;
        var skips = skipped > 0 ? $", {Plural(skipped, "drawing")} skipped" : "";
        if (labels <= 0)
            return $"No parts to label{skips}.";
        var start = (System.Math.Clamp(startRow, 1, layout.Rows) - 1) * layout.Columns
            + System.Math.Clamp(startColumn, 1, layout.Columns) - 1;
        var sheets = (start + labels + layout.LabelsPerSheet - 1) / layout.LabelsPerSheet;
        var what = count.Boxes <= 0 ? Plural(labels, "label")
            : count.Parts <= 0 ? Plural(count.Boxes, "box label")
            : $"{Plural(count.Parts, "part label")} + {Plural(count.Boxes, "box label")}";
        var summary = $"{what} on {Plural(sheets, "sheet")}{skips}";
        return unweighed && count.Boxes > 0 ? summary + NoWeightNote : summary;
    }

    /// <summary>What a label choice reads as in the dialogs.</summary>
    public static string ChoiceText(PartLabelChoice choice) => choice switch
    {
        PartLabelChoice.PerPart => "Per part",
        PartLabelChoice.Box => "Box",
        PartLabelChoice.SkipOnce => "Skip once",
        PartLabelChoice.Never => "Never",
        _ => "Auto",
    };

    /// <summary>
    /// What the dialogs' Prints column says a drawing gets: "Part labels", "Box label" (with
    /// "(auto)" when Auto decided) or "No labels".
    /// </summary>
    public static string PrintsText(PartLabelChoice choice, PartLabelKind kind)
    {
        var text = kind switch
        {
            PartLabelKind.Box => "Box label",
            PartLabelKind.None => "No labels",
            _ => "Part labels",
        };
        return choice == PartLabelChoice.Auto ? text + " (auto)" : text;
    }

    /// <summary>What Auto decided, as the dialogs show it: "Auto (per part)" or "Auto (box)".</summary>
    public static string DecisionText(PartLabelChoice choice, PartLabelKind kind) => choice == PartLabelChoice.Auto
        ? kind == PartLabelKind.Box ? "Auto (box)" : "Auto (per part)"
        : ChoiceText(choice);

    /// <summary>Added to the summary when a weight limit could not split some box labels.</summary>
    public const string NoWeightNote = " (no material density: box labels not split by weight)";

    /// <summary>The weight limit as the dialogs show it: "40", "12.5".</summary>
    public static string WeightText(double pounds) => pounds.ToString("0.##", CultureInfo.InvariantCulture);

    private static string Plural(int count, string noun) =>
        count.ToString(CultureInfo.InvariantCulture) + " " + noun + (count == 1 ? "" : "s");
}

/// <summary>
/// The Part Labels choices each desktop remembers in its user settings: the layout, the barcode,
/// the start position, whether box labels go per plate, and each drawing's Per part, Box or
/// Never choice by drawing name (Auto and Skip once are not stored). A missing or unreadable value is its default.
/// </summary>
public sealed record PartLabelSettings
{
    public const string LayoutName = "PartLabelLayout";
    public const string BarcodeName = "PartLabelBarcode";
    public const string StartRowName = "PartLabelStartRow";
    public const string StartColumnName = "PartLabelStartColumn";
    public const string BoxesPerPlateName = "PartLabelBoxesPerPlate";
    public const string ChoicesName = "PartLabelChoices";
    public const string MaxBoxWeightName = "PartLabelMaxBoxWeight";
    public const string OffsetXName = "PartLabelOffsetX";
    public const string OffsetYName = "PartLabelOffsetY";

    /// <summary>The default most a box label's parts weigh, in pounds.</summary>
    public const double DefaultMaxBoxWeight = 40;

    /// <summary>The largest limit the dialogs take, in pounds.</summary>
    public const double MaximumBoxWeight = 10000;

    /// <summary>The most drawing choices kept; the longest unchanged go first.</summary>
    public const int MaximumChoices = 2000;

    public LabelSheetLayout Layout { get; init; } = LabelSheetLayout.Avery5160;

    public bool Barcode { get; init; }

    public int StartRow { get; init; } = 1;

    public int StartColumn { get; init; } = 1;

    public bool BoxLabelsPerPlate { get; init; }

    /// <summary>
    /// The most a box label's parts weigh, in pounds (<see cref="PartLabelOptions.MaxBoxWeight"/>);
    /// 0 does not split. Default <see cref="DefaultMaxBoxWeight"/>.
    /// </summary>
    public double MaxBoxWeight { get; init; } = DefaultMaxBoxWeight;

    /// <summary>
    /// The printer's correction, in inches: everything printed moves this far right (negative:
    /// left), alignment page included (<see cref="PartLabelOptions.OffsetX"/>).
    /// </summary>
    public double OffsetX { get; init; }

    /// <summary>The printer's correction, in inches: everything printed moves this far down (negative: up).</summary>
    public double OffsetY { get; init; }

    /// <summary>Choices other than Auto by drawing name (case ignored), oldest first; Skip once is never stored.</summary>
    public IReadOnlyDictionary<string, PartLabelChoice> Choices { get; init; } =
        new Dictionary<string, PartLabelChoice>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Equal when every choice is, the drawing choices compared in order with names' case ignored.</summary>
    public bool Equals(PartLabelSettings other) =>
        other is not null
        && Layout == other.Layout
        && Barcode == other.Barcode
        && StartRow == other.StartRow
        && StartColumn == other.StartColumn
        && BoxLabelsPerPlate == other.BoxLabelsPerPlate
        && MaxBoxWeight.Equals(other.MaxBoxWeight)
        && OffsetX.Equals(other.OffsetX)
        && OffsetY.Equals(other.OffsetY)
        && (Choices ?? new Dictionary<string, PartLabelChoice>()).SequenceEqual(
            other.Choices ?? new Dictionary<string, PartLabelChoice>(), ChoiceComparer.Instance);

    public override int GetHashCode() =>
        HashCode.Combine(Layout, Barcode, StartRow, StartColumn, BoxLabelsPerPlate, MaxBoxWeight,
            HashCode.Combine(OffsetX, OffsetY), Choices?.Count ?? 0);

    private sealed class ChoiceComparer : IEqualityComparer<KeyValuePair<string, PartLabelChoice>>
    {
        public static readonly ChoiceComparer Instance = new();

        public bool Equals(KeyValuePair<string, PartLabelChoice> x, KeyValuePair<string, PartLabelChoice> y) =>
            string.Equals(x.Key, y.Key, StringComparison.OrdinalIgnoreCase) && x.Value == y.Value;

        public int GetHashCode(KeyValuePair<string, PartLabelChoice> item) =>
            HashCode.Combine(StringComparer.OrdinalIgnoreCase.GetHashCode(item.Key ?? ""), item.Value);
    }

    /// <summary>The saved choice for <paramref name="drawingName"/>, Auto when none is saved.</summary>
    public PartLabelChoice ChoiceFor(string drawingName) =>
        new PartLabelOptions { Choices = Choices }.ChoiceFor(drawingName);

    /// <summary>
    /// These settings with <paramref name="choices"/> (drawing name and choice) set: Auto forgets a
    /// name, others are kept with the most recent last. Other drawings' choices are kept.
    /// </summary>
    public PartLabelSettings WithChoices(IEnumerable<KeyValuePair<string, PartLabelChoice>> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        var merged = new List<KeyValuePair<string, PartLabelChoice>>(Choices ?? new Dictionary<string, PartLabelChoice>());
        foreach (var (name, choice) in choices)
        {
            if (string.IsNullOrWhiteSpace(name))
                continue;
            var key = name.Trim();
            merged.RemoveAll(item => string.Equals(item.Key, key, StringComparison.OrdinalIgnoreCase));
            if (choice != PartLabelChoice.Auto)
                merged.Add(new KeyValuePair<string, PartLabelChoice>(key, choice));
        }
        return this with { Choices = Ordered(merged.Skip(System.Math.Max(0, merged.Count - MaximumChoices))) };
    }

    /// <summary>
    /// As <see cref="WithChoices"/>, for the next print: Skip once is left out, keeping the
    /// drawing's Per part or Box choice; it takes back a Never.
    /// </summary>
    public PartLabelSettings Remember(IEnumerable<KeyValuePair<string, PartLabelChoice>> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        return WithChoices(choices.Select(item => item.Value == PartLabelChoice.SkipOnce
            ? new KeyValuePair<string, PartLabelChoice>(item.Key, AfterSkip(ChoiceFor(item.Key)))
            : item));
    }

    private static PartLabelChoice AfterSkip(PartLabelChoice saved) =>
        saved == PartLabelChoice.Never ? PartLabelChoice.Auto : saved;

    private static bool IsStored(PartLabelChoice choice) =>
        choice is not (PartLabelChoice.Auto or PartLabelChoice.SkipOnce);

    private static Dictionary<string, PartLabelChoice> Ordered(IEnumerable<KeyValuePair<string, PartLabelChoice>> items)
    {
        var result = new Dictionary<string, PartLabelChoice>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, choice) in items)
        {
            result.Remove(name);
            result[name] = choice;
        }
        return result;
    }

    private static Dictionary<string, PartLabelChoice> ReadChoices(IReadOnlyDictionary<string, string> settings)
    {
        var text = UserSettingText.ReadString(settings, ChoicesName, null);
        if (string.IsNullOrWhiteSpace(text))
            return Ordered([]);
        try
        {
            var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(text) ?? [];
            return Ordered(stored
                .Where(item => !string.IsNullOrWhiteSpace(item.Key))
                .Select(item => (item.Key.Trim(), Choice: Enum.TryParse<PartLabelChoice>(item.Value, true, out var choice)
                    && Enum.IsDefined(choice) ? choice : PartLabelChoice.Auto))
                .Where(item => IsStored(item.Choice))
                .Select(item => new KeyValuePair<string, PartLabelChoice>(item.Item1, item.Choice)));
        }
        catch (JsonException)
        {
            return Ordered([]);
        }
    }

    /// <summary>The saved choices; a start off the saved layout's sheet is its first label.</summary>
    public static PartLabelSettings Read(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var layout = LabelSheetLayout.Find(UserSettingText.ReadString(settings, LayoutName, null))
            ?? LabelSheetLayout.Avery5160;
        var row = (int)UserSettingText.ReadDouble(settings, StartRowName, 1);
        var column = (int)UserSettingText.ReadDouble(settings, StartColumnName, 1);
        var onSheet = row >= 1 && row <= layout.Rows && column >= 1 && column <= layout.Columns;
        return new PartLabelSettings
        {
            Layout = layout,
            Barcode = UserSettingText.ReadBool(settings, BarcodeName, false),
            StartRow = onSheet ? row : 1,
            StartColumn = onSheet ? column : 1,
            BoxLabelsPerPlate = UserSettingText.ReadBool(settings, BoxesPerPlateName, false),
            Choices = ReadChoices(settings),
            MaxBoxWeight = UserSettingText.ReadDouble(settings, MaxBoxWeightName, DefaultMaxBoxWeight) is var weight
                && double.IsFinite(weight) && weight >= 0 && weight <= MaximumBoxWeight
                    ? weight
                    : DefaultMaxBoxWeight,
            OffsetX = ReadOffset(settings, OffsetXName),
            OffsetY = ReadOffset(settings, OffsetYName),
        };
    }

    // A missing, unreadable or out-of-range offset is none.
    private static double ReadOffset(IReadOnlyDictionary<string, string> settings, string name) =>
        UserSettingText.ReadDouble(settings, name, 0) is var inches && PartLabelBuilder.IsOffset(inches) ? inches : 0;

    /// <summary>Stores the choices; other settings are kept.</summary>
    public void WriteTo(IDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings[LayoutName] = (Layout ?? LabelSheetLayout.Avery5160).Id;
        settings[BarcodeName] = UserSettingText.Format(Barcode);
        settings[StartRowName] = StartRow.ToString(CultureInfo.InvariantCulture);
        settings[StartColumnName] = StartColumn.ToString(CultureInfo.InvariantCulture);
        settings[BoxesPerPlateName] = UserSettingText.Format(BoxLabelsPerPlate);
        settings[MaxBoxWeightName] = MaxBoxWeight.ToString("R", CultureInfo.InvariantCulture);
        settings[OffsetXName] = OffsetX.ToString("R", CultureInfo.InvariantCulture);
        settings[OffsetYName] = OffsetY.ToString("R", CultureInfo.InvariantCulture);
        var choices = (Choices ?? new Dictionary<string, PartLabelChoice>())
            .Where(item => IsStored(item.Value))
            .ToDictionary(item => item.Key, item => item.Value.ToString());
        settings[ChoicesName] = JsonSerializer.Serialize(choices);
    }

    /// <summary>
    /// The builder options for these choices, the chosen plates (null for all) and label copies;
    /// <paramref name="fit"/> shares the fit checks a dialog already made, and
    /// <paramref name="catalogDensity"/> weighs parts whose material has no density of its own
    /// (<see cref="PartLabelExport.CatalogDensity"/>).
    /// </summary>
    public PartLabelOptions ToOptions(IReadOnlyCollection<int> plates = null, int copiesPerPart = 1,
        PartLabelFit fit = null, double catalogDensity = 0) => new()
        {
            MaxBoxWeight = MaxBoxWeight,
            CatalogDensity = catalogDensity,
            Layout = Layout ?? LabelSheetLayout.Avery5160,
            Barcode = Barcode,
            StartRow = StartRow,
            StartColumn = StartColumn,
            Plates = plates,
            CopiesPerPart = copiesPerPart,
            BoxLabelsPerPlate = BoxLabelsPerPlate,
            Choices = Choices,
            Fit = fit,
            OffsetX = OffsetX,
            OffsetY = OffsetY,
        };
}
