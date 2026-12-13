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
    /// One kind of motion the time splits into, with the color (0xRRGGBB) that marks it in the
    /// time bar and beside its row. A kind keeps its color whatever the nest holds.
    /// </summary>
    public sealed record CutTimeKind(string Name, int Color);

    /// <summary>A label and its value in the window's nest totals.</summary>
    public sealed record CutTimeFigure(string Label, string Value);

    /// <summary>
    /// What Calculate Cut Time shows for a nest, worded for both desktops: the whole time
    /// (<see cref="Timing.CalculateTime(Nest, CutParameters)"/>: the simulation with acceleration,
    /// plus clamp removal, over each plate's quantity), and where it goes by kind of motion, per
    /// drawing, per plate and per part. Every figure comes from the one <see cref="CutTimeAnalysis"/>,
    /// so the totals and the tables agree. Numbers are in the current culture.
    /// </summary>
    public sealed class CutTimeReport
    {
        private CutTimeReport(Units units, CutTimeAnalysis analysis)
        {
            Units = units;
            Analysis = analysis;
        }

        /// <summary>The time by kind of motion, per plate and per part.</summary>
        public CutTimeAnalysis Analysis { get; }

        public Units Units { get; }

        public TimeSpan CutTime => Analysis.Total.Total;

        /// <summary>Nest &gt; Calculate Cut Time: every plate of <paramref name="nest"/>.</summary>
        public static CutTimeReport ForNest(Nest nest, CutParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(parameters);
            return new CutTimeReport(nest.Units, CutTimeAnalysis.ForNest(nest, parameters));
        }

        public string CutTimeText => FormatTime(CutTime);

        private IEnumerable<PlateCutTime> UsedPlates =>
            Analysis.Plates.Where(p => p.Parts.Count > 0 || p.Total.Total > TimeSpan.Zero);

        private int SheetCount => UsedPlates.Sum(p => p.Quantity);

        private int PartCount => UsedPlates.Sum(p => p.Quantity * p.Parts.Count(part => !part.IsCutOff));

        /// <summary>What the time covers, as "2 sheets, 63 parts".</summary>
        public string ScopeText => $"{Count(SheetCount, "sheet")}, {Count(PartCount, "part")}";

        /// <summary>The distances and counts behind the time, over every sheet.</summary>
        public IReadOnlyList<CutTimeFigure> Figures => new CutTimeFigure[]
        {
            new("Cut length", Length(Analysis.Total.CutLength)),
            new("Etch length", Length(Analysis.Total.EtchLength)),
            new("Travel length", Length(Analysis.Total.TravelLength + Analysis.Total.HeadRaisedTravelLength)),
            new("Pierces", Analysis.Total.PierceCount.ToString(CultureInfo.CurrentCulture)),
        };

        /// <summary>The kinds of motion, in the order of the first <see cref="BreakdownRows"/>.</summary>
        public static IReadOnlyList<CutTimeKind> Kinds { get; } = new CutTimeKind[]
        {
            new("Cut, outside", 0x257DE0),
            new("Cut, holes", 0xF47230),
            new("Lead-ins and lead-outs", 0x00B894),
            new("Pierce", 0xF2A600),
            new("Etch", 0xEE7FAC),
            new("Travel (rapid)", 0x008A17),
            new("Travel, head raised", 0x6A4CE2),
            new("Clamp removal", 0xEC4647),
        };

        /// <summary>The time of each of <see cref="Kinds"/>, in the same order; they sum to <see cref="CutTime"/>.</summary>
        public IReadOnlyList<TimeSpan> KindTimes => new[]
        {
            Analysis.Total.OutsideCut, Analysis.Total.HoleCut, Analysis.Total.Leads, Analysis.Total.Pierce,
            Analysis.Total.Etch, Analysis.Total.Travel, Analysis.Total.HeadRaisedTravel, Analysis.Total.Clamps,
        };

        /// <summary>One kind's name, time and share, as the time bar says it on hover.</summary>
        public string KindText(int kind) =>
            $"{Kinds[kind].Name}: {DetailTime(KindTimes[kind])} ({Share(KindTimes[kind], CutTime)})";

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
                Line(Kinds[0].Name, t.OutsideCut, Length(t.OutsideCutLength)),
                Line(Kinds[1].Name, t.HoleCut, Length(t.HoleCutLength)),
                Line(Kinds[2].Name, t.Leads, Length(t.LeadLength)),
                Line(Kinds[3].Name, t.Pierce, Count(t.PierceCount, "pierce")),
                Line(Kinds[4].Name, t.Etch, Length(t.EtchLength)),
                Line(Kinds[5].Name, t.Travel, Length(t.TravelLength)),
                Line(Kinds[6].Name, t.HeadRaisedTravel,
                    t.HeadRaiseCount == 0 ? Count(0, "raise") : $"{Count(t.HeadRaiseCount, "raise")}, {Length(t.HeadRaisedTravelLength)}"),
                Line(Kinds[7].Name, t.Clamps, string.Empty),
                new CutTimeRow(new[] { "Total", DetailTime(total), Share(total, total), string.Empty }, IsTotal: true),
                Line("Of which acceleration and corners", t.AccelerationLoss, string.Empty),
            };
        }

        /// <summary>
        /// Whether a table column holds a kind of motion this nest spends no time on, so the window
        /// leaves it out. Cut, pierce and travel always show.
        /// </summary>
        public bool IsUnused(string column) => column switch
        {
            "Leads" => Analysis.Total.Leads <= TimeSpan.Zero,
            "Etch" => Analysis.Total.Etch <= TimeSpan.Zero,
            "Head raised" => Analysis.Total.HeadRaisedTravel <= TimeSpan.Zero,
            "Clamps" => Analysis.Total.Clamps <= TimeSpan.Zero,
            _ => false,
        };

        /// <summary>The columns of <see cref="DrawingRows"/>.</summary>
        public static IReadOnlyList<string> DrawingColumns { get; } = new[]
        {
            "Drawing", "Qty", "Time each", "Cut", "Pierce", "Etch", "Travel", "Total", "Share",
        };

        /// <summary>
        /// One line per drawing over every sheet, the most time first: its parts' count, average
        /// time and times by kind (leads within the cut, travel into each part included). Cut-offs
        /// and clamp removal follow on their own lines, then the total.
        /// </summary>
        public IReadOnlyList<CutTimeRow> DrawingRows
        {
            get
            {
                // By reference: two drawings may share a name.
                var groups = UsedPlates
                    .SelectMany(plate => plate.Parts.Select(part => (part, plate.Quantity)))
                    .GroupBy(p => p.part.IsCutOff ? null : p.part.Part.BaseDrawing)
                    .Select(g => (
                        Name: g.Key == null ? "Cut-offs" : g.First().part.Name,
                        IsCutOff: g.Key == null,
                        Quantity: g.Sum(p => p.Quantity),
                        Time: g.Aggregate(new CutTimeTotals(), (sum, p) => sum.Plus(p.part.Time, p.Quantity))))
                    .OrderBy(g => g.IsCutOff)
                    .ThenByDescending(g => g.Time.Total)
                    .ToList();
                var rows = groups.Select(g => new CutTimeRow(new[]
                {
                    g.Name,
                    g.Quantity.ToString(CultureInfo.CurrentCulture),
                    g.Quantity > 0 ? DetailTime(g.Time.Total / g.Quantity) : string.Empty,
                    DetailTime(g.Time.Cut),
                    DetailTime(g.Time.Pierce),
                    DetailTime(g.Time.Etch),
                    DetailTime(g.Time.AllTravel),
                    DetailTime(g.Time.Total),
                    Share(g.Time.Total, CutTime),
                })).ToList();
                var total = Analysis.Total;
                if (total.Clamps > TimeSpan.Zero)
                    rows.Add(new CutTimeRow(new[]
                        { "Clamp removal", "", "", "", "", "", "", DetailTime(total.Clamps), Share(total.Clamps, CutTime) }));
                rows.Add(new CutTimeRow(new[]
                {
                    "Total", PartCount.ToString(CultureInfo.CurrentCulture), "", DetailTime(total.Cut), DetailTime(total.Pierce),
                    DetailTime(total.Etch), DetailTime(total.AllTravel), DetailTime(CutTime), Share(CutTime, CutTime),
                }, IsTotal: true));
                return rows;
            }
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
                var plates = UsedPlates.ToList();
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
