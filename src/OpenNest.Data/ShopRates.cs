using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>Outcome of reading <see cref="ShopRates"/>.</summary>
public enum ShopRatesStatus
{
    /// <summary>Rates were read (invalid fields are dropped individually).</summary>
    Ok,

    /// <summary>No document exists; no rates are set.</summary>
    Missing,

    /// <summary>The document exists but could not be read or parsed; no rates are set.</summary>
    Invalid,
}

/// <summary>One machine's rate in <see cref="ShopRates.Machines"/>.</summary>
public sealed class MachineRate
{
    /// <summary>Money per machine hour; zero when not set.</summary>
    public double HourlyRate { get; set; }

    /// <summary>
    /// Money per pound of finished parts for packing them to ship (skidding and wrapping), as an
    /// outside shop charges it; zero, the default, charges nothing.
    /// </summary>
    public double PackingPerPound { get; set; }

    /// <summary>
    /// Setup minutes per program on this machine, overriding <see cref="ShopRates.SetupMinutes"/>;
    /// null, the default, uses the shop-wide value. Zero charges no setup on this machine.
    /// </summary>
    public double? SetupMinutes { get; set; }

    /// <summary>
    /// Fields of this machine's rate that this version does not read, kept so saving does not drop
    /// them: a newer version's, and the <c>efficiency</c> older versions divided machine time by,
    /// which estimates no longer apply (<see cref="StoredEfficiency"/>).
    /// </summary>
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>The key older versions stored the efficiency under in <see cref="Unknown"/>.</summary>
    public const string EfficiencyKey = "efficiency";

    /// <summary>
    /// The efficiency an older version stored (<see cref="Unknown"/>'s <c>efficiency</c>, any case)
    /// when it would have changed machine money: a finite number above zero other than 1. Null
    /// otherwise, as older versions read anything else as 1. Estimates never apply it.
    /// </summary>
    public double? StoredEfficiency
    {
        get
        {
            foreach (var (key, value) in Unknown ?? new Dictionary<string, JsonElement>())
            {
                if (!string.Equals(key, EfficiencyKey, StringComparison.OrdinalIgnoreCase))
                    continue;
                if (value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var efficiency)
                    && double.IsFinite(efficiency) && efficiency > 0 && efficiency != 1)
                    return efficiency;
            }
            return null;
        }
    }

    /// <summary>
    /// A copy with <paramref name="hourlyRate"/> and without the stored efficiency (every case of
    /// its key); the packing rate, setup minutes and other unknown fields stay.
    /// </summary>
    public MachineRate WithoutEfficiency(double hourlyRate)
    {
        var kept = Unknown?
            .Where(entry => !string.Equals(entry.Key, EfficiencyKey, StringComparison.OrdinalIgnoreCase))
            .ToDictionary(entry => entry.Key, entry => entry.Value);
        return new MachineRate
        {
            HourlyRate = hourlyRate,
            PackingPerPound = PackingPerPound,
            SetupMinutes = SetupMinutes,
            Unknown = kept is { Count: > 0 } ? kept : null,
        };
    }
}

/// <summary>A material's price per pound in <see cref="ShopRates.Materials"/>.</summary>
public sealed class MaterialPrice
{
    public string Name { get; set; } = "";

    /// <summary>The grade this price is for; empty prices every grade of the material without its own.</summary>
    public string Grade { get; set; } = "";

    /// <summary>Money per pound; zero when not set.</summary>
    public double PricePerPound { get; set; }
}

/// <summary>
/// Credit for the drop a sheet leaves (off by default): the sheet's cost times
/// <see cref="SalvageRate"/> times the drop's share of the sheet, for drops with both sides at least
/// <see cref="MinimumDimension"/>. See docs/nest-estimates.md.
/// </summary>
public sealed class RemnantCreditSettings
{
    public bool Enabled { get; set; }

    /// <summary>The fraction of a drop's share of the sheet cost credited back, 0 to 1.</summary>
    public double SalvageRate { get; set; } = 0.5;

    /// <summary>The smallest side, in inches, of a drop worth keeping.</summary>
    public double MinimumDimension { get; set; } = 12;
}

/// <summary>
/// Operator handling charged at <see cref="ShopRates.LaborRate"/>: minutes to load each sheet and to
/// unload each part by its class, and the limits that pick the class (zero is off). See
/// docs/nest-estimates.md.
/// </summary>
public sealed class HandlingSettings
{
    /// <summary>Minutes to load one sheet onto the pallet.</summary>
    public double LoadMinutesPerSheet { get; set; }

