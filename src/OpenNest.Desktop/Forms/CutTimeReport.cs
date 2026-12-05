using System;

namespace OpenNest.Forms
{
    /// <summary>
    /// What Calculate Cut Time shows for a plate or a nest, worded as the WinForms timing window:
    /// the time from <see cref="Timing.CalculateTime(Plate, CutParameters)"/> (the simulation
    /// with acceleration, plus clamp removal, over the quantity) and the distances and counts from
    /// <see cref="Timing.GetTimingInfo(Plate)"/>. Numbers are in the current culture.
    /// </summary>
    public sealed class CutTimeReport
    {
        private CutTimeReport(Units units, CutParameters parameters, TimingInfo info, TimeSpan cutTime)
        {
            Units = units;
            Parameters = parameters;
            Info = info;
            CutTime = cutTime;
        }

        public Units Units { get; }

        public CutParameters Parameters { get; }

        public TimingInfo Info { get; }

        public TimeSpan CutTime { get; }

        /// <summary>Plate &gt; Calculate Cut Time: <paramref name="plate"/> in its nest's <paramref name="units"/>.</summary>
        public static CutTimeReport ForPlate(Plate plate, CutParameters parameters, Units units)
        {
            ArgumentNullException.ThrowIfNull(plate);
            ArgumentNullException.ThrowIfNull(parameters);
            return new CutTimeReport(units, parameters, Timing.GetTimingInfo(plate), Timing.CalculateTime(plate, parameters));
        }

        /// <summary>Nest &gt; Calculate Cut Time: every plate of <paramref name="nest"/>.</summary>
        public static CutTimeReport ForNest(Nest nest, CutParameters parameters)
        {
            ArgumentNullException.ThrowIfNull(nest);
            ArgumentNullException.ThrowIfNull(parameters);
            return new CutTimeReport(nest.Units, parameters, Timing.GetTimingInfo(nest), Timing.CalculateTime(nest, parameters));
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
