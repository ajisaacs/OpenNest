using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop.Estimating;

/// <summary>One machine row of the Shop Rates dialog, as typed; <see cref="OnFile"/> is false for a rated machine no longer on file.</summary>
public sealed record MachineRateRow(string Machine, string HourlyRate, bool OnFile = true);

/// <summary>One material row of the Shop Rates dialog, as typed; an empty grade prices every grade without its own.</summary>
public sealed record MaterialPriceRow(string Name, string Grade, string PricePerPound);

/// <summary>
/// What the Shop Rates dialog edits (<see cref="ShopRates"/>), with the rules its Save follows:
/// <see cref="From"/> fills it, <see cref="TryBuild"/> checks it and builds the rates to save.
/// Grid cells are text in the given culture (the current one by default); the other values come
/// from boxes that hold their own ranges, and are checked again here.
/// </summary>
public sealed record ShopRatesEdit
{
    /// <summary>Every machine on file, then any rated machine no longer on file, each once.</summary>
    public IReadOnlyList<MachineRateRow> Machines { get; init; } = Array.Empty<MachineRateRow>();

    public IReadOnlyList<MaterialPriceRow> Materials { get; init; } = Array.Empty<MaterialPriceRow>();

    public double MaterialMarkup { get; init; } = 1;

    /// <summary>Money per labor hour, charged for sheet loading and part unloading.</summary>
    public double LaborRate { get; init; }

    /// <summary>Minutes to load one sheet.</summary>
    public double LoadMinutesPerSheet { get; init; }

    /// <summary>Minutes to unload a part one person lifts off.</summary>
    public double OnePersonMinutes { get; init; }

    /// <summary>Minutes to unload a part that takes two people.</summary>
    public double TwoPeopleMinutes { get; init; }

    /// <summary>Minutes to unload a part with a crane.</summary>
    public double CraneMinutes { get; init; }

    /// <summary>Pounds above which a part takes two people; zero is off.</summary>
    public double TwoPeoplePounds { get; init; }

    /// <summary>Pounds above which a part takes a crane; zero is off.</summary>
    public double CranePounds { get; init; }

    /// <summary>Long side over thickness above which a part takes two people; zero is off.</summary>
    public double FlimsyRatio { get; init; }

    public double SetupMinutes { get; init; }

    public bool RemnantCreditEnabled { get; init; }

    public double SalvageRate { get; init; } = 0.5;

    /// <summary>Inches.</summary>
    public double MinimumDimension { get; init; } = 12;

