using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Estimating;

namespace OpenNest.Forms
{
    /// <summary>One line of a cut-time table: its cells in column order, and whether it is a total.</summary>
    public sealed record CutTimeRow(IReadOnlyList<string> Cells, bool IsTotal = false);

    /// <summary>
    /// What Calculate Cut Time shows for a plate or a nest, worded as the WinForms timing window:
    /// the time from <see cref="Timing.CalculateTime(Plate, CutParameters)"/> (the simulation
    /// with acceleration, plus clamp removal, over the quantity) and the distances and counts from
    /// <see cref="Timing.GetTimingInfo(Plate)"/>, and where the time goes, by kind of motion, per
    /// plate and per part (<see cref="CutTimeAnalysis"/>). Numbers are in the current culture.
    /// </summary>
    public sealed class CutTimeReport
    {
        private CutTimeReport(Units units, CutParameters parameters, TimingInfo info, CutTimeAnalysis analysis)
        {
            Units = units;
            Parameters = parameters;
            Info = info;
            Analysis = analysis;
            CutTime = analysis.Total.Total;
        }

        /// <summary>The time by kind of motion, per plate and per part.</summary>
        public CutTimeAnalysis Analysis { get; }

        public Units Units { get; }

        public CutParameters Parameters { get; }

        public TimingInfo Info { get; }

        public TimeSpan CutTime { get; }

        /// <summary>
        /// Plate &gt; Calculate Cut Time: <paramref name="plate"/> in its nest's <paramref name="units"/>,
        /// numbered <paramref name="plateNumber"/> (from 1) in the tables.
        /// </summary>
        public static CutTimeReport ForPlate(Plate plate, CutParameters parameters, Units units, int plateNumber = 1)
        {
            ArgumentNullException.ThrowIfNull(plate);
            ArgumentNullException.ThrowIfNull(parameters);
            return new CutTimeReport(units, parameters, Timing.GetTimingInfo(plate),
                CutTimeAnalysis.ForPlate(plate, parameters, System.Math.Max(1, plateNumber)));
        }

        /// <summary>Nest &gt; Calculate Cut Time: every plate of <paramref name="nest"/>.</summary>
        public static CutTimeReport ForNest(Nest nest, CutParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(parameters);
            return new CutTimeReport(nest.Units, parameters, Timing.GetTimingInfo(nest),
                CutTimeAnalysis.ForNest(nest, parameters));
        }

        public string CutTimeText => FormatTime(CutTime);

        public string CutDistanceText => DistanceText(Info.CutDistance, Units);

        public string RapidDistanceText => DistanceText(Info.TravelDistance, Units);

        public string PierceCountText => Info.PierceCount.ToString();

        public string IntersectionCountText => Info.IntersectionCount.ToString();

        /// <summary>The outside feed, as the timing window's "Feedrate".</summary>
        public string FeedrateText => RateText(Parameters.Feedrate, Units);

        public string RapidText => RateText(Parameters.RapidTravelRate, Units);

        public string PierceTimeText => FormatTime(Parameters.PierceTime);

        /// <summary>The columns of <see cref="BreakdownRows"/>.</summary>
        public static IReadOnlyList<string> BreakdownColumns { get; } = new[] { "Activity", "Time", "Share", "Distance / count" };

        /// <summary>
        /// The whole time by kind of motion, over every sheet: outside and hole cutting, leads,
        /// pierces, etching, travel, head-raised travel and clamp removal, then the total, and last
        /// the acceleration and corner time already inside the motion lines.
        /// </summary>
        public IReadOnlyList<CutTimeRow> BreakdownRows => BreakdownRowsFor(Analysis.Total, Units);