    /// <summary>Minutes to unload a part one person lifts off.</summary>
    public double OnePersonMinutes { get; set; }

    /// <summary>Minutes to unload a part that takes two people.</summary>
    public double TwoPeopleMinutes { get; set; }

    /// <summary>Minutes to unload a part with a crane.</summary>
    public double CraneMinutes { get; set; }

    /// <summary>A part heavier than this (pounds) takes two people; zero is off.</summary>
    public double TwoPeoplePounds { get; set; }

    /// <summary>A part heavier than this (pounds) takes a crane; zero is off.</summary>
    public double CranePounds { get; set; }

    /// <summary>
    /// A part whose long side divided by its thickness is above this is long and flimsy and takes
    /// two people however light it is; zero is off.
    /// </summary>
    public double FlimsyRatio { get; set; }
}

/// <summary>
/// The shop's rates that turn a nest estimate into money: per-machine hourly rates, packing
/// rates and setup minutes (keyed by machine name), material prices per pound, the material markup, the labor
/// rate and the handling it pays for, setup minutes per program and the remnant credit. Saved as <c>%APPDATA%\OpenNest\shop-rates.json</c> or, in Database mode, the shared
/// <c>shop-rates</c> document (docs/shared-settings.md). Reading never throws: a missing or
/// unreadable document reads as no rates, and an invalid field is dropped on its own.
/// </summary>
public sealed class ShopRates
{
    public const int CurrentVersion = 1;

    private const string KilogramsValue = "kg";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    /// <summary>Rates by machine name (matched ignoring case and repeated spaces, as <see cref="FindMachine"/>).</summary>
    public Dictionary<string, MachineRate> Machines { get; set; } = new();

    public List<MaterialPrice> Materials { get; set; } = new();

    /// <summary>What material money is multiplied by, above zero; 1 (the default) adds nothing.</summary>
    public double MaterialMarkup { get; set; } = 1.0;

    /// <summary>
    /// Money per labor hour, charged for <see cref="Handling"/>. Zero, which is also what a missing
    /// or invalid stored value reads as, means labor is not charged separately (handling costs nothing).
    /// </summary>
    public double LaborRate { get; set; }

    /// <summary>Setup minutes per program: once per nest, which posts as one program with pallet changes between sheets.</summary>
    public double SetupMinutes { get; set; }

    public RemnantCreditSettings RemnantCredit { get; set; } = new();

    /// <summary>Sheet loading and part unloading, charged at <see cref="LaborRate"/>.</summary>
    public HandlingSettings Handling { get; set; } = new();

    /// <summary>
    /// The unit the shop types and reads weights in (the Shop Rates dialog and estimates). It never
    /// changes the stored numbers: prices, packing rates and weight limits here are always in pounds.
    /// Stored as <c>weightUnit</c> (<c>kg</c>); missing or anything else reads as pounds.
    /// </summary>
    public WeightUnit WeightUnit { get; set; }

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>%APPDATA%\OpenNest\shop-rates.json.</summary>
    public static string DefaultPath => AppDataDirectory.Combine("shop-rates.json");

    /// <summary>
    /// The rate of the machine named <paramref name="machineName"/> (ignoring case and repeated
    /// spaces), or null when there is none.
    /// </summary>
    public MachineRate? FindMachine(string? machineName)
    {
        if (string.IsNullOrWhiteSpace(machineName))
            return null;
        var key = SharedListNames.Key(machineName);
        return Machines.FirstOrDefault(entry => SharedListNames.Key(entry.Key) == key).Value;
    }