    /// <summary>
    /// The dialog's values for <paramref name="rates"/>: a row for each of
    /// <paramref name="knownMachines"/> (with its rate, matched ignoring case and repeated spaces,
    /// or blank), then rows for rated machines not among them.
    /// </summary>
    public static ShopRatesEdit From(ShopRates rates, IEnumerable<string> knownMachines, IFormatProvider provider = null)
    {
        rates ??= new ShopRates();
        provider ??= CultureInfo.CurrentCulture;
        var rows = new List<MachineRateRow>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in (knownMachines ?? Enumerable.Empty<string>())
                     .Where(n => !string.IsNullOrWhiteSpace(n))
                     .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!listed.Add(SharedListNames.Key(name)))
                continue;
            rows.Add(Row(name, rates.FindMachine(name), onFile: true, provider));
        }
        foreach (var (name, rate) in rates.Machines.OrderBy(m => m.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name) || !listed.Add(SharedListNames.Key(name)))
                continue;
            rows.Add(Row(name, rate, onFile: false, provider));
        }

        var credit = rates.RemnantCredit ?? new RemnantCreditSettings();
        var handling = rates.Handling ?? new HandlingSettings();
        return new ShopRatesEdit
        {
            Machines = rows,
            Materials = rates.Materials
                .Where(m => m != null)
                .Select(m => new MaterialPriceRow(m.Name ?? "", m.Grade ?? "", Number(m.PricePerPound, provider)))
                .ToList(),
            MaterialMarkup = rates.MaterialMarkup,
            LaborRate = rates.LaborRate,
            SetupMinutes = rates.SetupMinutes,
            RemnantCreditEnabled = credit.Enabled,
            SalvageRate = credit.SalvageRate,
            MinimumDimension = credit.MinimumDimension,
            LoadMinutesPerSheet = handling.LoadMinutesPerSheet,
            OnePersonMinutes = handling.OnePersonMinutes,
            TwoPeopleMinutes = handling.TwoPeopleMinutes,
            CraneMinutes = handling.CraneMinutes,
            TwoPeoplePounds = handling.TwoPeoplePounds,
            CranePounds = handling.CranePounds,
            FlimsyRatio = handling.FlimsyRatio,
        };
    }

    private static MachineRateRow Row(string name, MachineRate rate, bool onFile, IFormatProvider provider) =>
        new(name,
            rate is { HourlyRate: > 0 } ? Number(rate.HourlyRate, provider) : "",
            onFile);

    // The shortest text that reads back as the same number.
    private static string Number(double value, IFormatProvider provider) => value.ToString(provider);

    /// <summary>
    /// Checks the values and, when they hold, builds the rates to save; <paramref name="errors"/>
    /// lists every problem otherwise. A machine row is saved when the original rates had it or it
    /// sets a rate; blank material rows are skipped. Fields the
    /// dialog does not know (<see cref="ShopRates.Unknown"/>) come from <paramref name="original"/>.
    /// </summary>
    public bool TryBuild(ShopRates original, out ShopRates rates, out IReadOnlyList<string> errors,
        IFormatProvider provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        var problems = new List<string>();
        rates = new ShopRates { Unknown = original?.Unknown };

        foreach (var row in Machines)
        {
            if (row == null || string.IsNullOrWhiteSpace(row.Machine))
                continue;
            var name = row.Machine.Trim();
            var hourly = 0.0;
            if (!string.IsNullOrWhiteSpace(row.HourlyRate) && !TryNumber(row.HourlyRate, provider, out hourly) || hourly < 0)
            {
                problems.Add($"{name}: the hourly rate must be a number of zero or more.");
                continue;
            }
            if (original?.FindMachine(name) == null && hourly == 0)
                continue;
            rates.Machines[name] = new MachineRate { HourlyRate = hourly };
        }

        var priced = new HashSet<(string, string)>();
        for (var i = 0; i < Materials.Count; i++)
        {
            var row = Materials[i];
            if (row == null || string.IsNullOrWhiteSpace(row.Name) && string.IsNullOrWhiteSpace(row.Grade)
                && string.IsNullOrWhiteSpace(row.PricePerPound))
                continue;
            var label = string.IsNullOrWhiteSpace(row.Name) ? $"Material row {i + 1}" : MaterialLabel(row);
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                problems.Add($"{label}: enter the material's name.");
                continue;
            }
            if (!TryNumber(row.PricePerPound, provider, out var price) || price < 0)
            {
                problems.Add($"{label}: the price per pound must be a number of zero or more.");
                continue;
            }
            if (!priced.Add((SharedListNames.Key(row.Name), SharedListNames.Key(row.Grade ?? ""))))
            {
                problems.Add($"{label} is listed more than once.");
                continue;
            }
            rates.Materials.Add(new MaterialPrice { Name = row.Name.Trim(), Grade = (row.Grade ?? "").Trim(), PricePerPound = price });
        }

        if (!double.IsFinite(MaterialMarkup) || MaterialMarkup <= 0)
            problems.Add("The material markup must be above 0 (1 adds nothing).");
        if (!double.IsFinite(LaborRate) || LaborRate < 0)
            problems.Add("The labor rate must be zero or more.");
        if (!double.IsFinite(SetupMinutes) || SetupMinutes < 0)
            problems.Add("The setup time must be zero or more.");
        if (!double.IsFinite(SalvageRate) || SalvageRate is < 0 or > 1)
            problems.Add("The remnant salvage rate must be from 0 to 1.");
        if (!double.IsFinite(MinimumDimension) || MinimumDimension < 0)
            problems.Add("The remnant minimum dimension must be zero or more.");
        if (new[] { LoadMinutesPerSheet, OnePersonMinutes, TwoPeopleMinutes, CraneMinutes }.Any(m => !double.IsFinite(m) || m < 0))
            problems.Add("Handling times must be zero or more.");
        if (new[] { TwoPeoplePounds, CranePounds, FlimsyRatio }.Any(m => !double.IsFinite(m) || m < 0))
            problems.Add("Unload limits must be zero (off) or more.");
        else if (TwoPeoplePounds > 0 && CranePounds > 0 && CranePounds <= TwoPeoplePounds)
            problems.Add("The crane weight must be above the two-people weight.");

        rates.MaterialMarkup = MaterialMarkup;
        rates.LaborRate = LaborRate;
        rates.SetupMinutes = SetupMinutes;
        rates.RemnantCredit = new RemnantCreditSettings
        {
            Enabled = RemnantCreditEnabled,
            SalvageRate = SalvageRate,
            MinimumDimension = MinimumDimension,
        };
        rates.Handling = new HandlingSettings
        {
            LoadMinutesPerSheet = LoadMinutesPerSheet,
            OnePersonMinutes = OnePersonMinutes,
            TwoPeopleMinutes = TwoPeopleMinutes,
            CraneMinutes = CraneMinutes,
            TwoPeoplePounds = TwoPeoplePounds,
            CranePounds = CranePounds,
            FlimsyRatio = FlimsyRatio,
        };

        errors = problems;
        if (problems.Count == 0)
            return true;
        rates = null;
        return false;
    }

    private static string MaterialLabel(MaterialPriceRow row) =>
        string.IsNullOrWhiteSpace(row.Grade) ? $"{row.Name.Trim()} (any grade)" : $"{row.Name.Trim()} {row.Grade.Trim()}";

    // See MoneyText.TryParseAmount: a misplaced group separator is refused, never read as grouping.
    private static bool TryNumber(string text, IFormatProvider provider, out double value) =>
        MoneyText.TryParseAmount(text, out value, provider);
}
