using System;
using System.Globalization;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Refuses a process whose written codes are blank or whose written heights, kerf and feeds
    /// are zero or negative, before the post writes anything.
    /// </summary>
    internal static class PhoenixProcessCheck
    {
        private const string Processes = "Processes";
        private const string HoleFeeds = "Hole feeds";
        private const string TrueHole = "True Hole";
        private const string Marking = "Marking";
        private const string Positive = "must be greater than 0";

        /// <summary>
        /// Throws <see cref="InvalidOperationException"/> naming the process and the column when
        /// a value the post would write is missing or out of range. Pass the process returned by
        /// <see cref="PhoenixPostConfig.Find"/> (it carries the hole feeds and True Hole).
        /// </summary>
        public static void EnsurePostable(
            PhoenixProcess process,
            PhoenixPostConfig config,
            bool plateHasMarks
        )
        {
            ArgumentNullException.ThrowIfNull(process);

            if (string.IsNullOrWhiteSpace(process.MaterialCode))
                Refuse(process, Processes, "Material code", "is blank");
            RequirePositive(process, Processes, "Gas code", process.GasCode);
            RequirePositive(process, Processes, "Thickness code", process.ThicknessCode);
            RequirePositive(process, Processes, "Kerf (in)", process.Kerf);
            RequirePositive(process, Processes, "Arc voltage", process.ArcVoltage);
            if (!NonNegative(process.PierceTime))
                Refuse(process, Processes, "Pierce time (s)", "cannot be negative");
            RequirePositive(process, Processes, "Pierce height %", process.PierceHeightPercent);
            RequirePositive(process, Processes, "Cut height (in)", process.CutHeight);
            RequirePositive(
                process,
                Processes,
                "Transfer height %",
                process.TransferHeightPercent
            );
            if (process.EarlyOff is { } earlyOff && !NonNegative(earlyOff))
                Refuse(process, Processes, "Early Off", "cannot be negative (empty = off)");

            if (process.WriteFeeds)
                CheckFeeds(process);

            var hole = process.TrueHole;
            if (process.UseTrueHole && hole != null)
                CheckTrueHole(process, hole);

            if (plateHasMarks && config != null && !IsPositive(config.MarkFeed))
                Refuse(process, Marking, "Mark feed", Positive + " when the plate has etch marks");
        }

        private static void CheckFeeds(PhoenixProcess process)
        {
            const string ticked = Positive + " when Write feeds is ticked";
            if (!IsPositive(process.ExternalFeed))
                Refuse(process, Processes, "Outside feed", ticked);

            var classes = process.InternalFeedClasses;
            if (classes == null || classes.Count == 0)
            {
                if (!IsPositive(process.InternalFeed))
                    Refuse(process, Processes, "Hole feed", ticked);
                return;
            }

            foreach (var feedClass in classes)
            {
                if (feedClass == null)
                    continue;
                if (!IsPositive(feedClass.Factor))
                    Refuse(process, HoleFeeds, "Factor", ticked);
                if (!IsPositive(feedClass.MaxSize))
                    Refuse(process, HoleFeeds, "Max size (in)", Positive);
            }
        }

        private static void CheckTrueHole(PhoenixProcess process, PhoenixTrueHole hole)
        {
            if (string.IsNullOrWhiteSpace(hole.MaterialCode))
                Refuse(process, TrueHole, "Material code", "is blank");
            RequirePositive(process, TrueHole, "Gas code", hole.GasCode);
            RequirePositive(process, TrueHole, "Kerf (in)", hole.Kerf);
            RequirePositive(process, TrueHole, "Arc voltage", hole.ArcVoltage);
            if (!NonNegative(hole.PierceTime))
                Refuse(process, TrueHole, "Pierce time (s)", "cannot be negative");
            RequirePositive(process, TrueHole, "Pierce height %", hole.PierceHeightPercent);
            RequirePositive(process, TrueHole, "Cut height (in)", hole.CutHeight);
            RequirePositive(process, TrueHole, "Transfer height %", hole.TransferHeightPercent);
            RequirePositive(process, TrueHole, "Max diameter (in)", hole.MaxDiameter);
            if (hole.MaxDiameter < process.Thickness - PhoenixPostConfig.ThicknessTolerance)
                Refuse(process, TrueHole, "Max diameter (in)",
                    "is below the thickness, the smallest hole True Hole cuts");
            if (process.WriteFeeds && hole.Feed is { } feed && !IsPositive(feed))
                Refuse(process, TrueHole, "Feed", Positive + " (or empty for no feed)");
            if (process.WriteFeeds && hole.LeadInFeed is { } leadIn && !IsPositive(leadIn))
                Refuse(process, TrueHole, "Lead-in feed", Positive + " (or empty for the Feed)");
            if (hole.EarlyOff is { } earlyOff && !NonNegative(earlyOff))
                Refuse(process, TrueHole, "Early Off", "cannot be negative");
        }

        private static void RequirePositive(
            PhoenixProcess process,
            string table,
            string column,
            double value
        )
        {
            if (!IsPositive(value))
                Refuse(process, table, column, Positive);
        }

        private static bool IsPositive(double value) => value > 0 && double.IsFinite(value);

        private static bool NonNegative(double value) => value >= 0 && double.IsFinite(value);

        private static void Refuse(
            PhoenixProcess process,
            string table,
            string column,
            string problem
        ) =>
            throw new InvalidOperationException(
                $"The Hypertherm Phoenix process {Name(process)} cannot be posted: \"{column}\" "
                    + $"in the {table} table {problem}. Set it in the Hypertherm Phoenix post's "
                    + "settings."
            );

        private static string Name(PhoenixProcess process)
        {
            var thickness = string.IsNullOrWhiteSpace(process.ThicknessLabel)
                ? process.Thickness.ToString("0.####", CultureInfo.InvariantCulture) + " in"
                : process.ThicknessLabel.Trim();
            var amps = process.Amps.ToString("0.##", CultureInfo.InvariantCulture);
            return $"{process.MaterialName?.Trim()} {thickness} {amps} A";
        }
    }
}
