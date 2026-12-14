using System;
using System.Collections.Generic;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The cut-time settings last used in Calculate Cut Time or the simulator, under the names and
/// types the WinForms app stores: LastFeedrate, LastHoleFeedrate, LastRapidFeedrate and
/// LastPierceTime (seconds) as decimals and CutTimeSkipEtch as "True"/"False". The acceleration is
/// never saved here: it is the nest's machine's (<see cref="ToCutParameters(Nest, MachineConfig)"/>).
/// </summary>
public sealed record SavedCutTimeSettings(
    decimal Feedrate,
    decimal HoleFeedrate,
    decimal RapidFeedrate,
    decimal PierceSeconds,
    bool SkipEtch)
{
    public const string FeedrateName = "LastFeedrate";
    public const string HoleFeedrateName = "LastHoleFeedrate";
    public const string RapidFeedrateName = "LastRapidFeedrate";
    public const string PierceTimeName = "LastPierceTime";
    public const string SkipEtchName = "CutTimeSkipEtch";

    /// <summary>The WinForms setting defaults, what a user who never saved has.</summary>
    public static SavedCutTimeSettings Unsaved { get; } = new(1, 0, 1, 0, true);

    /// <summary>
    /// Feed 1, rapid 1 and no pierce time are the never-saved defaults; estimating with them
    /// would crawl.
    /// </summary>
    public bool IsUnset => Feedrate == 1 && RapidFeedrate == 1 && PierceSeconds == 0;

    /// <summary>The saved values; a missing or unreadable one is its WinForms default.</summary>
    public static SavedCutTimeSettings Read(IReadOnlyDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var unsaved = Unsaved;
        return new SavedCutTimeSettings(
            UserSettingText.ReadDecimal(settings, FeedrateName, unsaved.Feedrate),
            UserSettingText.ReadDecimal(settings, HoleFeedrateName, unsaved.HoleFeedrate),
            UserSettingText.ReadDecimal(settings, RapidFeedrateName, unsaved.RapidFeedrate),
            UserSettingText.ReadDecimal(settings, PierceTimeName, unsaved.PierceSeconds),
            UserSettingText.ReadBool(settings, SkipEtchName, unsaved.SkipEtch));
    }

    /// <summary>Stores every value in the WinForms format.</summary>
    public void WriteTo(IDictionary<string, string> settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings[FeedrateName] = UserSettingText.Format(Feedrate);
        settings[HoleFeedrateName] = UserSettingText.Format(HoleFeedrate);
        settings[RapidFeedrateName] = UserSettingText.Format(RapidFeedrate);
        settings[PierceTimeName] = UserSettingText.Format(PierceSeconds);
        settings[SkipEtchName] = UserSettingText.Format(SkipEtch);
    }

    /// <summary>
    /// The saved feed, hole feed, rapid, pierce and etch choice in <paramref name="units"/>, with
    /// <paramref name="machine"/>'s acceleration (null for full speed), and its rapid speed and head
    /// raise time when it sets them. Never-saved settings fall back to <see cref="CutParameters.Default"/>; no hole feed
    /// uses the feed.
    /// </summary>
    public CutParameters ToCutParameters(Units units, MachineConfig machine)
    {
        var unset = IsUnset;
        var defaults = CutParameters.Default;
        var feed = unset ? defaults.Feedrate : (double)Feedrate;

        return new CutParameters
        {
            Feedrate = feed,
            HoleFeedrate = HoleFeedrate > 0 ? (double)HoleFeedrate : feed,
            RapidTravelRate = CutTimeEntry.Rapid(machine, units)
                ?? (unset ? defaults.RapidTravelRate : (double)RapidFeedrate),
            PierceTime = unset ? defaults.PierceTime : TimeSpan.FromSeconds((double)PierceSeconds),
            SkipScribe = SkipEtch,
            Units = units,
            Motion = CutTimeEntry.Motion(machine, units),
            HeadRaiseTime = CutTimeEntry.HeadRaise(machine),
        };
    }

    /// <summary>
    /// As <see cref="ToCutParameters(Units, MachineConfig)"/>, with every rate
    /// <paramref name="process"/> (the nest's thickness, in <paramref name="units"/>) sets in
    /// place of the saved one; a null process gives exactly the saved parameters.
    /// </summary>
    public CutParameters ToCutParameters(Units units, MachineConfig machine, CutTimeProcess process)
    {
        var parameters = ToCutParameters(units, machine);
        return process == null ? parameters : process.Apply(parameters);
    }

    /// <summary>
    /// What times <paramref name="nest"/>: the saved values with the acceleration, rapid speed and process
    /// rates of <paramref name="machine"/>, the nest's own machine (null when it has none on file: full
    /// speed and the saved rates).
    /// </summary>
    public CutParameters ToCutParameters(Nest nest, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return ToCutParameters(nest.Units, machine, CutTimeProcess.For(machine, nest));
    }

    /// <summary>
    /// These settings with what to remember of <paramref name="entered"/>, the values a
    /// cut-time window closed with: everything but the feed, hole feed and pierce time
    /// <paramref name="process"/> filled the boxes with, and the rapid when
    /// <paramref name="machine"/> sets it, which keep their saved values (the built-in defaults when
    /// none were saved), edited or not.
    /// </summary>
    public SavedCutTimeSettings Remember(CutParameters entered, CutTimeProcess process, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(entered);
        var updated = With(entered);
        var machineSetsRapid = CutTimeEntry.Rapid(machine, entered.Units) != null;
        if (process == null && !machineSetsRapid)
            return updated;
        var kept = IsUnset ? With(ToCutParameters(entered.Units, null)) : this;
        return updated with
        {
            Feedrate = process?.SuppliesFeed == true ? kept.Feedrate : updated.Feedrate,
            HoleFeedrate = process?.SuppliesHoleFeed == true ? kept.HoleFeedrate : updated.HoleFeedrate,
            RapidFeedrate = machineSetsRapid ? kept.RapidFeedrate : updated.RapidFeedrate,
            PierceSeconds = process?.SuppliesPierce == true ? kept.PierceSeconds : updated.PierceSeconds,
        };
    }

    /// <summary>These settings with the feeds, pierce and etch choice of <paramref name="parameters"/>.</summary>
    public SavedCutTimeSettings With(CutParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return this with
        {
            Feedrate = (decimal)parameters.Feedrate,
            HoleFeedrate = (decimal)(parameters.HoleFeedrate ?? 0),
            RapidFeedrate = (decimal)parameters.RapidTravelRate,
            PierceSeconds = (decimal)parameters.PierceTime.TotalSeconds,
            SkipEtch = parameters.SkipScribe,
        };
    }
}
