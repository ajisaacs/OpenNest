using System.Collections.Immutable;
using OpenNest.Geometry;

namespace OpenNest.Reporting;

/// <summary>
/// A drawing to label with no nest, such as parts already cut and sitting unlabeled on a skid:
/// its parts' <see cref="Quantity"/>, and the customer and material its labels print. See
/// docs/part-labels.md (Library labels).
/// </summary>
/// <param name="Drawing">The drawing, in <see cref="Units"/>; its program is checked for room for a label.</param>
/// <param name="Quantity">Parts to label; zero prints none.</param>
public sealed record LibraryLabelItem(Drawing Drawing, long Quantity)
{
    public string Customer { get; init; } = "";

    /// <summary>The material line, such as "0.25" Steel A36" (<see cref="PartLabelBuilder.MaterialText(double, Units, string, string, string)"/>).</summary>
    public string Material { get; init; } = "";

    /// <summary>Thickness in <see cref="Units"/>, to weigh parts; zero when unknown.</summary>
    public double Thickness { get; init; }

    public Units Units { get; init; } = Units.Inches;

    /// <summary>
    /// Density (lb/in^3) to weigh parts with, from the machine catalog; zero uses the drawing
    /// material's own, if it has one.
    /// </summary>
    public double Density { get; init; }
}

