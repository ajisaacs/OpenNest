using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The Profiles table of a machine thickness (<see cref="ThicknessConfig.Profiles"/>): one row per
/// lens, nozzle and gas, the first the default. Cells show and take each profile's values as
/// text; a blank number cell is not set, so the thickness's own value is used.
/// </summary>
public static class CutProfileTable
{
    private const double MaximumKerf = 10;

    /// <summary>The table's columns, in order.</summary>
    public enum Column
    {
        Gas,
        Lens,
        Nozzle,
        Kerf,
        Feed,
        HoleFeed,
        Pierce,
        Library,
        Leads,
    }

    /// <summary>Whether <paramref name="column"/> only shows a value edited elsewhere (<see cref="SetLeads"/>).</summary>
    public static bool IsReadOnly(Column column) => column == Column.Leads;

    /// <summary>
    /// A column's header, with <paramref name="lengthUnit"/> ("in") and
    /// <paramref name="rateUnit"/> ("in/min").
    /// </summary>
    public static string Header(Column column, string lengthUnit, string rateUnit) => column switch
    {
        Column.Gas => "Gas",
        Column.Lens => "Lens",
        Column.Nozzle => "Nozzle",
        Column.Kerf => $"Kerf ({lengthUnit})",
        Column.Feed => $"Feed ({rateUnit})",
        Column.HoleFeed => $"Hole feed ({rateUnit})",
        Column.Pierce => "Pierce (s)",
        Column.Library => "Library",
        Column.Leads => "Leads",
        _ => throw new ArgumentOutOfRangeException(nameof(column)),
    };

    /// <summary>The text of <paramref name="profile"/>'s <paramref name="column"/> cell.</summary>
    public static string Text(CutProfileConfig profile, Column column)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return column switch
        {
            Column.Gas => profile.AssistGas,
            Column.Lens => profile.Lens,
            Column.Nozzle => profile.Nozzle,
            Column.Kerf => Number(profile.Kerf),
            Column.Feed => Number(profile.Feedrate),
            Column.HoleFeed => Number(profile.HoleFeedrate),
            Column.Pierce => Number(profile.PierceSeconds),
            Column.Library => profile.Library,
            Column.Leads => profile.Leads == null ? "" : "Own",
            _ => throw new ArgumentOutOfRangeException(nameof(column)),
        };
    }

    /// <summary>
    /// Stores <paramref name="text"/> in <paramref name="profile"/>'s <paramref name="column"/>;
    /// returns why it was refused (the value stays as it was), or null when stored.
    /// </summary>
    public static string Set(CutProfileConfig profile, Column column, string text)
    {
        ArgumentNullException.ThrowIfNull(profile);
        text = text?.Trim() ?? "";
        switch (column)
        {
            case Column.Gas:
                profile.AssistGas = text;
                return null;
            case Column.Lens:
                profile.Lens = text;
                return null;
            case Column.Nozzle:
                profile.Nozzle = text;
                return null;
            case Column.Library:
                profile.Library = text;
                return null;
            case Column.Kerf:
                return Store(text, 0, MaximumKerf, value => profile.Kerf = value);
            case Column.Feed:
                return StoreRate(text, value => profile.Feedrate = value);
            case Column.HoleFeed:
                return StoreRate(text, value => profile.HoleFeedrate = value);
            case Column.Pierce:
                return Store(text, 0, (double)CutTimeEntry.ProcessMaximumPierce,
                    value => profile.PierceSeconds = value);
            default:
                throw new ArgumentOutOfRangeException(nameof(column));
        }
    }

    /// <summary>
    /// A thickness holding the leads and kerf nests cut with <paramref name="profile"/> get on
    /// <paramref name="thickness"/>, for editing them: a copy, so nothing changes until
    /// <see cref="SetLeads"/>.
    /// </summary>
    public static ThicknessConfig LeadsForEditing(CutProfileConfig profile, ThicknessConfig thickness)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(thickness);
        var leads = (profile.Leads ?? LeadSetConfig.Of(thickness)).Copy();
        return new ThicknessConfig
        {
            Value = thickness.Value,
            Name = thickness.Name,
            Kerf = profile.Kerf ?? thickness.Kerf,
            LeadIn = leads.LeadIn,
            LeadOut = leads.LeadOut,
            InsideLeadIn = leads.InsideLeadIn,
            InsideLeadOut = leads.InsideLeadOut,
        };
    }

    /// <summary>
    /// Gives <paramref name="profile"/> the leads of <paramref name="edited"/> as its own, or the
    /// thickness's again when that is null.
    /// </summary>
    public static void SetLeads(CutProfileConfig profile, ThicknessConfig edited)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (edited == null)
        {
            profile.Leads = null;
            return;
        }
        var leads = LeadSetConfig.Of(edited).Copy();
        leads.Unknown = profile.Leads?.Unknown;
        profile.Leads = leads;
    }

    /// <summary>
    /// What is wrong with the table: rows no nest can pick, because they name no gas, lens or
    /// nozzle or repeat an earlier row's. Null when every row can be picked.
    /// </summary>
    public static string Problem(IReadOnlyList<CutProfileConfig> profiles)
    {
        if (profiles == null)
            return null;
        var problems = new List<string>();
        var first = new Dictionary<string, int>();
        for (var i = 0; i < profiles.Count; i++)
        {
            var key = profiles[i].Key;
            if (key.Length == 0)
                problems.Add($"Row {i + 1} names no gas, lens or nozzle, so no nest can pick it.");
            else if (first.TryGetValue(key, out var earlier))
                problems.Add($"Row {i + 1} has the same gas, lens and nozzle as row {earlier + 1}; "
                    + $"nests get row {earlier + 1}.");
            else
                first[key] = i;
        }
        return problems.Count == 0 ? null : string.Join(" ", problems);
    }

    /// <summary>
    /// The list to store: null when it holds no rows, so a thickness without profiles saves as
    /// before.
    /// </summary>
    public static List<CutProfileConfig> ToStore(IEnumerable<CutProfileConfig> rows)
    {
        var list = rows?.Where(row => row != null).ToList() ?? [];
        return list.Count == 0 ? null : list;
    }

    private static string Number(double? value) => value?.ToString(CultureInfo.CurrentCulture) ?? "";

    private static string StoreRate(string text, Action<double?> set) =>
        Store(text, (double)CutTimeEntry.MinimumRate, (double)CutTimeEntry.MaximumRate, set);

    private static string Store(string text, double minimum, double maximum, Action<double?> set)
    {
        if (text.Length == 0)
        {
            set(null);
            return null;
        }
        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
            || !double.IsFinite(value) || value < minimum || value > maximum)
            return $"Enter a number from {minimum.ToString(CultureInfo.CurrentCulture)} to "
                + $"{maximum.ToString(CultureInfo.CurrentCulture)}, or leave it blank to use the "
                + "thickness's own.";
        set(value);
        return null;
    }
}
