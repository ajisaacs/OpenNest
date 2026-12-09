using System;
using System.Collections.Generic;
using System.Globalization;
using OpenNest.Data;
using OpenNest.Estimating;

namespace OpenNest.Desktop.Estimating;

/// <summary>The three choices of a plate's Charge full sheet box, for <see cref="Plate.ChargeFullSheet"/>.</summary>
public enum ChargeFullSheetChoice
{
    /// <summary>Not set: <see cref="NestEstimator.ChargesFullSheet"/> decides from the stocked sizes.</summary>
    Automatic,

    Yes,

    No,
}

/// <summary>
/// The wording and parsing of money in the plate and nest dialogs and the cost estimate: unknown
/// money is a dash, never zero; a sheet cost box left blank means automatic. Numbers are in the
/// given culture (the current one by default). See docs/nest-estimates.md.
/// </summary>
public static class MoneyText
{
    /// <summary>What unknown money shows as: a dash, so it never reads as free.</summary>
    public const string Unknown = "—";

    /// <summary>Money as currency with two decimals, or <see cref="Unknown"/> for null or a value that is not finite.</summary>
    public static string Format(double? money, IFormatProvider provider = null) =>
        money is { } value && double.IsFinite(value)
            ? value.ToString("C2", provider ?? CultureInfo.CurrentCulture)
            : Unknown;

    /// <summary>
    /// Reads a sheet cost typed in a box: blank is null (automatic); otherwise a finite number of
    /// zero or more, a currency symbol and group separators allowed. False for anything else.
    /// </summary>
    public static bool TryParseCost(string text, out double? cost, IFormatProvider provider = null)
    {
        cost = null;
        if (string.IsNullOrWhiteSpace(text))
            return true;
        if (!double.TryParse(text.Trim(), NumberStyles.Currency, provider ?? CultureInfo.CurrentCulture, out var value)
            || !double.IsFinite(value) || value < 0)
            return false;
        cost = value;
        return true;
    }

    /// <summary>
    /// A cost for a box: empty for null, else the shortest text that reads back as the same
    /// number, so opening and closing a dialog never changes a stored cost.
    /// </summary>
    public static string FormatCost(double? cost, IFormatProvider provider = null) =>
        cost is { } value ? value.ToString(provider ?? CultureInfo.CurrentCulture) : "";
}

/// <summary>
/// What a plate's cost boxes show beside the values typed: what Automatic resolves to now and the
/// sheet cost an estimate would use while the cost is blank. Built from the nest, its machine, the
/// shop rates and the catalogs' materials, which the caller reads; never changes the nest.
/// </summary>
public sealed class PlateCostContext
{
    public PlateCostContext(Nest nest, MachineConfig machine, ShopRates rates, IEnumerable<MaterialConfig> materials = null)
    {
        Nest = nest ?? throw new ArgumentNullException(nameof(nest));
        Machine = machine;
        Rates = rates ?? new ShopRates();
        Materials = materials;
    }

    /// <summary>
    /// The context from <paramref name="settings"/> as a dialog on the UI thread reads them: the
    /// nest's saved machine, the shop rates and the saved machines' materials, each from the shared
    /// copy as last read (never waiting on the nest server) or this PC's files. Writes nothing: no
    /// machine is seeded, no settings folder or cache file is created.
    /// </summary>
    public static PlateCostContext FromSavedSettings(Nest nest, MachineSettingsSource settings)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(settings);
        return new PlateCostContext(nest,
            settings.FindSavedMachine(nest.Machine, cachedOnly: true),
            settings.LoadShopRates(out _, cachedOnly: true),
            settings.LoadSavedMaterials(cachedOnly: true));
    }

    public Nest Nest { get; }

    public MachineConfig Machine { get; }

    public ShopRates Rates { get; }

    public IEnumerable<MaterialConfig> Materials { get; }

    /// <summary>
    /// The cost a sheet of <paramref name="plate"/>'s size and outline takes with no cost of its
    /// own (<see cref="NestEstimator.SheetCostFor"/>); the plate's own cost is ignored.
    /// </summary>
    public SheetCost AutomaticCost(Plate plate) =>
        NestEstimator.SheetCostFor(Nest, Scratch(plate), Rates, Machine, Materials);

    /// <summary>Whether <paramref name="plate"/>'s size is a stocked sheet (<see cref="NestEstimator.IsStockedSheet"/>).</summary>
    public bool? IsStocked(Plate plate) => NestEstimator.IsStockedSheet(Nest, Scratch(plate), Machine);

    // The plate's size and outline without its cost, so the automatic value is what shows.
    private static Plate Scratch(Plate plate)
    {
        ArgumentNullException.ThrowIfNull(plate);
        var scratch = new Plate(plate.Size);
        if (plate.Outline != null)
            scratch.Outline = plate.Outline;
        return scratch;
    }
}

/// <summary>The wording of a plate's sheet cost and Charge full sheet choices.</summary>
public static class SheetCostText
{
    /// <summary>The choice for a stored <see cref="Plate.ChargeFullSheet"/>.</summary>
    public static ChargeFullSheetChoice ChoiceOf(bool? chargeFullSheet) => chargeFullSheet switch
    {
        true => ChargeFullSheetChoice.Yes,
        false => ChargeFullSheetChoice.No,
        null => ChargeFullSheetChoice.Automatic,
    };

    /// <summary>The <see cref="Plate.ChargeFullSheet"/> value a choice stores.</summary>
    public static bool? ValueOf(ChargeFullSheetChoice choice) => choice switch
    {
        ChargeFullSheetChoice.Yes => true,
        ChargeFullSheetChoice.No => false,
        _ => null,
    };

    /// <summary>
    /// The Automatic item, with what it resolves to now from <paramref name="stocked"/>
    /// (<see cref="NestEstimator.IsStockedSheet"/>), or plain when there is nothing to judge from.
    /// </summary>
    public static string AutomaticItem(bool? stocked, bool known = true)
    {
        if (!known)
            return "Automatic";
        return stocked switch
        {
            false => "Automatic (now Yes: not a stocked sheet)",
            true => "Automatic (now No: a stocked sheet)",
            null => "Automatic (now No: no Plate Sizes to judge from)",
        };
    }

    /// <summary>The Charge full sheet items in <see cref="ChargeFullSheetChoice"/> order.</summary>
    public static IReadOnlyList<string> ChargeFullSheetItems(bool? stocked, bool known = true) =>
        new[] { AutomaticItem(stocked, known), "Yes", "No" };

    /// <summary>Where a sheet cost came from, in a few words.</summary>
    public static string BasisText(SheetCostBasis basis) => basis switch
    {
        SheetCostBasis.PlateCost => "plate cost",
        SheetCostBasis.NestDefault => "nest default",
        SheetCostBasis.Weight => "by weight",
        _ => "none",
    };

    /// <summary>
    /// What a blank sheet cost box gives now: the automatic cost and its basis, or that there is
    /// none (no default for the size and no price per pound with a density).
    /// </summary>
    public static string BlankCostText(SheetCost automatic, IFormatProvider provider = null) =>
        automatic is { Amount: { } amount } && automatic.Basis != SheetCostBasis.None
            ? $"Blank uses {MoneyText.Format(amount, provider)} ({BasisText(automatic.Basis)})"
            : "Blank: no sheet cost (no nest default for this size or price per pound)";
}