        /// <summary>
        /// <see cref="BreakdownRows"/> for any <paramref name="t"/>, such as a cost estimate's, with
        /// distances in <paramref name="units"/>.
        /// </summary>
        public static IReadOnlyList<CutTimeRow> BreakdownRowsFor(CutTimeTotals t, Units units)
        {
            ArgumentNullException.ThrowIfNull(t);
            var total = t.Total;
            string Length(double length) => LengthText(length, units);
            CutTimeRow Line(string name, TimeSpan time, string amount) =>
                new(new[] { name, DetailTime(time), Share(time, total), amount });
            return new[]
            {
                Line("Cut, outside", t.OutsideCut, Length(t.OutsideCutLength)),
                Line("Cut, holes", t.HoleCut, Length(t.HoleCutLength)),
                Line("Lead-ins and lead-outs", t.Leads, Length(t.LeadLength)),
                Line("Pierce", t.Pierce, Count(t.PierceCount, "pierce")),
                Line("Etch", t.Etch, Length(t.EtchLength)),
                Line("Travel (rapid)", t.Travel, Length(t.TravelLength)),
                Line("Travel, head raised", t.HeadRaisedTravel,
                    t.HeadRaiseCount == 0 ? Count(0, "raise") : $"{Count(t.HeadRaiseCount, "raise")}, {Length(t.HeadRaisedTravelLength)}"),
                Line("Clamp removal", t.Clamps, string.Empty),
                new CutTimeRow(new[] { "Total", DetailTime(total), Share(total, total), string.Empty }, IsTotal: true),
                Line("Of which acceleration and corners", t.AccelerationLoss, string.Empty),
            };
        }

        /// <summary>The columns of <see cref="PlateRows"/>.</summary>
        public static IReadOnlyList<string> PlateColumns { get; } = new[]
        {
            "Plate", "Qty", "Parts", "Cut", "Pierce", "Etch", "Travel", "Head raised", "Clamps", "Per sheet", "Total", "Share",
        };

        /// <summary>
        /// One line per plate that has parts or time: one sheet's time by kind, then over its
        /// quantity and its share of the whole. With more than one plate a total line follows,
        /// giving only the sheets and the whole time (the Breakdown rows split it by kind).
        /// </summary>
        public IReadOnlyList<CutTimeRow> PlateRows
        {
            get
            {
                var total = Analysis.Total.Total;
                var plates = Analysis.Plates.Where(p => p.Parts.Count > 0 || p.Total.Total > TimeSpan.Zero).ToList();
                var rows = plates.Select(p => new CutTimeRow(new[]
                {
                    p.PlateNumber.ToString(CultureInfo.CurrentCulture),
                    p.Quantity.ToString(CultureInfo.CurrentCulture),
                    p.Parts.Count(part => !part.IsCutOff).ToString(CultureInfo.CurrentCulture),
                    DetailTime(p.PerSheet.Cut),
                    DetailTime(p.PerSheet.Pierce),
                    DetailTime(p.PerSheet.Etch),
                    DetailTime(p.PerSheet.Travel),
                    DetailTime(p.PerSheet.HeadRaisedTravel),
                    DetailTime(p.PerSheet.Clamps),
                    DetailTime(p.PerSheet.Total),
                    DetailTime(p.Total.Total),
                    Share(p.Total.Total, total),
                })).ToList();
                if (plates.Count > 1)
                {
                    // The other columns are one sheet each, so they would not add up to a total.
                    rows.Add(new CutTimeRow(new[]
                    {
                        "Total",
                        plates.Sum(p => p.Quantity).ToString(CultureInfo.CurrentCulture),
                        "", "", "", "", "", "", "", "",
                        DetailTime(total),
                        Share(total, total),
                    }, IsTotal: true));
                }
                return rows;
            }
        }

        /// <summary>The columns of <see cref="PartRows"/>.</summary>
        public static IReadOnlyList<string> PartColumns { get; } = new[]
        {
            "Plate", "Part", "Drawing", "Cut", "Leads", "Pierces", "Pierce", "Etch", "Travel", "Head raised", "Total", "Share of sheet",
        };