    /// <summary>
    /// The price of <paramref name="name"/> in <paramref name="grade"/>: the entry for that grade,
    /// else the material's entry with an empty grade; null when neither has a positive price.
    /// Names and grades match ignoring case and repeated spaces.
    /// </summary>
    public MaterialPrice? FindMaterialPrice(string? name, string? grade)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        var nameKey = SharedListNames.Key(name);
        var priced = Materials.Where(m => m != null && SharedListNames.Key(m.Name) == nameKey && IsPositive(m.PricePerPound)).ToList();
        if (!string.IsNullOrWhiteSpace(grade)
            && priced.FirstOrDefault(m => SharedListNames.Key(m.Grade) == SharedListNames.Key(grade)) is { } exact)
            return exact;
        return priced.FirstOrDefault(m => string.IsNullOrWhiteSpace(m.Grade));
    }

    /// <summary>Reads the file at <paramref name="path"/>; never throws.</summary>
    public static ShopRates Load(string path, out ShopRatesStatus status)
    {
        if (!SettingsFile.TryReadText(path, out var json, out var missing))
        {
            status = missing ? ShopRatesStatus.Missing : ShopRatesStatus.Invalid;
            return new ShopRates();
        }
        return Parse(json, out status);
    }

    /// <summary>
    /// Reads rates from <paramref name="json"/> (a file or the shared copy), never throwing. A
    /// negative or non-finite rate, packing rate, machine setup time, price, labor rate, setup time, handling time or handling limit
    /// is dropped (read as not set);
    /// a markup that is not above zero reads as 1; a machine's fields this version does not read
    /// (an older version's <c>efficiency</c> among them) are kept in <see cref="MachineRate.Unknown"/>,
    /// never applied; a salvage rate outside 0 to 1
    /// reads as 0.5 and a minimum dimension below zero as 12.
    /// </summary>
    public static ShopRates Parse(string? json, out ShopRatesStatus status)
    {
        ShopRatesDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<ShopRatesDto>(json ?? "", JsonOptions);
        }
        catch (Exception ex) when (SettingsFile.IsUnreadableFile(ex))
        {
            status = ShopRatesStatus.Invalid;
            return new ShopRates();
        }
        if (dto is null)
        {
            status = ShopRatesStatus.Invalid;
            return new ShopRates();
        }

        status = ShopRatesStatus.Ok;
        var rates = new ShopRates { Unknown = dto.Unknown is { Count: > 0 } unknown ? unknown : null };
        foreach (var (name, machine) in dto.Machines ?? new())
        {
            if (string.IsNullOrWhiteSpace(name) || machine is null)
                continue;
            rates.Machines[name] = new MachineRate
            {
                HourlyRate = NonNegative(machine.HourlyRate),
                PackingPerPound = NonNegative(machine.PackingPerPound),
                SetupMinutes = machine.SetupMinutes is { } setup && double.IsFinite(setup) && setup >= 0 ? setup : null,
                Unknown = machine.Unknown is { Count: > 0 } kept ? kept : null,
            };
        }
        foreach (var material in dto.Materials ?? new())
        {
            if (material is null || string.IsNullOrWhiteSpace(material.Name))
                continue;
            rates.Materials.Add(new MaterialPrice
            {
                Name = material.Name,
                Grade = material.Grade ?? "",
                PricePerPound = NonNegative(material.PricePerPound),
            });
        }
        if (dto.MaterialMarkup is { } markup && IsPositive(markup))
            rates.MaterialMarkup = markup;
        rates.LaborRate = NonNegative(dto.LaborRate);
        rates.WeightUnit = string.Equals(dto.WeightUnit?.Trim(), KilogramsValue, StringComparison.OrdinalIgnoreCase)
            ? WeightUnit.Kilograms
            : WeightUnit.Pounds;
        rates.SetupMinutes = NonNegative(dto.SetupMinutes);
        if (dto.RemnantCredit is { } credit)
        {
            rates.RemnantCredit.Enabled = credit.Enabled == true;
            if (credit.SalvageRate is { } salvage && double.IsFinite(salvage) && salvage is >= 0 and <= 1)
                rates.RemnantCredit.SalvageRate = salvage;
            if (credit.MinimumDimension is { } minimum && double.IsFinite(minimum) && minimum >= 0)
                rates.RemnantCredit.MinimumDimension = minimum;
        }
        if (dto.Handling is { } handling)
        {
            rates.Handling = new HandlingSettings
            {
                LoadMinutesPerSheet = NonNegative(handling.LoadMinutesPerSheet),
                OnePersonMinutes = NonNegative(handling.OnePersonMinutes),
                TwoPeopleMinutes = NonNegative(handling.TwoPeopleMinutes),
                CraneMinutes = NonNegative(handling.CraneMinutes),
                TwoPeoplePounds = NonNegative(handling.TwoPeoplePounds),
                CranePounds = NonNegative(handling.CranePounds),
                FlimsyRatio = NonNegative(handling.FlimsyRatio),
            };
        }
        return rates;
    }

    /// <summary>Writes the file (creating the parent directory), as <see cref="NestDefaults.Save"/> does.</summary>
    public void Save(string path, int maxRetries = 3) => SettingsFile.Write(path, ToJson(), maxRetries);

    /// <summary>The rates as <see cref="Save"/> writes them, for the shared copy.</summary>
    public string ToJson()
    {
        var dto = new ShopRatesDto
        {
            Version = CurrentVersion,
            Machines = Machines
                .Where(entry => !string.IsNullOrWhiteSpace(entry.Key) && entry.Value != null)
                .ToDictionary(entry => entry.Key, entry => (MachineRateDto?)new MachineRateDto
                {
                    HourlyRate = entry.Value.HourlyRate,
                    PackingPerPound = entry.Value.PackingPerPound,
                    SetupMinutes = entry.Value.SetupMinutes is { } setup && double.IsFinite(setup) && setup >= 0 ? setup : null,
                    Unknown = entry.Value.Unknown,
                }),
            Materials = Materials
                .Where(m => m != null)
                .Select(m => (MaterialPriceDto?)new MaterialPriceDto { Name = m.Name ?? "", Grade = m.Grade ?? "", PricePerPound = m.PricePerPound })
                .ToList(),
            MaterialMarkup = MaterialMarkup,
            LaborRate = LaborRate,
            SetupMinutes = SetupMinutes,
            RemnantCredit = new RemnantCreditDto
            {
                Enabled = RemnantCredit?.Enabled ?? false,
                SalvageRate = RemnantCredit?.SalvageRate ?? 0.5,
                MinimumDimension = RemnantCredit?.MinimumDimension ?? 12,
            },
            Handling = Handling is { } handling
                ? new HandlingDto
                {
                    LoadMinutesPerSheet = handling.LoadMinutesPerSheet,
                    OnePersonMinutes = handling.OnePersonMinutes,
                    TwoPeopleMinutes = handling.TwoPeopleMinutes,
                    CraneMinutes = handling.CraneMinutes,
                    TwoPeoplePounds = handling.TwoPeoplePounds,
                    CranePounds = handling.CranePounds,
                    FlimsyRatio = handling.FlimsyRatio,
                }
                : new HandlingDto(),
            WeightUnit = WeightUnit == WeightUnit.Kilograms ? KilogramsValue : null,
            Unknown = Unknown,
        };
        return JsonSerializer.Serialize(dto, JsonOptions);
    }

    private static bool IsPositive(double value) => double.IsFinite(value) && value > 0;

    private static double NonNegative(double? value) =>
        value is { } number && double.IsFinite(number) && number >= 0 ? number : 0;

    /// <summary>
    /// Wire format. Every field is nullable so a partial document reads field by field; unknown
    /// fields (a newer version's) are kept.
    /// </summary>
    private sealed record ShopRatesDto
    {
        public int? Version { get; init; } = CurrentVersion;
        public Dictionary<string, MachineRateDto?>? Machines { get; init; }
        public List<MaterialPriceDto?>? Materials { get; init; }
        public double? MaterialMarkup { get; init; }
        public double? LaborRate { get; init; }
        public double? SetupMinutes { get; init; }
        public RemnantCreditDto? RemnantCredit { get; init; }
        public HandlingDto? Handling { get; init; }

        // Written only for kilograms, so a shop on pounds keeps the same document.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? WeightUnit { get; init; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; init; }
    }

    private sealed record MachineRateDto
    {
        public double? HourlyRate { get; init; }
        public double? PackingPerPound { get; init; }

        // Written only when the machine overrides the shop-wide setup minutes.
        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public double? SetupMinutes { get; init; }

        [JsonExtensionData]
        public Dictionary<string, JsonElement>? Unknown { get; init; }
    }

    private sealed record MaterialPriceDto
    {
        public string? Name { get; init; }
        public string? Grade { get; init; }
        public double? PricePerPound { get; init; }
    }

    private sealed record HandlingDto
    {
        public double? LoadMinutesPerSheet { get; init; }
        public double? OnePersonMinutes { get; init; }
        public double? TwoPeopleMinutes { get; init; }
        public double? CraneMinutes { get; init; }
        public double? TwoPeoplePounds { get; init; }
        public double? CranePounds { get; init; }
        public double? FlimsyRatio { get; init; }
    }

    private sealed record RemnantCreditDto
    {
        public bool? Enabled { get; init; }
        public double? SalvageRate { get; init; }
        public double? MinimumDimension { get; init; }
    }
}