/// <summary>
/// Builds labels for library drawings with no nest: drawing after drawing in the given order,
/// each one's part labels "1 of N" to "N of N" for its quantity, or its box labels with the
/// quantity, split by weight as a nest's are. Part labels carry no nest or plate; the 2" label
/// draws the part itself. The choice, fit rule, barcode, copies, start and offset follow
/// <see cref="PartLabelOptions"/> as for a nest; <see cref="PartLabelOptions.Plates"/> and
/// <see cref="PartLabelOptions.BoxLabelsPerPlate"/> do not apply.
/// </summary>
public static class LibraryLabelBuilder
{
    /// <summary>
    /// How each item is labeled with these options: its choice, or for Auto whether a label of
    /// the layout fits on its drawing. Items in order.
    /// </summary>
    public static IReadOnlyList<(LibraryLabelItem Item, PartLabelChoice Choice, PartLabelKind Kind)> Decisions(
        IReadOnlyList<LibraryLabelItem> items, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);
        var layout = options.Layout ?? throw new ArgumentException("A label layout is required.", nameof(options));
        var fit = options.Fit ?? new PartLabelFit();
        return items.Select(item =>
        {
            var choice = options.ChoiceFor(Checked(item).Drawing.Name);
            return (item, choice, PartLabelBuilder.KindOf(item.Drawing, choice, layout, item.Units, fit));
        }).ToList();
    }

    /// <summary>How many items with parts to label get no labels because their choice skips them.</summary>
    public static int SkippedCount(IReadOnlyList<LibraryLabelItem> items, PartLabelOptions options) =>
        Decisions(items, options).Count(decision => decision.Kind == PartLabelKind.None && decision.Item.Quantity > 0);

    /// <summary>Each box-labeled item with its quantity and how its box labels split by weight; items in order.</summary>
    public static IReadOnlyList<PartBoxSplit> BoxSplits(IReadOnlyList<LibraryLabelItem> items, PartLabelOptions options) =>
        Decisions(items, options)
            .Where(decision => decision.Kind == PartLabelKind.Box && decision.Item.Quantity > 0)
            .Select(decision => new PartBoxSplit(decision.Item.Drawing, decision.Item.Quantity, SplitFor(decision.Item, options)))
            .ToList();

    /// <summary>How an item's box labels split: one part's net weight in pounds.</summary>
    public static BoxLabelSplit SplitFor(LibraryLabelItem item, PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var drawing = Checked(item).Drawing;
        var density = item.Density > 0 ? item.Density : drawing.Material?.Density ?? 0;
        var weight = NestReportBuilder.Weight(drawing.Area, item.Thickness, item.Units, density);
        double? pounds = weight is { } value && double.IsFinite(value) && value > 0
            ? item.Units == Units.Millimeters ? value / WeightUnitHelper.KilogramsPerPound : value
            : null;
        return new BoxLabelSplit(pounds, options.MaxBoxWeight);
    }

    /// <summary>How many part and box labels the options print, without building them.</summary>
    public static PartLabelCount Count(IReadOnlyList<LibraryLabelItem> items, PartLabelOptions options)
    {
        PartLabelBuilder.Validate(options);
        long parts = 0;
        long boxes = 0;
        foreach (var (item, _, kind) in Decisions(items, options))
        {
            if (item.Quantity <= 0 || kind == PartLabelKind.None)
                continue;
            if (kind == PartLabelKind.Box)
                boxes += SplitFor(item, options).Split(item.Quantity).Count;
            else
                parts += item.Quantity;
        }
        var copies = System.Math.Max(options.CopiesPerPart, 1);
        return new PartLabelCount(checked((int)(parts * copies)), checked((int)(boxes * copies)));
    }

    /// <summary>
    /// The labels in print order, with no nest name, job or plate. Reads the drawings only;
    /// throws when a drawing has no program.
    /// </summary>
    public static PartLabelSnapshot Capture(IReadOnlyList<LibraryLabelItem> items, DateTimeOffset generatedAt,
        PartLabelOptions options)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(options);
        var layout = PartLabelBuilder.Validate(options);
        if (Count(items, options).Total > MaximumLabels)
            throw new InvalidOperationException($"That is more than {MaximumLabels:N0} labels; print fewer at a time.");

        var labels = ImmutableArray.CreateBuilder<PartLabel>();
        var drawings = ImmutableArray.CreateBuilder<ReportDrawing>();
        var barcodes = new Dictionary<string, ImmutableArray<int>>(StringComparer.Ordinal);
        var problems = new List<string>();
        var index = 0;
        foreach (var (item, _, kind) in Decisions(items, options))
        {
            index++;
            if (item.Quantity <= 0 || kind == PartLabelKind.None)
                continue;
            var drawing = item.Drawing;
            var name = drawing.Name ?? "";
            var id = "L" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var context = $"Drawing '{name}'";
            if (drawing.Program == null)
                throw new InvalidOperationException($"{context} has no program.");
            drawings.Add(new ReportDrawing(id, name, item.Quantity, 0, 0, 0, [],
                NestReportGeometry.Capture(drawing.Program, new Vector(), context))
            {
                Formed = drawing.IsFormed,
            });

            var label = new PartLabel(name, item.Customer?.Trim() ?? "", 0, 1, 1, -1, 0, 0, drawing.IsFormed)
            {
                Kind = kind,
                DrawingId = id,
                Barcode = options.Barcode ? PartLabelBuilder.Barcode(name, layout, barcodes, problems) : [],
                Material = item.Material?.Trim() ?? "",
                Tread = PartLabelBuilder.Tread(TreadPlate.IsTreadPlate(new Material(item.Material)), drawing),
            };
            var printed = new List<PartLabel>();
            if (kind == PartLabelKind.Box)
            {
                var split = SplitFor(item, options);
                var counts = split.Split(item.Quantity);
                for (var box = 0; box < counts.Count; box++)
                {
                    printed.Add(label with
                    {
                        Total = counts[box],
                        BoxIndex = box + 1,
                        BoxCount = counts.Count,
                        NoWeight = split.NoWeight,
                        OverLimit = split.OverLimit,
                    });
                }
            }
            else
            {
                for (var part = 1L; part <= item.Quantity; part++)
                    printed.Add(label with { Index = part, Total = item.Quantity });
            }
            foreach (var each in printed)
            {
                for (var copy = 0; copy < options.CopiesPerPart; copy++)
                    labels.Add(each);
            }
        }

        return new PartLabelSnapshot("", "", "", generatedAt, layout,
            (options.StartRow - 1) * layout.Columns + options.StartColumn - 1, labels.ToImmutable(), [])
        {
            BarcodeRequested = options.Barcode,
            BarcodeProblems = [.. problems],
            Drawings = drawings.ToImmutable(),
            OffsetX = options.OffsetX,
            OffsetY = options.OffsetY,
        };
    }

    /// <summary>The most labels one capture prints (100 sheets of 5160), so a mistyped quantity cannot run away.</summary>
    public const int MaximumLabels = 3000;

    private static LibraryLabelItem Checked(LibraryLabelItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(item.Drawing);
        if (item.Quantity < 0)
            throw new ArgumentOutOfRangeException(nameof(item), $"Drawing '{item.Drawing.Name}': the quantity cannot be negative.");
        return item;
    }
}