        /// <summary>
        /// One line per part with a program on each plate, cut-offs included and marked, in plate
        /// order: its time on one sheet (travel into it included) and its share of that sheet.
        /// "Part" numbers the part on its plate, from 1.
        /// </summary>
        public IReadOnlyList<CutTimeRow> PartRows =>
            Analysis.Plates.SelectMany(plate => plate.Parts.Select(part => new CutTimeRow(new[]
            {
                plate.PlateNumber.ToString(CultureInfo.CurrentCulture),
                (part.PartIndex + 1).ToString(CultureInfo.CurrentCulture),
                part.IsCutOff ? $"{part.Name} (cut-off)".TrimStart() : part.Name,
                DetailTime(part.Time.OutsideCut + part.Time.HoleCut),
                DetailTime(part.Time.Leads),
                part.Time.PierceCount.ToString(CultureInfo.CurrentCulture),
                DetailTime(part.Time.Pierce),
                DetailTime(part.Time.Etch),
                DetailTime(part.Time.Travel),
                DetailTime(part.Time.HeadRaisedTravel),
                DetailTime(part.Time.Total),
                Share(part.Time.Total, plate.PerSheet.Total),
            }))).ToList();

        /// <summary>A table as tab-separated lines, header first, for the clipboard.</summary>
        public static string ToTabSeparated(IReadOnlyList<string> columns, IEnumerable<CutTimeRow> rows)
        {
            ArgumentNullException.ThrowIfNull(columns);
            ArgumentNullException.ThrowIfNull(rows);
            var lines = new List<string> { string.Join('\t', columns) };
            lines.AddRange(rows.Select(row => string.Join('\t', row.Cells)));
            return string.Join(Environment.NewLine, lines) + Environment.NewLine;
        }

        private string Length(double length) => LengthText(length, Units);

        private static string LengthText(double length, Units units) =>
            string.Format(CultureInfo.CurrentCulture, "{0:0.##} {1}", length, UnitsHelper.GetShortString(units));

        private static string Count(int count, string noun) =>
            string.Format(CultureInfo.CurrentCulture, "{0} {1}{2}", count, noun, count == 1 ? "" : "s");

        /// <summary>"12.3%" of <paramref name="whole"/>; empty when the whole is zero.</summary>
        public static string Share(TimeSpan part, TimeSpan whole) =>
            whole > TimeSpan.Zero ? (part / whole).ToString("0.0%", CultureInfo.CurrentCulture) : string.Empty;

        /// <summary>
        /// A table time to a tenth of a second: "1h 02m 03s" from an hour, "02m 03.4s" from a
        /// minute, otherwise "3.4s".
        /// </summary>
        public static string DetailTime(TimeSpan time)
        {
            var seconds = System.Math.Round(time.TotalSeconds, 1);
            if (seconds >= 3600)
                return FormatTime(TimeSpan.FromSeconds(System.Math.Round(time.TotalSeconds)));
            var minutes = (int)(seconds / 60);
            seconds -= minutes * 60;
            return minutes > 0
                ? string.Format(CultureInfo.CurrentCulture, "{0:00}m {1:00.0}s", minutes, seconds)
                : string.Format(CultureInfo.CurrentCulture, "{0:0.0}s", seconds);
        }

        /// <summary>A distance rounded to four places with the unit, as "12.3457 in".</summary>
        public static string DistanceText(double distance, Units units) =>
            string.Format("{0} {1}", System.Math.Round(distance, 4), UnitsHelper.GetShortString(units));

        /// <summary>A rate with its unit pair, as "250 in/min".</summary>
        public static string RateText(double rate, Units units) =>
            string.Format("{0} {1}/{2}", rate, UnitsHelper.GetShortString(units), UnitsHelper.GetShortTimeUnit(units));

        /// <summary>
        /// "1h 02m 03s" from an hour, "02m 03s" from a minute, otherwise whole seconds as "45s"
        /// (at least two digits).
        /// </summary>
        public static string FormatTime(TimeSpan time)
        {
            var hrs = time.Days * 24 + time.Hours;
            var min = time.Minutes;
            var sec = time.Seconds;

            var msg = string.Empty;

            if (hrs > 0)
            {
                msg += hrs.ToString() + "h ";
                msg += min.ToString().PadLeft(2, '0') + "m ";
                msg += sec.ToString().PadLeft(2, '0') + "s";
            }
            else if (min > 0)
            {
                msg += min.ToString().PadLeft(2, '0') + "m ";
                msg += sec.ToString().PadLeft(2, '0') + "s";
            }
            else
                msg += time.TotalSeconds.ToString("n0").PadLeft(2, '0') + "s";

            return msg;
        }
    }
}
