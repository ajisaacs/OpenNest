using System;
using System.Collections.Generic;
using System.Globalization;
using OpenNest.Estimating;

namespace OpenNest.CNC.Reading;

/// <summary>
/// Estimated cut time of two posted programs, both from nests <see cref="PostedNestBuilder"/>
/// rebuilds and one set of feeds, so the two differ only by what the programs cut. Absolute times
/// are only as good as the feeds; the difference between the two is the point.
/// </summary>
public static class PostedProgramEstimates
{
    /// <summary>Rows for <see cref="PostedProgramComparisonReport.ToText"/>: total time and its main parts.</summary>
    public static IReadOnlyList<(string Label, string A, string B)> Rows(PostedProgram a, PostedProgram b,
        CutParameters feeds)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        ArgumentNullException.ThrowIfNull(feeds);

        var timeA = Estimate(a, feeds);
        var timeB = Estimate(b, feeds);
        var rate = feeds.Units == Units.Millimeters ? "mm/s" : "in/min";
        var label = $"at {feeds.Feedrate.ToString(CultureInfo.InvariantCulture)} cut / "
            + $"{feeds.RapidTravelRate.ToString(CultureInfo.InvariantCulture)} rapid {rate}, "
            + $"{feeds.PierceTime.TotalSeconds.ToString(CultureInfo.InvariantCulture)} s pierce";
        return new[]
        {
            ($"Estimated time ({label})", Format(timeA?.Total), Format(timeB?.Total)),
            ("  cutting", Format(timeA?.Cutting), Format(timeB?.Cutting)),
            ("  leads", Format(timeA?.Leads), Format(timeB?.Leads)),
            ("  piercing", Format(timeA?.Pierce), Format(timeB?.Pierce)),
            ("  travel", Format(timeA?.Travel), Format(timeB?.Travel)),
        };
    }

    private sealed record Times(TimeSpan Total, TimeSpan Cutting, TimeSpan Leads, TimeSpan Pierce, TimeSpan Travel);

    private static Times Estimate(PostedProgram program, CutParameters feeds)
    {
        try
        {
            var nest = PostedNestBuilder.Build(program).Nest;
            // Feeds are inches per minute in an inch nest and millimeters per second in a millimeter
            // one, so they are converted to each program's units: both run at the same real speed.
            var scale = RateScale(feeds.Units, nest.Units);
            var parameters = new CutParameters
            {
                Feedrate = feeds.Feedrate * scale,
                RapidTravelRate = feeds.RapidTravelRate * scale,
                PierceTime = feeds.PierceTime,
                HeadRaiseTime = feeds.HeadRaiseTime,
                HoleFeedrate = feeds.HoleFeedrate * scale,
                EtchFeedrate = feeds.EtchFeedrate * scale,
                // Acceleration limits are in the feeds' own units; across units, every move runs at full speed.
                Motion = feeds.Units == nest.Units ? feeds.Motion : null,
                Units = nest.Units,
            };
            var total = CutTimeAnalysis.ForNest(nest, parameters).Total;
            return new Times(total.Total, total.OutsideCut + total.HoleCut, total.Leads,
                total.Pierce, total.AllTravel);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>What a feed in <paramref name="from"/> units is multiplied by to give the same speed in <paramref name="to"/> units.</summary>
    private static double RateScale(Units from, Units to)
    {
        const double millimetersPerInch = 25.4;
        if (from == to)
            return 1;
        return to == Units.Millimeters
            ? millimetersPerInch / 60 // in/min to mm/s
            : 60 / millimetersPerInch; // mm/s to in/min
    }

    private static string Format(TimeSpan? time) => time is { } value
        ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
        : "n/a";
}
