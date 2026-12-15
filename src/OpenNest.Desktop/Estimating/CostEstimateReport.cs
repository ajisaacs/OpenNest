using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using OpenNest.Data;
using OpenNest.Estimating;
using OpenNest.Forms;

namespace OpenNest.Desktop.Estimating;

/// <summary>How a line of the Cost Estimate dialog's totals is shown.</summary>
public enum CostEstimateTotalStyle
{
    Normal,

    /// <summary>
    /// A step toward the line below it, such as the sheets cost toward material: indented and gray,
    /// so the line it adds up to reads like the other money.
    /// </summary>
    Detail,

    /// <summary>The estimate's total: large type.</summary>
    Total,
}

/// <summary>
/// One line of the Cost Estimate dialog's totals; <see cref="StartsGroup"/> puts a rule above it.
/// </summary>
public sealed record CostEstimateTotal(
    string Label, string Value, CostEstimateTotalStyle Style = CostEstimateTotalStyle.Normal, bool StartsGroup = false);

/// <summary>
/// One row of the Cost Estimate dialog's drawings grid, as shown; <see cref="TimeNote"/> splits the
/// time per piece by kind, <see cref="UnloadNote"/> says why the parts unload that way and
/// <see cref="HandlingNote"/> splits handling into loading, unloading and any packing.
/// </summary>
public sealed record CostEstimateDrawingRow(
    string Drawing, string Quantity, string TimePerPiece, string Unload, string Material, string Machine, string Setup,
    string Handling, string Idle, string Total, string PerPiece, string TimeNote = "", string UnloadNote = "",
    string HandlingNote = "");

/// <summary>One row of the Cost Estimate dialog's plates grid, as shown; <see cref="PlanNote"/> explains the plan.</summary>
public sealed record CostEstimatePlateRow(
    string Plate, string Quantity, string Plan, string Time, string SheetCost, string Basis, string FullSheet, string Cost,
    string PlanNote);

/// <summary>
/// What the Cost Estimate dialog shows for a <see cref="NestEstimate"/>: the totals, a row per
/// drawing and per plate, the status line, the rates line and the warnings, worded for the
/// shop and in the given culture (the current one by default). Unknown money is a dash
/// (<see cref="MoneyText.Unknown"/>), never zero. Toolkit-neutral, so either desktop can show it.
/// </summary>
public sealed class CostEstimateReport
{
    private readonly IFormatProvider provider;

    /// <param name="ratesStatus">How the shop rates read, so unreadable rates are named in the warnings.</param>
    public CostEstimateReport(NestEstimate estimate, ShopRatesStatus ratesStatus = ShopRatesStatus.Ok,
        IFormatProvider provider = null)
    {
        Estimate = estimate ?? throw new ArgumentNullException(nameof(estimate));
        this.provider = provider ?? CultureInfo.CurrentCulture;
        Totals = BuildTotals();
        Drawings = estimate.Drawings.Select(DrawingRow).ToList();
        Plates = estimate.Plates.Select(PlateRow).ToList();
        TimeRows = CutTimeReport.BreakdownRowsFor(estimate.Breakdown, estimate.CutParameters?.Units ?? Units.Inches);
        var warnings = new List<string>();
        if (ratesStatus == ShopRatesStatus.Invalid)
            warnings.Add("The shop rates could not be read, so no money was estimated.");
        else if (ratesStatus == ShopRatesStatus.Missing)
            warnings.Add("No shop rates are set: open Shop Rates to enter them.");
        warnings.AddRange(estimate.Warnings);
        Warnings = warnings;
    }

    public NestEstimate Estimate { get; }

    /// <summary>
    /// Machine time, handling time, idle time and sheets; sheets cost, remnant credit (only while the
    /// shop's remnant credit is on, as money taken off), markup (only when it is not 1) and their
    /// material subtotal; machine, setup, handling and idle; and the total.
    /// </summary>
    public IReadOnlyList<CostEstimateTotal> Totals { get; }

    public IReadOnlyList<CostEstimateDrawingRow> Drawings { get; }

    public IReadOnlyList<CostEstimatePlateRow> Plates { get; }

    /// <summary>
    /// The machine time by kind of motion over every timed sheet, as Calculate Cut Time's Breakdown
    /// tab shows it (<see cref="CutTimeReport.BreakdownColumns"/>).
    /// </summary>
    public IReadOnlyList<CutTimeRow> TimeRows { get; }

    /// <summary>Unreadable or missing rates, then the estimate's own warnings.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>Whether a quote can rely on it: every part placed and every plate timed with a plan.</summary>
    public bool IsComplete => Estimate.IsComplete;

