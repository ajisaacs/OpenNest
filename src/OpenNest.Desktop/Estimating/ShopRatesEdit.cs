using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop.Estimating;

/// <summary>
/// One machine row of the Shop Rates dialog, as typed; <see cref="OnFile"/> is false for a rated
/// machine no longer on file. <see cref="PackingRate"/> is money per
/// <see cref="ShopRatesEdit.WeightUnit"/> of finished parts for packing them to ship; blank charges none. <see cref="SetupMinutes"/> is setup minutes per
/// program on this machine; blank uses the shop-wide setup minutes.
/// </summary>
public sealed record MachineRateRow(
    string Machine, string HourlyRate, bool OnFile = true, string PackingRate = "", string SetupMinutes = "");

/// <summary>
/// One material row of the Shop Rates dialog, as typed; an empty grade prices every grade without
/// its own. <see cref="Price"/> is money per <see cref="ShopRatesEdit.WeightUnit"/>.
/// </summary>
public sealed record MaterialPriceRow(string Name, string Grade, string Price);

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

    /// <summary>
    /// The unit of every weight here: the material prices, packing rates and unload limits. The
    /// rates they build are stored in pounds. Change it with <see cref="ConvertTo"/>.
    /// </summary>
    public WeightUnit WeightUnit { get; init; }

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

    /// <summary>Weight above which a part takes two people; zero is off.</summary>
    public double TwoPeopleWeight { get; init; }

    /// <summary>Weight above which a part takes a crane; zero is off.</summary>
    public double CraneWeight { get; init; }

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
        var unit = rates.WeightUnit;
        var rows = new List<MachineRateRow>();
        var listed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in (knownMachines ?? Enumerable.Empty<string>())
                     .Where(n => !string.IsNullOrWhiteSpace(n))
                     .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
        {
            if (!listed.Add(SharedListNames.Key(name)))
                continue;
            rows.Add(Row(name, rates.FindMachine(name), onFile: true, unit, provider));
        }
        foreach (var (name, rate) in rates.Machines.OrderBy(m => m.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(name) || !listed.Add(SharedListNames.Key(name)))
                continue;
            rows.Add(Row(name, rate, onFile: false, unit, provider));
        }

        var credit = rates.RemnantCredit ?? new RemnantCreditSettings();
        var handling = rates.Handling ?? new HandlingSettings();
        return new ShopRatesEdit
        {
            Machines = rows,
            Materials = rates.Materials
                .Where(m => m != null)
                .Select(m => new MaterialPriceRow(m.Name ?? "", m.Grade ?? "", Number(Shown(WeightUnitHelper.FromPerPound(m.PricePerPound, unit), unit), provider)))
                .ToList(),
            WeightUnit = unit,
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
            TwoPeopleWeight = Shown(WeightUnitHelper.FromPounds(handling.TwoPeoplePounds, unit), unit),
            CraneWeight = Shown(WeightUnitHelper.FromPounds(handling.CranePounds, unit), unit),
            FlimsyRatio = handling.FlimsyRatio,
        };
    }

    /// <summary>
    /// These values with every weight in <paramref name="unit"/>, the prices and limits converted
    /// so they mean the same. Converted numbers are rounded to 7 decimals, and one typed with up
    /// to 4 comes back as typed when the unit is switched back; text that does not read as a
    /// number, and a blank, stay as typed.
    /// </summary>
    public ShopRatesEdit ConvertTo(WeightUnit unit, IFormatProvider provider = null)
    {
        if (unit == WeightUnit)
            return this;
        provider ??= CultureInfo.CurrentCulture;
        double Price(double rate, WeightUnit from, WeightUnit to) =>
            WeightUnitHelper.FromPerPound(WeightUnitHelper.ToPerPound(rate, from), to);
        double Limit(double weight, WeightUnit from, WeightUnit to) =>
            WeightUnitHelper.FromPounds(WeightUnitHelper.ToPounds(weight, from), to);
        string Rate(string text) => TryNumber(text, provider, out var rate)
            ? Number(Converted(rate, Price), provider)
            : text;
        double Weight(double weight) => Converted(weight, Limit);

        // Rounded to 7 decimals, or to 4 when that converts back to exactly this value (it was
        // typed in the other unit), so switching there and back gives what was typed.
        double Converted(double value, Func<double, WeightUnit, WeightUnit, double> convert)
        {
            var exact = convert(value, WeightUnit, unit);
            var typed = System.Math.Round(exact, 4);
            return System.Math.Round(convert(typed, unit, WeightUnit), 7) == value ? typed : System.Math.Round(exact, 7);
        }

        return this with
        {
            WeightUnit = unit,
            Machines = Machines.Select(row => row == null ? null : row with { PackingRate = Rate(row.PackingRate) }).ToList(),
            Materials = Materials.Select(row => row == null ? null : row with { Price = Rate(row.Price) }).ToList(),
            TwoPeopleWeight = Weight(TwoPeopleWeight),
            CraneWeight = Weight(CraneWeight),
        };
    }

    // A stored number in the shop's unit, without the last-digit noise of converting it from
    // pounds: 1.5 typed per kilogram reads back as 1.5. Pounds are stored as typed.
    private static double Shown(double value, WeightUnit unit) =>
        unit == WeightUnit.Pounds || !double.IsFinite(value)
            ? value
            : double.Parse(value.ToString("G12", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static MachineRateRow Row(string name, MachineRate rate, bool onFile, WeightUnit unit, IFormatProvider provider) =>
        new(name,
            rate is { HourlyRate: > 0 } ? Number(rate.HourlyRate, provider) : "",
            onFile,
            rate is { PackingPerPound: > 0 } ? Number(Shown(WeightUnitHelper.FromPerPound(rate.PackingPerPound, unit), unit), provider) : "",
            rate?.SetupMinutes is { } setup ? Number(setup, provider) : "");

    // The shortest text that reads back as the same number.
    private static string Number(double value, IFormatProvider provider) => value.ToString(provider);

    /// <summary>
    /// The notice for a machine whose rate still holds an older version's efficiency
    /// (<see cref="MachineRate.StoredEfficiency"/>), which estimates no longer apply, with the
    /// hourly rate it folds into; null when it holds none.
    /// </summary>
    public static string EfficiencyNotice(string machine, MachineRate rate, IFormatProvider provider = null) =>
        rate?.StoredEfficiency is { } efficiency ? EfficiencyNotice(machine, rate.HourlyRate, efficiency, provider) : null;

    /// <summary>
    /// The notices for the rows shown whose machine's stored rate in <paramref name="original"/>
    /// still holds an older version's efficiency, each figured from the rate as typed (what
    /// <see cref="FoldEfficiencies"/> would fold); a machine without a row has none.
    /// </summary>
    public IReadOnlyList<string> EfficiencyNotices(ShopRates original, IFormatProvider provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        var notices = new List<string>();
        foreach (var row in Machines)
        {
            var stored = string.IsNullOrWhiteSpace(row?.Machine) || original == null ? null : original.FindMachine(row.Machine.Trim());
            if (stored?.StoredEfficiency is not { } efficiency)
                continue;
            var hourly = string.IsNullOrWhiteSpace(row.HourlyRate) ? 0
                : TryNumber(row.HourlyRate, provider, out var typed) ? typed : double.NaN;
            notices.Add(EfficiencyNotice(row.Machine.Trim(), hourly, efficiency, provider));
        }
        return notices;
    }

    private static string EfficiencyNotice(string machine, double hourly, double efficiency, IFormatProvider provider)
    {
        provider ??= CultureInfo.CurrentCulture;
        var fold = double.IsFinite(hourly) && hourly > 0
            ? $"({Number(hourly, provider)} / {Number(efficiency, provider)} = {Number(FoldedRate(hourly, efficiency), provider)})"
            : $"(divide the rate by {Number(efficiency, provider)})";
        return $"Shop rates for '{machine}' still hold efficiency {Number(efficiency, provider)}, which estimates no longer "
            + $"apply; fold it into the hourly rate {fold}.";
    }

    /// <summary>An hourly rate with an efficiency folded in: rate / efficiency, to the cent.</summary>
    public static double FoldedRate(double hourlyRate, double efficiency) =>
        System.Math.Round(hourlyRate / efficiency, 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Folds each machine's stored efficiency (<see cref="MachineRate.StoredEfficiency"/> in
    /// <paramref name="original"/>) into its row's hourly rate as typed (<see cref="FoldedRate"/>;
    /// a blank rate stays blank) and gives, in <paramref name="folded"/>, the rates to pass to
    /// <see cref="TryBuild"/> in place of <paramref name="original"/>: the same, without those
    /// efficiencies. A row whose rate does not read keeps its efficiency. Nothing is saved, and
    /// <paramref name="original"/> is not changed.
    /// </summary>
    public ShopRatesEdit FoldEfficiencies(ShopRates original, out ShopRates folded, IFormatProvider provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        original ??= new ShopRates();
        folded = new ShopRates
        {
            Machines = new Dictionary<string, MachineRate>(original.Machines),
            Materials = original.Materials,
            MaterialMarkup = original.MaterialMarkup,
            LaborRate = original.LaborRate,
            SetupMinutes = original.SetupMinutes,
            RemnantCredit = original.RemnantCredit,
            WeightUnit = original.WeightUnit,
            Handling = original.Handling,
            Unknown = original.Unknown,
        };
        var rows = new List<MachineRateRow>(Machines.Count);
        foreach (var row in Machines)
        {
            var stored = string.IsNullOrWhiteSpace(row?.Machine) ? null : original.FindMachine(row.Machine.Trim());
            var hourly = 0.0;
            if (stored?.StoredEfficiency is not { } efficiency
                || !string.IsNullOrWhiteSpace(row.HourlyRate) && (!TryNumber(row.HourlyRate, provider, out hourly) || hourly < 0))
            {
                rows.Add(row);
                continue;
            }
            var key = original.Machines.First(entry => ReferenceEquals(entry.Value, stored)).Key;
            folded.Machines[key] = stored.WithoutEfficiency(stored.HourlyRate);
            rows.Add(hourly > 0 ? row with { HourlyRate = Number(FoldedRate(hourly, efficiency), provider) } : row);
        }
        return this with { Machines = rows };
    }

    /// <summary>
    /// Checks the values and, when they hold, builds the rates to save; <paramref name="errors"/>
    /// lists every problem otherwise. A machine row is saved when the original rates had it or it
    /// sets a rate; blank material rows are skipped. Fields the dialog does not know
    /// (<see cref="ShopRates.Unknown"/> and each machine's <see cref="MachineRate.Unknown"/>, such
    /// as an older version's efficiency) come from <paramref name="original"/>.
    /// </summary>
    public bool TryBuild(ShopRates original, out ShopRates rates, out IReadOnlyList<string> errors,
        IFormatProvider provider = null)
    {
        provider ??= CultureInfo.CurrentCulture;
        var problems = new List<string>();
        rates = new ShopRates { WeightUnit = WeightUnit, Unknown = original?.Unknown };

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
            var packing = 0.0;
            if (!string.IsNullOrWhiteSpace(row.PackingRate) && !TryNumber(row.PackingRate, provider, out packing) || packing < 0)
            {
                problems.Add($"{name}: the packing rate must be a number of zero or more.");
                continue;
            }
            double? setup = null;
            if (!string.IsNullOrWhiteSpace(row.SetupMinutes))
            {
                if (!TryNumber(row.SetupMinutes, provider, out var minutes) || minutes < 0)
                {
                    problems.Add($"{name}: the setup minutes must be blank (the shop default) or a number of zero or more.");
                    continue;
                }
                setup = minutes;
            }
            var stored = original?.FindMachine(name);
            if (stored == null && hourly == 0 && packing == 0 && setup == null)
                continue;
            rates.Machines[name] = new MachineRate
            {
                HourlyRate = hourly,
                PackingPerPound = WeightUnitHelper.ToPerPound(packing, WeightUnit),
                SetupMinutes = setup,
                Unknown = stored?.Unknown,
            };
        }

        var priced = new HashSet<(string, string)>();
        for (var i = 0; i < Materials.Count; i++)
        {
            var row = Materials[i];
            if (row == null || string.IsNullOrWhiteSpace(row.Name) && string.IsNullOrWhiteSpace(row.Grade)
                && string.IsNullOrWhiteSpace(row.Price))
                continue;
            var label = string.IsNullOrWhiteSpace(row.Name) ? $"Material row {i + 1}" : MaterialLabel(row);
            if (string.IsNullOrWhiteSpace(row.Name))
            {
                problems.Add($"{label}: enter the material's name.");
                continue;
            }
            if (!TryNumber(row.Price, provider, out var price) || price < 0)
            {
                problems.Add($"{label}: the price per {WeightUnitHelper.GetLongString(WeightUnit)} must be a number of zero or more.");
                continue;
            }
            if (!priced.Add((SharedListNames.Key(row.Name), SharedListNames.Key(row.Grade ?? ""))))
            {
                problems.Add($"{label} is listed more than once.");
                continue;
            }
            rates.Materials.Add(new MaterialPrice
            {
                Name = row.Name.Trim(),
                Grade = (row.Grade ?? "").Trim(),
                PricePerPound = WeightUnitHelper.ToPerPound(price, WeightUnit),
            });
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
        if (new[] { TwoPeopleWeight, CraneWeight, FlimsyRatio }.Any(m => !double.IsFinite(m) || m < 0))
            problems.Add("Unload limits must be zero (off) or more.");
        else if (TwoPeopleWeight > 0 && CraneWeight > 0 && CraneWeight <= TwoPeopleWeight)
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
            TwoPeoplePounds = WeightUnitHelper.ToPounds(TwoPeopleWeight, WeightUnit),
            CranePounds = WeightUnitHelper.ToPounds(CraneWeight, WeightUnit),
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