    /// <summary>The status line: complete, or why not.</summary>
    public string StatusText
    {
        get
        {
            if (Estimate.IsComplete)
                return Estimate.TotalCost == null
                    ? "Complete, but some money is unknown (shown as —): see the warnings."
                    : "Complete: every part is placed and every plate was timed with a plan.";
            var reasons = new List<string>();
            if (Estimate.UnplacedQuantity > 0)
                reasons.Add($"{Estimate.UnplacedQuantity} part(s) not placed");
            if (!Estimate.IsPlanned)
                reasons.Add("some plates timed without a plan (time is low)");
            if (Estimate.Plates.Any(p => !p.IsTimed))
                reasons.Add("some plates could not be timed");
            return "Not complete: " + string.Join("; ", reasons) + ".";
        }
    }

    /// <summary>The rates the money used, in one line.</summary>
    public string RatesText
    {
        get
        {
            var rates = Estimate.Rates ?? new CostRates();
            var hourly = rates.HourlyRate is { } rate
                ? $"{MoneyText.Format(rate, provider)}/h"
                : "no hourly rate";
            var labor = rates.LaborRate switch
            {
                null => "no labor rate",
                0 => "no separate labor charge",
                { } laborRate => $"labor {MoneyText.Format(laborRate, provider)}/h",
            };
            var text = $"Rates: {hourly}, material markup {rates.MaterialMarkup.ToString("0.###", provider)}, "
                + $"setup {rates.SetupMinutes.ToString("0.##", provider)} min, {labor}, "
                + $"load {Minutes(rates.LoadMinutes)} min, unload {Minutes(rates.OnePersonUnloadMinutes)}/"
                + $"{Minutes(rates.TwoPeopleUnloadMinutes)}/{Minutes(rates.CraneUnloadMinutes)} min";
            if (rates.PackingPerPound > 0)
                text += $", packing {MoneyText.Format(WeightUnitHelper.FromPerPound(rates.PackingPerPound, rates.WeightUnit), provider)}"
                    + $"/{WeightUnitHelper.GetShortString(rates.WeightUnit)}";
            text += rates.SalvageRate > 0
                ? $", remnant credit {rates.SalvageRate.ToString("P0", provider)}"
                : ", no remnant credit";
            // Two pallets is the usual table, so only a single table is named.
            return Estimate.TableType == MachineTableType.SingleTable ? text + ", single table" : text;
        }
    }

    /// <summary>What the idle money is, for the machine's table (<see cref="NestEstimate.TableType"/>).</summary>
    public string IdleNote => Estimate.TableType == MachineTableType.SingleTable
        ? "The machine waiting while each sheet is loaded and its parts unloaded: a single table cuts "
            + "nothing during handling, so every handling minute is idle, at the hourly rate."
        : "The machine waiting at pallet changes because loading the next sheet and "
            + "unloading the last one take longer than the sheet now cutting, at the hourly rate.";

    /// <summary>The material line's label when a markup applies.</summary>
    public const string MarkedUpMaterialLabel = "Material (with markup)";

    // Machine time and sheets; then how material is figured (sheets cost, less the remnant credit,
    // plus the markup) down to its subtotal; then the other money; then the total.
    private List<CostEstimateTotal> BuildTotals()
    {
        var estimate = Estimate;
        var markup = estimate.Rates?.MaterialMarkup ?? 1;
        var marksUp = markup != 1;
        var totals = new List<CostEstimateTotal>
        {
            new("Machine time", CutTimeReport.FormatTime(estimate.Total)),
            new("Handling time", CutTimeReport.FormatTime(estimate.HandlingTime)),
            new("Idle time", estimate.IdleTime is { } idle ? CutTimeReport.FormatTime(idle) : MoneyText.Unknown),
            new("Sheets", estimate.Sheets.ToString(provider)),
            new("Sheets cost", Money(estimate.SheetsCost), CostEstimateTotalStyle.Detail, StartsGroup: true),
        };
        if (estimate.Rates?.SalvageRate > 0)
            totals.Add(new("Remnant credit", Negated(estimate.RemnantCredit), CostEstimateTotalStyle.Detail));
        if (marksUp)
            totals.Add(new($"Markup ({(markup - 1).ToString("0.#%;-0.#%", provider)})",
                Signed(ShownMarkup(estimate)), CostEstimateTotalStyle.Detail));
        totals.Add(new(marksUp ? MarkedUpMaterialLabel : "Material", Money(estimate.MaterialCost)));
        totals.Add(new("Machine", Money(estimate.MachineCost), StartsGroup: true));
        totals.Add(new("Setup", Money(estimate.SetupCost)));
        totals.Add(new("Handling", Money(estimate.HandlingCost)));
        if (estimate.Rates?.PackingPerPound > 0)
            totals.Add(new("Packing (in handling)", Money(estimate.PackingCost), CostEstimateTotalStyle.Detail));
        totals.Add(new("Idle", Money(estimate.IdleCost)));
        totals.Add(new("Total", Money(estimate.TotalCost), CostEstimateTotalStyle.Total, StartsGroup: true));
        return totals;
    }

    // The markup as the difference of the shown cents, so the material steps on screen always add
    // up to the shown material; MaterialMarkupCost rounded on its own can miss it by a cent.
    private static double? ShownMarkup(NestEstimate estimate) =>
        Cents(estimate.MaterialCost) - Cents(estimate.SheetsCost) + Cents(estimate.RemnantCredit) is { } markup
            ? System.Math.Round(markup, 2)
            : null;

    // Money as shown: rounded to cents the way the currency format rounds it.
    private static double? Cents(double? money) =>
        money is { } value && double.IsFinite(value)
            ? double.Parse(value.ToString("F2", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture)
            : null;

    // Money taken off: a minus sign before it (not the culture's accounting parentheses), and a
    // zero credit stays "$0.00", never "-$0.00".
    private string Negated(double? value) => value > 0 ? "-" + Money(value) : Money(value);

    // Money added (or, for a markup under 1, taken off), signed so it reads as a step toward the subtotal.
    private string Signed(double? value) =>
        value > 0 ? "+" + Money(value) : value < 0 ? "-" + Money(-value) : Money(value);

    private CostEstimateDrawingRow DrawingRow(DrawingEstimate drawing)
    {
        var quantity = drawing.NestedQuantity.ToString(provider);
        if (drawing.UnplacedQuantity > 0)
            quantity += $" ({drawing.UnplacedQuantity.ToString(provider)} unplaced)";
        return new CostEstimateDrawingRow(
            drawing.Drawing?.Name ?? "",
            quantity,
            drawing.NestedQuantity > 0 ? CutTimeReport.FormatTime(drawing.TotalPerPiece) : MoneyText.Unknown,
            UnloadText(drawing.Unload),
            Money(drawing.MaterialCost),
            Money(drawing.MachineCost),
            Money(drawing.SetupCost),
            Money(drawing.HandlingCost),
            Money(drawing.IdleCost),
            Money(drawing.TotalCost),
            Money(drawing.TotalCostPerPiece),
            TimeNote(drawing),
            UnloadNote(drawing.Unload),
            drawing.NestedQuantity > 0
                ? $"Sheet loading (its share) {Money(drawing.LoadCost)}{Environment.NewLine}Unloading {Money(drawing.UnloadCost)}"
                    + (Estimate.Rates?.PackingPerPound > 0 ? $"{Environment.NewLine}Packing {Money(drawing.PackingCost)}" : "")
                : "");
    }

    /// <summary>How a drawing's parts unload, in a few words; "(set)" marks the drawing's own choice.</summary>
    public static string UnloadText(PartUnload unload) =>
        unload == null ? MoneyText.Unknown
        : UnloadHandlingNames.Text(unload.Handling) + (unload.Overridden ? " (set)" : "");

    // Why the parts unload that way, for the unload cell's tooltip.
    private string UnloadNote(PartUnload unload)
    {
        if (unload == null)
            return "";
        var weightUnit = Estimate.Rates?.WeightUnit ?? WeightUnit.Pounds;
        var lines = new List<string>
        {
            unload.Overridden
                ? "Set on the drawing (Drawing Properties)."
                : "From the shop rates' weight and length limits.",
            unload.Pounds is { } pounds
                ? $"Weight {WeightUnitHelper.FromPounds(pounds, weightUnit).ToString("0.#", provider)} {WeightUnitHelper.GetShortString(weightUnit)}"
                : "Weight unknown",
        };
        if (unload.LengthRatio is { } ratio)
            lines.Add($"Long side / thickness {ratio.ToString("0", provider)}");
        return string.Join(Environment.NewLine, lines);
    }

    private string Minutes(double minutes) => minutes.ToString("0.##", provider);

    // One piece's time by kind, for the time-per-piece cell's tooltip.
    private static string TimeNote(DrawingEstimate drawing)
    {
        var pieces = drawing.NestedQuantity;
        if (pieces <= 0)
            return "";
        string Each(TimeSpan time) => CutTimeReport.DetailTime(TimeSpan.FromTicks(time.Ticks / pieces));
        var t = drawing.Time;
        var lines = new List<string>
        {
            "Per piece:",
            $"Cut, outside {Each(t.OutsideCut)}",
            $"Cut, holes {Each(t.HoleCut)}",
            $"Lead-ins and lead-outs {Each(t.Leads)}",
            $"Pierce {Each(t.Pierce)}",
        };
        if (t.Etch > TimeSpan.Zero)
            lines.Add($"Etch {Each(t.Etch)}");
        lines.Add($"Travel {Each(t.Travel)}");
        if (t.HeadRaisedTravel > TimeSpan.Zero)
            lines.Add($"Travel, head raised {Each(t.HeadRaisedTravel)}");
        if (drawing.CutOffShare > TimeSpan.Zero)
            lines.Add($"Share of cut-offs {Each(drawing.CutOffShare)}");
        if (drawing.ClampShare > TimeSpan.Zero)
            lines.Add($"Share of clamp removal {Each(drawing.ClampShare)}");
        return string.Join(Environment.NewLine, lines);
    }

    private CostEstimatePlateRow PlateRow(PlateEstimate plate)
    {
        var cost = plate.Cost;
        return new CostEstimatePlateRow(
            (plate.PlateIndex + 1).ToString(provider),
            plate.Quantity.ToString(provider),
            PlanText(plate),
            plate.Time is { } time ? CutTimeReport.FormatTime(time.TotalForQuantity) : MoneyText.Unknown,
            Money(cost?.Sheet?.Amount),
            SheetCostText.BasisText(cost?.Sheet?.Basis ?? SheetCostBasis.None),
            cost == null ? MoneyText.Unknown : cost.ChargeFullSheet ? "Yes" : "No",
            Money(cost?.TotalCost),
            plate.PlanNote ?? "");
    }

    /// <summary>How a plate's time was found, in a few words.</summary>
    public static string PlanText(PlateEstimate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var text = plate.Plan switch
        {
            PlateEstimatePlan.Planned => plate.PlanVerified ? "Planned" : "Planned (unverified)",
            PlateEstimatePlan.PlannedForEstimate => "Planned for estimate",
            PlateEstimatePlan.AsSequenced => "As sequenced",
            _ => "Unplanned (time is low)",
        };
        return plate.IsTimed ? text : text + ", not timed";
    }

    private string Money(double? value) => MoneyText.Format(value, provider);

    /// <summary>
    /// The estimate as tab-separated text for a spreadsheet: the nest's name, the status and rates
    /// lines, the totals, the drawings and plates with their headers, the time by kind of motion
    /// and the warnings.
    /// </summary>
    public string ToTabSeparated(string nestName = null)
    {
        var text = new StringBuilder();
        void Line(params string[] cells) => text.AppendLine(string.Join("\t", cells.Select(Clean)));

        if (!string.IsNullOrWhiteSpace(nestName))
            Line("Cost estimate", nestName);
        Line(StatusText);
        Line(RatesText);
        text.AppendLine();
        foreach (var total in Totals)
            Line(total.Label, total.Value);
        text.AppendLine();
        Line(DrawingHeaders);
        foreach (var row in Drawings)
            Line(row.Drawing, row.Quantity, row.TimePerPiece, row.Unload, row.Material, row.Machine, row.Setup, row.Handling,
                row.Idle, row.Total, row.PerPiece);
        text.AppendLine();
        Line(PlateHeaders);
        foreach (var row in Plates)
            Line(row.Plate, row.Quantity, row.Plan, row.Time, row.SheetCost, row.Basis, row.FullSheet, row.Cost);
        text.AppendLine();
        Line(CutTimeReport.BreakdownColumns.ToArray());
        foreach (var row in TimeRows)
            Line(row.Cells.ToArray());
        if (Warnings.Count > 0)
        {
            text.AppendLine();
            Line("Warnings");
            foreach (var warning in Warnings)
                Line(warning);
        }
        return text.ToString();
    }

    /// <summary>The drawings grid's column headers.</summary>
    public static string[] DrawingHeaders { get; } =
        {
            "Drawing", "Quantity", "Time per piece", "Unload", "Material", "Machine", "Setup", "Handling", "Idle", "Total",
            "Per piece",
        };

    /// <summary>The plates grid's column headers.</summary>
    public static string[] PlateHeaders { get; } =
        { "Plate", "Quantity", "Plan", "Time", "Sheet cost", "Basis", "Full sheet", "Cost" };

    // A tab or line break would split a cell.
    private static string Clean(string cell) =>
        (cell ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
}
