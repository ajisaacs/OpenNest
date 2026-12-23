using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.PostSettings;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Settings for the Hypertherm Phoenix post: the plasma process (cut-chart values) written
    /// before every contour, chosen by the nest's material and thickness, plus the hole feeds and
    /// True Hole values that belong to each process's material, thickness and amps.
    /// </summary>
    [PostSettingsSection(
        ProcessSection,
        0,
        Description = "The HPR260XD process for each material and thickness. The first row for "
            + "the nest's material and thickness is posted unless the nest picks another; a nest "
            + "with no matching row is refused."
    )]
    [PostSettingsSection(
        HoleFeedSection,
        1,
        Description = "Hole feed = outside feed × Factor for holes up to Max size (in). The first "
            + "matching row wins; larger holes use the outside feed. A process with no rows here "
            + "cuts every hole at its Hole feed."
    )]
    [PostSettingsSection(
        TrueHoleSection,
        2,
        Description = "Used for round holes up to Max diameter when the process row has True "
            + "Hole ticked."
    )]
    [PostSettingsSection(
        MarkingSection,
        3,
        Description = "How etch marks are written. Every mark on a plate is etched before its "
            + "first cut."
    )]
    [PostSettingsSection(
        MachineSection,
        4,
        Description = "The largest plate the table takes."
    )]
    public class PhoenixPostConfig
    {
        private const string ProcessSection = "Processes";
        private const string HoleFeedSection = "Hole feeds";
        private const string TrueHoleSection = "True Hole";
        private const string MarkingSection = "Marking";
        private const string MachineSection = "Machine";

        /// <summary>Thickness difference, in inches, still treated as the same thickness.</summary>
        public const double ThicknessTolerance = 0.001;

        /// <summary>Feed written before each etch mark, inches per minute.</summary>
        [DisplayName("Mark feed")]
        [Description("Feed written before each etch mark (in/min).")]
        [PostSetting(MarkingSection, 0, Minimum = 1)]
        public double MarkFeed { get; set; } = 120;

        // The table's long side is Y: the machine's own programs cut 72 x 144 sheets that way.
        [DisplayName("Maximum table X")]
        [Description("Largest plate length (X) this table accepts, in inches. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 0, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableX { get; set; } = 72;

        [DisplayName("Maximum table Y")]
        [Description("Largest plate width (Y) this table accepts, in inches. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 1, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableY { get; set; } = 144;

        [DisplayName("Process table")]
        [Description(
            "Cut-chart values for each material and thickness (inches). The first row whose "
                + "material matches the nest's (ignoring case) and whose thickness is within "
                + "0.001 in is posted. Several rows can share a material and thickness (for "
                + "example two amperages): Process in Nest > Edit picks one for a nest, and a "
                + "nest that picks none uses the first."
        )]
        [PostSetting(ProcessSection, 0)]
        public List<PhoenixProcess> Processes { get; set; } = DefaultProcesses();

        [DisplayName("Hole feeds")]
        [Description(
            "Hole feed by hole size for a material, thickness and amps: holes up to Max size "
                + "(diameter, or longest side, in) cut at the outside feed × Factor."
        )]
        [PostSetting(HoleFeedSection, 0)]
        public List<PhoenixHoleFeedClass> HoleFeedClasses { get; set; } = DefaultHoleFeedClasses();

        [DisplayName("True Hole")]
        [Description(
            "True Hole cut-chart values for a material, thickness and amps. A process with no "
                + "row here has no True Hole."
        )]
        [PostSetting(TrueHoleSection, 0)]
        public List<PhoenixTrueHoleRow> TrueHoles { get; set; } = DefaultTrueHoles();

        /// <summary>
        /// A copy of the material and thickness's first process in table order, with its
        /// <see cref="PhoenixProcess.InternalFeedClasses"/> and
        /// <see cref="PhoenixProcess.TrueHole"/>
        /// taken from <see cref="HoleFeedClasses"/> and <see cref="TrueHoles"/> by material,
        /// thickness and amps; or null. Rows that share a material and thickness (other amps or a
        /// Fine Feature entry) are only found by their key.
        /// </summary>
        public PhoenixProcess Find(string materialName, double thickness) =>
            Find(materialName, thickness, null);

        /// <summary>
        /// As <see cref="Find(string, double)"/>, but the first row whose
        /// <see cref="PhoenixProcess.Key"/> is <paramref name="key"/> when that is not blank;
        /// null when no row has it.
        /// </summary>
        public PhoenixProcess Find(string materialName, double thickness, string key)
        {
            var row = RowsFor(materialName, thickness)
                .FirstOrDefault(p => string.IsNullOrWhiteSpace(key) || p.Key == key.Trim());
            if (row == null)
                return null;

            var process = row.Copy();
            process.InternalFeedClasses = (HoleFeedClasses ?? new List<PhoenixHoleFeedClass>())
                .Where(c => c != null && Matches(row, c.MaterialName, c.Thickness, c.Amps))
                .Select(c => new PhoenixFeedClass { MaxSize = c.MaxSize, Factor = c.Factor })
                .ToList();
            process.TrueHole = TrueHoles
                ?.FirstOrDefault(t =>
                    t != null && Matches(row, t.MaterialName, t.Thickness, t.Amps)
                )
                ?.ToTrueHole();
            return process;
        }

        /// <summary>
        /// The processes a nest of this material and thickness can choose, in table order, one
        /// per <see cref="PhoenixProcess.Key"/>: the amperage, with the material code when two
        /// share an amperage.
        /// </summary>
        public IReadOnlyList<PostProcessChoice> Choices(string materialName, double thickness)
        {
            var rows = RowsFor(materialName, thickness).GroupBy(p => p.Key).Select(g => g.First()).ToList();
            return rows
                .Select(p => new PostProcessChoice(
                    p.Key, p.ChoiceText(rows.Count(other => other.Amps == p.Amps) > 1)))
                .ToList();
        }

        private IEnumerable<PhoenixProcess> RowsFor(string materialName, double thickness) =>
            (Processes ?? new List<PhoenixProcess>()).Where(p =>
                p != null && SameMaterial(p.MaterialName, materialName)
                && SameThickness(p.Thickness, thickness));

        public static PhoenixPostConfig FromJson(
            string json,
            JsonSerializerOptions options = null
        ) =>
            JsonSerializer.Deserialize<PhoenixPostConfig>(json, options);

        private static bool Matches(
            PhoenixProcess process,
            string materialName,
            double thickness,
            double amps
        ) =>
            SameMaterial(process.MaterialName, materialName)
            && SameThickness(process.Thickness, thickness)
            && process.Amps == amps;

        private static bool SameMaterial(string a, string b) =>
            string.Equals(a?.Trim(), b?.Trim(), StringComparison.OrdinalIgnoreCase);

        private static bool SameThickness(double a, double b) =>
            System.Math.Abs(a - b) <= ThicknessTolerance;

        /// <summary>
        /// The HPR260XD processes shipped with the post, True Hole on for every row that has a
        /// True Hole row.
        /// </summary>
        public static List<PhoenixProcess> DefaultProcesses()
        {
            var rows = ShippedProcessRows();
            rows.AddRange(ChartProcessRows());
            var trueHoles = DefaultTrueHoles();
            foreach (var row in rows)
                row.UseTrueHole = trueHoles.Any(t =>
                    Matches(row, t.MaterialName, t.Thickness, t.Amps));
            return rows;
        }

        // Hypertherm's cut chart (HPR260XD, O2/Air) for the amperages the machine has not run, so a
        // nest can be cut with the consumables already on it. They follow the rows above, whose
        // first row stays the default.
        private static List<PhoenixProcess> ChartProcessRows() =>
            new()
            {
                Chart(0.135, "10GA", 80, 26, kerf: 0.054, volts: 117, pierceTime: 0.2,
                    heightPercent: 150, cutHeight: 0.1, feed: 180, earlyOff: 0.053),
                Chart(0.135, "10GA", 130, 26, kerf: 0.066, volts: 124, pierceTime: 0.1,
                    heightPercent: 200, cutHeight: 0.1, feed: 240, earlyOff: 0.083),
                Chart(0.25, "1/4", 80, 29, kerf: 0.068, volts: 123, pierceTime: 0.3,
                    heightPercent: 200, cutHeight: 0.08, feed: 110, earlyOff: 0.053),
                Chart(0.25, "1/4", 260, 29, kerf: 0.1, volts: 150, pierceTime: 0.3,
                    heightPercent: 300, cutHeight: 0.11, feed: 245, earlyOff: 0.111),
                Chart(0.3125, "5/16", 80, 30, kerf: 0.07, volts: 125, pierceTime: 0.4,
                    heightPercent: 200, cutHeight: 0.08, feed: 96, earlyOff: 0.053),
                Chart(0.3125, "5/16", 260, 30, kerf: 0.1, volts: 150, pierceTime: 0.3,
                    heightPercent: 300, cutHeight: 0.11, feed: 215, earlyOff: 0.111),
                Chart(0.375, "3/8", 80, 31, kerf: 0.075, volts: 127, pierceTime: 0.5,
                    heightPercent: 200, cutHeight: 0.08, feed: 75, earlyOff: 0.053),
                Chart(0.5, "1/2", 80, 33, kerf: 0.08, volts: 130, pierceTime: 0.7,
                    heightPercent: 250, cutHeight: 0.08, feed: 50, earlyOff: 0.053),
                Chart(0.625, "5/8", 80, 35, kerf: 0.084, volts: 133, pierceTime: 0.8,
                    heightPercent: 250, cutHeight: 0.08, feed: 37, earlyOff: 0.053),
                Chart(0.75, "3/4", 80, 36, kerf: 0.102, volts: 135, pierceTime: 0.9,
                    heightPercent: 250, cutHeight: 0.1, feed: 25, earlyOff: 0.053),
                Chart(0.75, "3/4", 130, 36, kerf: 0.104, volts: 138, pierceTime: 1,
                    heightPercent: 200, cutHeight: 0.15, feed: 45, earlyOff: 0.083),
            };

        private static PhoenixProcess Chart(double thickness, string label, double amps, int thicknessCode,
            double kerf, double volts, double pierceTime, double heightPercent, double cutHeight, double feed,
            double earlyOff) =>
            new()
            {
                MaterialName = "Mild Steel",
                Thickness = thickness,
                ThicknessLabel = label,
                Amps = amps,
                MaterialCode = "1",
                GasCode = 2,
                ThicknessCode = thicknessCode,
                Kerf = kerf,
                ArcVoltage = volts,
                PierceTime = pierceTime,
                PierceHeightPercent = heightPercent,
                CutHeight = cutHeight,
                TransferHeightPercent = heightPercent,
                ExternalFeed = feed,
                InternalFeed = feed,
                EarlyOff = earlyOff,
            };

        private static List<PhoenixProcess> ShippedProcessRows() =>
            new()
            {
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.12,
                    ThicknessLabel = "11GA",
                    Amps = 80,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 27,
                    Kerf = 0.05,
                    ArcVoltage = 116,
                    PierceTime = 0.2,
                    PierceHeightPercent = 150,
                    CutHeight = 0.1,
                    TransferHeightPercent = 150,
                    ExternalFeed = 217,
                    InternalFeed = 217,
                    EarlyOff = 0.053,
                    FreezeHoles = true,
                    WriteHoleFeeds = false,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.12,
                    ThicknessLabel = "11GA",
                    Amps = 50,
                    MaterialCode = "1",
                    GasCode = 3,
                    ThicknessCode = 27,
                    Kerf = 0.064,
                    ArcVoltage = 119,
                    PierceTime = 0.2,
                    PierceHeightPercent = 200,
                    CutHeight = 0.06,
                    TransferHeightPercent = 200,
                    ExternalFeed = 0,
                    InternalFeed = 0,
                    WriteFeeds = false,
                    EarlyOff = 0.053,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.135,
                    ThicknessLabel = "10GA",
                    Amps = 50,
                    MaterialCode = "1",
                    GasCode = 3,
                    ThicknessCode = 26,
                    Kerf = 0.063,
                    ArcVoltage = 120,
                    PierceTime = 0.2,
                    PierceHeightPercent = 200,
                    CutHeight = 0.06,
                    TransferHeightPercent = 200,
                    ExternalFeed = 0,
                    InternalFeed = 0,
                    WriteFeeds = false,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.135,
                    ThicknessLabel = "10GA",
                    Amps = 50,
                    MaterialCode = "1",
                    GasCode = 3,
                    ThicknessCode = 26,
                    Kerf = 0.063,
                    ArcVoltage = 120,
                    PierceTime = 0.2,
                    PierceHeightPercent = 200,
                    CutHeight = 0.06,
                    TransferHeightPercent = 200,
                    ExternalFeed = 60,
                    InternalFeed = 48,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    ThicknessLabel = "3/16",
                    Amps = 130,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 28,
                    Kerf = 0.071,
                    ArcVoltage = 126,
                    PierceTime = 0.2,
                    PierceHeightPercent = 200,
                    CutHeight = 0.11,
                    TransferHeightPercent = 200,
                    ExternalFeed = 190,
                    InternalFeed = 76,
                    EarlyOff = 0.083,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    ThicknessLabel = "3/16",
                    Amps = 80,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 28,
                    Kerf = 0.056,
                    ArcVoltage = 120,
                    PierceTime = 0.2,
                    PierceHeightPercent = 200,
                    CutHeight = 0.08,
                    TransferHeightPercent = 200,
                    ExternalFeed = 155,
                    InternalFeed = 155,
                    EarlyOff = 0.053,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    ThicknessLabel = "1/4",
                    Amps = 130,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 29,
                    Kerf = 0.071,
                    ArcVoltage = 127,
                    PierceTime = 0.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.11,
                    TransferHeightPercent = 200,
                    ExternalFeed = 150,
                    InternalFeed = 150,
                    EarlyOff = 0.083,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.3125,
                    ThicknessLabel = "5/16",
                    Amps = 130,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 30,
                    Kerf = 0.092,
                    ArcVoltage = 129,
                    PierceTime = 0.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.12,
                    TransferHeightPercent = 200,
                    ExternalFeed = 132,
                    InternalFeed = 132,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    ThicknessLabel = "3/8",
                    Amps = 260,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 31,
                    Kerf = 0.1,
                    ArcVoltage = 150,
                    PierceTime = 0.3,
                    PierceHeightPercent = 300,
                    CutHeight = 0.11,
                    TransferHeightPercent = 300,
                    ExternalFeed = 180,
                    InternalFeed = 72,
                    EarlyOff = 0.111,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    ThicknessLabel = "3/8",
                    Amps = 130,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 31,
                    Kerf = 0.08,
                    ArcVoltage = 130,
                    PierceTime = 0.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.12,
                    TransferHeightPercent = 200,
                    ExternalFeed = 110,
                    InternalFeed = 110,
                    EarlyOff = 0.083,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    ThicknessLabel = "1/2",
                    Amps = 260,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 33,
                    Kerf = 0.11,
                    ArcVoltage = 150,
                    PierceTime = 0.4,
                    PierceHeightPercent = 300,
                    CutHeight = 0.11,
                    TransferHeightPercent = 300,
                    ExternalFeed = 145,
                    InternalFeed = 145,
                    WriteHoleFeeds = false,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    ThicknessLabel = "1/2",
                    Amps = 130,
                    MaterialCode = "1.97",
                    GasCode = 2,
                    ThicknessCode = 33,
                    Kerf = 0.109,
                    ArcVoltage = 132,
                    PierceTime = 0.5,
                    PierceHeightPercent = 260,
                    CutHeight = 0.1,
                    TransferHeightPercent = 260,
                    ExternalFeed = 70,
                    InternalFeed = 70,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    ThicknessLabel = "5/8",
                    Amps = 130,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 35,
                    Kerf = 0.089,
                    ArcVoltage = 135,
                    PierceTime = 1,
                    PierceHeightPercent = 200,
                    CutHeight = 0.15,
                    TransferHeightPercent = 200,
                    ExternalFeed = 60,
                    InternalFeed = 24,
                    EarlyOff = 0.083,
                    FreezeHoles = true,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    ThicknessLabel = "5/8",
                    Amps = 260,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 35,
                    Kerf = 0.115,
                    ArcVoltage = 155,
                    PierceTime = 0.5,
                    PierceHeightPercent = 250,
                    CutHeight = 0.14,
                    TransferHeightPercent = 250,
                    ExternalFeed = 115,
                    InternalFeed = 115,
                    EarlyOff = 0.111,
                },
                // The cut chart's standard process, as ProNest posts 3/4; the Fine Feature row
                // after it is posted when moved first.
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    ThicknessLabel = "3/4",
                    Amps = 260,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 36,
                    Kerf = 0.135,
                    ArcVoltage = 159,
                    PierceTime = 0.6,
                    PierceHeightPercent = 250,
                    CutHeight = 0.14,
                    TransferHeightPercent = 250,
                    ExternalFeed = 90,
                    InternalFeed = 72,
                    EarlyOff = 0.111,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    ThicknessLabel = "3/4",
                    Amps = 260,
                    MaterialCode = "1.97",
                    GasCode = 2,
                    ThicknessCode = 36,
                    Kerf = 0.163,
                    ArcVoltage = 158,
                    PierceTime = 0.6,
                    PierceHeightPercent = 389,
                    CutHeight = 0.09,
                    TransferHeightPercent = 389,
                    ExternalFeed = 80,
                    InternalFeed = 64,
                    EarlyOff = 0.111,
                },
                new PhoenixProcess
                {
                    MaterialName = "Mild Steel",
                    Thickness = 1.375,
                    ThicknessLabel = "1 3/8",
                    Amps = 260,
                    MaterialCode = "1",
                    GasCode = 2,
                    ThicknessCode = 42,
                    Kerf = 0.175,
                    ArcVoltage = 165,
                    PierceTime = 3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.19,
                    TransferHeightPercent = 200,
                    ExternalFeed = 35,
                    InternalFeed = 28,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.1875,
                    ThicknessLabel = "3/16",
                    Amps = 80,
                    MaterialCode = "2",
                    GasCode = 22,
                    ThicknessCode = 28,
                    Kerf = 0.044,
                    ArcVoltage = 110,
                    PierceTime = 0.3,
                    PierceHeightPercent = 150,
                    CutHeight = 0.11,
                    TransferHeightPercent = 150,
                    ExternalFeed = 60,
                    InternalFeed = 36,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.25,
                    ThicknessLabel = "1/4",
                    Amps = 130,
                    MaterialCode = "2",
                    GasCode = 12,
                    ThicknessCode = 29,
                    Kerf = 0.072,
                    ArcVoltage = 153,
                    PierceTime = 0.4,
                    PierceHeightPercent = 200,
                    CutHeight = 0.12,
                    TransferHeightPercent = 200,
                    ExternalFeed = 75,
                    InternalFeed = 75,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.375,
                    ThicknessLabel = "3/8",
                    Amps = 130,
                    MaterialCode = "2",
                    GasCode = 23,
                    ThicknessCode = 31,
                    Kerf = 0.107,
                    ArcVoltage = 153,
                    PierceTime = 0.8,
                    PierceHeightPercent = 200,
                    CutHeight = 0.12,
                    TransferHeightPercent = 200,
                    ExternalFeed = 50,
                    InternalFeed = 40,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.5,
                    ThicknessLabel = "1/2",
                    Amps = 130,
                    MaterialCode = "2",
                    GasCode = 23,
                    ThicknessCode = 33,
                    Kerf = 0.109,
                    ArcVoltage = 160,
                    PierceTime = 1.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.14,
                    TransferHeightPercent = 200,
                    ExternalFeed = 30,
                    InternalFeed = 24,
                    EarlyOff = 0.084,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    ThicknessLabel = "5/8",
                    Amps = 130,
                    MaterialCode = "2",
                    GasCode = 23,
                    ThicknessCode = 35,
                    Kerf = 0.123,
                    ArcVoltage = 168,
                    PierceTime = 0.8,
                    PierceHeightPercent = 200,
                    CutHeight = 0.15,
                    TransferHeightPercent = 200,
                    ExternalFeed = 25,
                    InternalFeed = 20,
                    EarlyOff = 0.083,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    ThicknessLabel = "5/8",
                    Amps = 130,
                    MaterialCode = "2.00",
                    GasCode = 23,
                    ThicknessCode = 35,
                    Kerf = 0.123,
                    ArcVoltage = 168,
                    PierceTime = 0.8,
                    PierceHeightPercent = 200,
                    CutHeight = 0.15,
                    TransferHeightPercent = 200,
                    ExternalFeed = 25,
                    InternalFeed = 25,
                    EarlyOff = 0.083,
                },
                new PhoenixProcess
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.75,
                    ThicknessLabel = "3/4",
                    Amps = 130,
                    MaterialCode = "2",
                    GasCode = 23,
                    ThicknessCode = 36,
                    Kerf = 0.114,
                    ArcVoltage = 176,
                    PierceTime = 1.3,
                    PierceHeightPercent = 180,
                    CutHeight = 0.17,
                    TransferHeightPercent = 180,
                    ExternalFeed = 15,
                    InternalFeed = 9,
                    FreezeHoles = true,
                },
            };

        /// <summary>The hole feeds shipped with the post.</summary>
        public static List<PhoenixHoleFeedClass> DefaultHoleFeedClasses() =>
            ShippedHoleFeedClasses().Concat(ChartHoleFeedClasses()).ToList();

        private static List<PhoenixHoleFeedClass> ChartHoleFeedClasses() =>
        [
            .. ChartClasses(0.135, 80, (0.25, 0.2), (0.75, 0.4), (1.5, 0.6), (3, 0.8), (1000, 1)),
            .. ChartClasses(0.135, 130, (0.25, 0.2), (0.75, 0.4), (1.5, 0.6), (3, 0.8), (1000, 1)),
            .. ChartClasses(0.25, 80, (0.375, 0.4), (0.75, 0.6), (1.25, 0.8), (1000, 1)),
            .. ChartClasses(0.25, 260, (0.375, 0.2), (0.75, 0.4), (1.25, 0.6), (1.75, 0.8), (1000, 1)),
            .. ChartClasses(0.3125, 80, (0.46875, 0.4), (0.9375, 0.6), (1.5625, 0.8), (1000, 1)),
            .. ChartClasses(0.3125, 260, (0.46875, 0.2), (0.9375, 0.4), (1.5625, 0.6), (2.1875, 0.8), (1000, 1)),
            .. ChartClasses(0.375, 80, (0.5625, 0.4), (1.125, 0.6), (1.875, 0.8), (1000, 1)),
            .. ChartClasses(0.5, 80, (0.75, 0.6), (1.5, 0.8), (1000, 1)),
            .. ChartClasses(0.625, 80, (0.9375, 0.6), (1.875, 0.8), (1000, 1)),
            .. ChartClasses(0.75, 80, (1.125, 0.6), (2.25, 0.8), (1000, 1)),
            .. ChartClasses(0.75, 130, (1.125, 0.6), (2.25, 0.8), (1000, 1)),
        ];

        private static IEnumerable<PhoenixHoleFeedClass> ChartClasses(double thickness, double amps,
            params (double MaxSize, double Factor)[] classes) =>
            classes.Select(c => new PhoenixHoleFeedClass
            {
                MaterialName = "Mild Steel",
                Thickness = thickness,
                Amps = amps,
                MaxSize = c.MaxSize,
                Factor = c.Factor,
            });

        private static List<PhoenixHoleFeedClass> ShippedHoleFeedClasses() =>
            new()
            {
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.135,
                    Amps = 50,
                    MaxSize = 1000,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    Amps = 130,
                    MaxSize = 1.155,
                    Factor = 0.4,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    Amps = 130,
                    MaxSize = 2.125,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.1875,
                    Amps = 80,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    Amps = 130,
                    MaxSize = 0.703,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    Amps = 130,
                    MaxSize = 2.03,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.3125,
                    Amps = 130,
                    MaxSize = 0.5935,
                    Factor = 0.4,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.3125,
                    Amps = 130,
                    MaxSize = 1.663,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.3125,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 260,
                    MaxSize = 1.125,
                    Factor = 0.4,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 260,
                    MaxSize = 26.1615,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 260,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 130,
                    MaxSize = 1.281,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 130,
                    MaxSize = 2.375,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    Amps = 130,
                    MaxSize = 2.75,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 1.813,
                    Factor = 0.4,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 4.08,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    Amps = 260,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    Amps = 260,
                    MaxSize = 3.03,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    Amps = 260,
                    MaxSize = 4.6165,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    Amps = 260,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Mild Steel",
                    Thickness = 1.375,
                    Amps = 260,
                    MaxSize = 1000,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.1875,
                    Amps = 80,
                    MaxSize = 1.469,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.1875,
                    Amps = 80,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.5,
                    Amps = 130,
                    MaxSize = 3.75,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.5,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 0.875,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 23.937,
                    Factor = 0.8,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.625,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.75,
                    Amps = 130,
                    MaxSize = 40.5,
                    Factor = 0.6,
                },
                new PhoenixHoleFeedClass
                {
                    MaterialName = "Stainless Steel",
                    Thickness = 0.75,
                    Amps = 130,
                    MaxSize = 1000,
                    Factor = 1,
                },
            };

        /// <summary>The True Hole values shipped with the post.</summary>
        public static List<PhoenixTrueHoleRow> DefaultTrueHoles() =>
            new()
            {
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    Amps = 130,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.127,
                    ArcVoltage = 127,
                    PierceTime = 0.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.11,
                    TransferHeightPercent = 200,
                    Feed = 54,
                    EarlyOff = 0.083,
                    MaxDiameter = 0.626,
                },
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.375,
                    Amps = 130,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.132,
                    ArcVoltage = 130,
                    PierceTime = 0.3,
                    PierceHeightPercent = 200,
                    CutHeight = 0.12,
                    TransferHeightPercent = 200,
                    Feed = 45,
                    EarlyOff = 0.083,
                    MaxDiameter = 0.782,
                },
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    Amps = 260,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.185,
                    ArcVoltage = 150,
                    PierceTime = 0.4,
                    PierceHeightPercent = 300,
                    CutHeight = 0.11,
                    TransferHeightPercent = 300,
                    Feed = 44,
                    EarlyOff = 0.111,
                    MaxDiameter = 0.876,
                },
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.5,
                    Amps = 130,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.111,
                    ArcVoltage = 132,
                    PierceTime = 0.5,
                    PierceHeightPercent = 200,
                    CutHeight = 0.13,
                    TransferHeightPercent = 200,
                    Feed = 38,
                    EarlyOff = 0.083,
                    MaxDiameter = 0.876,
                },
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.625,
                    Amps = 260,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.206,
                    ArcVoltage = 155,
                    PierceTime = 0.5,
                    PierceHeightPercent = 250,
                    CutHeight = 0.14,
                    TransferHeightPercent = 250,
                    Feed = 35,
                    EarlyOff = 0.111,
                    MaxDiameter = 1.0,
                },
                new PhoenixTrueHoleRow
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.75,
                    Amps = 260,
                    MaterialCode = "1.99",
                    GasCode = 3,
                    Kerf = 0.186,
                    ArcVoltage = 159,
                    PierceTime = 0.6,
                    PierceHeightPercent = 250,
                    CutHeight = 0.14,
                    TransferHeightPercent = 250,
                    Feed = 35,
                    EarlyOff = 0.111,
                    MaxDiameter = 1.648,
                },
            };
    }

    /// <summary>
    /// One plasma process: the G59 V502-V507 and V600-V604 values, the kerf and the feeds.
    /// </summary>
    public class PhoenixProcess
    {
        [DisplayName("Material")]
        public string MaterialName { get; set; } = "";

        /// <summary>Thickness in inches.</summary>
        [DisplayName("Thickness (in)")]
        public double Thickness { get; set; }

        /// <summary>The thickness as the header names it, such as "1/4" or "11GA".</summary>
        [DisplayName("Thickness label")]
        public string ThicknessLabel { get; set; } = "";

        [DisplayName("Amps")]
        public double Amps { get; set; }

        /// <summary>V503: 1 mild steel, 2 stainless; may carry a suffix such as "1.99".</summary>
        [DisplayName("Material code")]
        public string MaterialCode { get; set; } = "";

        /// <summary>V505.</summary>
        [DisplayName("Gas code")]
        public double GasCode { get; set; }

        /// <summary>V507.</summary>
        [DisplayName("Thickness code")]
        public double ThicknessCode { get; set; }

        /// <summary>G43 kerf, inches.</summary>
        [DisplayName("Kerf (in)")]
        public double Kerf { get; set; }

        /// <summary>V600.</summary>
        [DisplayName("Arc voltage")]
        public double ArcVoltage { get; set; }

        /// <summary>V601, seconds.</summary>
        [DisplayName("Pierce time (s)")]
        public double PierceTime { get; set; }

        /// <summary>V602.</summary>
        [DisplayName("Pierce height %")]
        public double PierceHeightPercent { get; set; }

        /// <summary>V603, inches.</summary>
        [DisplayName("Cut height (in)")]
        public double CutHeight { get; set; }

        /// <summary>V604.</summary>
        [DisplayName("Transfer height %")]
        public double TransferHeightPercent { get; set; }

        /// <summary>Feed for outside contours and open cuts, inches per minute.</summary>
        [DisplayName("Outside feed")]
        public double ExternalFeed { get; set; }

        /// <summary>
        /// Feed for holes, inches per minute, used when <see cref="InternalFeedClasses"/> is empty.
        /// </summary>
        [DisplayName("Hole feed")]
        public double InternalFeed { get; set; }

        /// <summary>False: no F words; the control's cut-chart feed is used.</summary>
        [DisplayName("Write feeds")]
        [Description(
            "Write the feeds into the program. Off: no F words; the control cuts at its "
                + "cut-chart feed."
        )]
        public bool WriteFeeds { get; set; } = true;

        /// <summary>Early Off distance in inches, or null for off.</summary>
        [DisplayName("Early Off")]
        [Description(
            "Early Off: stop the arc this far before the end of a hole (in). Empty = off."
        )]
        public double? EarlyOff { get; set; }

        /// <summary>Writes <c>M08 RT</c> when the next rapid crosses nothing already cut.</summary>
        [DisplayName("Retract to transfer height")]
        [Description(
            "End a cut with M08 RT (retract only to the transfer height) when the rapid to the "
                + "next cut crosses nothing already cut. Never after the last cut or around a "
                + "cut-off."
        )]
        public bool RetractToTransferHeight { get; set; }

        /// <summary>Cut small round holes with the <see cref="TrueHole"/> process.</summary>
        [DisplayName("True Hole")]
        [Description(
            "Cut round holes up to the True Hole Max diameter with the True Hole process."
        )]
        public bool UseTrueHole { get; set; }

        /// <summary>
        /// Writes <c>M50 N</c> after a hole's height-sensor off and <c>M51(FREEZE OFF)</c> after
        /// its <c>G40</c>: the torch height is held for the whole hole.
        /// </summary>
        [DisplayName("Freeze holes")]
        [Description("Hold torch height for the whole hole (M50 N).")]
        public bool FreezeHoles { get; set; }

        /// <summary>
        /// False: with <see cref="WriteFeeds"/> on, outside cuts keep their F words but holes
        /// get none (Early Off and Head Freeze are still written).
        /// </summary>
        [DisplayName("Hole feeds written")]
        [Description(
            "Write a feed on each hole. Off: only outside cuts get feeds and holes cut at the "
                + "control's cut-chart feed; Early Off and Head Freeze are still written. "
                + "True Holes always use their own Feed."
        )]
        public bool WriteHoleFeeds { get; set; } = true;

        /// <summary>Writes <c>M07 HS</c> (forced IHS) on the first cut of each part.</summary>
        [DisplayName("M07 HS on new part")]
        [Description(
            "Force an initial height sense (M07 HS) on the first cut of each part, as ProNest "
                + "does. Off: M07, and the control's IHS skip setting decides."
        )]
        public bool ForceIhsOnNewPart { get; set; }

        /// <summary>
        /// Hole feed by size, in order: the first class whose maximum size is at least the hole's
        /// size sets the hole feed to the external feed times its factor. Not stored on the row:
        /// <see cref="PhoenixPostConfig.Find"/> fills it from the Hole feeds table.
        /// </summary>
        [Browsable(false)]
        [JsonIgnore]
        public List<PhoenixFeedClass> InternalFeedClasses { get; set; } = new();

        /// <summary>
        /// The True Hole process for this material, thickness and amps, or null. Not stored on
        /// the row: <see cref="PhoenixPostConfig.Find"/> fills it from the True Hole table.
        /// </summary>
        [Browsable(false)]
        [JsonIgnore]
        public PhoenixTrueHole TrueHole { get; set; }

        /// <summary>
        /// Feed for a True Hole's lead-in, inches per minute, or null for the hole feed. Not
        /// stored on the row: <see cref="ForHole"/> sets it from the True Hole row.
        /// </summary>
        [Browsable(false)]
        [JsonIgnore]
        public double? LeadInFeed { get; set; }

        /// <summary>
        /// The code that turns height control off for a hole: <c>M50 (HS OFF)</c>, or the True
        /// Hole row's <c>M50 N</c> / <c>M50</c> on a copy <see cref="ForHole"/> made.
        /// </summary>
        [Browsable(false)]
        [JsonIgnore]
        public string HoleHeightOffCode { get; set; } = "M50 (HS OFF)";

        /// <summary>
        /// The hole feed for a hole of this size (diameter, or longest side), inches per minute.
        /// </summary>
        public double InternalFeedFor(double holeSize)
        {
            if (InternalFeedClasses == null || InternalFeedClasses.Count == 0)
                return InternalFeed;
            var match = InternalFeedClasses.FirstOrDefault(c =>
                c != null && holeSize <= c.MaxSize
            );
            return ExternalFeed * (match?.Factor ?? 1.0);
        }

        /// <summary>
        /// The process to post a contour with: a True Hole copy of this process for a circle no
        /// larger than <see cref="PhoenixTrueHole.MaxDiameter"/> when True Hole is on, else this.
        /// The copy keeps the amps and thickness code, and the Early Off unless the True Hole row
        /// has its own; its external and internal feeds are the True Hole feed, written even when
        /// <see cref="WriteHoleFeeds"/> is off, and <see cref="WriteFeeds"/> is false when that
        /// feed is empty.
        /// </summary>
        public PhoenixProcess ForHole(bool isCircle, double diameter)
        {
            var hole = TrueHole;
            // The cut chart's True Hole classes start at 1 x the thickness; smaller holes are
            // cut as normal holes.
            if (!UseTrueHole || hole == null || !isCircle
                || diameter > hole.MaxDiameter + PhoenixPostConfig.ThicknessTolerance
                || diameter < Thickness - PhoenixPostConfig.ThicknessTolerance)
                return this;

            var feed = hole.Feed ?? 0;
            return new PhoenixProcess
            {
                MaterialName = MaterialName,
                Thickness = Thickness,
                ThicknessLabel = ThicknessLabel,
                Amps = Amps,
                MaterialCode = hole.MaterialCode,
                GasCode = hole.GasCode,
                ThicknessCode = ThicknessCode,
                Kerf = hole.Kerf,
                ArcVoltage = hole.ArcVoltage,
                PierceTime = hole.PierceTime,
                PierceHeightPercent = hole.PierceHeightPercent,
                CutHeight = hole.CutHeight,
                TransferHeightPercent = hole.TransferHeightPercent,
                ExternalFeed = feed,
                InternalFeed = feed,
                WriteFeeds = WriteFeeds && hole.Feed != null,
                EarlyOff = hole.EarlyOff ?? EarlyOff,
                RetractToTransferHeight = RetractToTransferHeight,
                FreezeHoles = FreezeHoles,
                // The row's own Feed says whether a True Hole gets a feed word; Hole feeds written
                // is about normal holes.
                WriteHoleFeeds = true,
                LeadInFeed = hole.LeadInFeed,
                HoleHeightOffCode = hole.WriteM50N ? "M50 N" : "M50",
            };
        }

        /// <summary>
        /// What tells this row from the others of its material and thickness, as a nest stores
        /// it: the amps and material code, such as "130/1.97".
        /// </summary>
        [Browsable(false)]
        [JsonIgnore]
        public string Key =>
            Amps.ToString("0.###", CultureInfo.InvariantCulture) + "/" + (MaterialCode ?? "").Trim();

        /// <summary>"130 A", with the material code when <paramref name="withCode"/>.</summary>
        internal string ChoiceText(bool withCode)
        {
            var amps = Amps.ToString("0.###", CultureInfo.InvariantCulture) + " A";
            if (!withCode)
                return amps;
            var code = (MaterialCode ?? "").Trim();
            // Phoenix cut-chart codes end in .97 for a Fine Feature process.
            var fine = code.EndsWith(".97", StringComparison.Ordinal) ? "Fine Feature, " : "";
            return $"{amps} ({fine}material code {code})";
        }

        /// <summary>A copy of this row with its own hole feed list.</summary>
        internal PhoenixProcess Copy()
        {
            var copy = (PhoenixProcess)MemberwiseClone();
            copy.InternalFeedClasses = InternalFeedClasses?.ToList();
            return copy;
        }
    }

    /// <summary>One hole feed class: holes up to <see cref="MaxSize"/> cut at a factor.</summary>
    public class PhoenixFeedClass
    {
        /// <summary>Largest hole size in the class, inches.</summary>
        public double MaxSize { get; set; }

        /// <summary>Hole feed as a fraction of the external feed.</summary>
        public double Factor { get; set; } = 1.0;
    }

    /// <summary>
    /// One Hole feeds row: holes up to <see cref="MaxSize"/> of the process with this material,
    /// thickness and amps cut at the outside feed times <see cref="Factor"/>.
    /// </summary>
    public class PhoenixHoleFeedClass
    {
        [DisplayName("Material")]
        public string MaterialName { get; set; } = "";

        [DisplayName("Thickness (in)")]
        public double Thickness { get; set; }

        [DisplayName("Amps")]
        public double Amps { get; set; }

        /// <summary>Largest hole size in the class, inches.</summary>
        [DisplayName("Max size (in)")]
        public double MaxSize { get; set; }

        /// <summary>Hole feed as a fraction of the outside feed.</summary>
        [DisplayName("Factor")]
        public double Factor { get; set; } = 1.0;
    }

    /// <summary>
    /// The True Hole cut-chart values that replace the process's for small round holes.
    /// </summary>
    public class PhoenixTrueHole
    {
        /// <summary>V503, such as "1.99".</summary>
        public string MaterialCode { get; set; } = "1.99";

        /// <summary>V505.</summary>
        public double GasCode { get; set; }

        /// <summary>G43 kerf, inches.</summary>
        public double Kerf { get; set; }

        /// <summary>V600.</summary>
        public double ArcVoltage { get; set; }

        /// <summary>V601, seconds.</summary>
        public double PierceTime { get; set; }

        /// <summary>V602.</summary>
        public double PierceHeightPercent { get; set; }

        /// <summary>V603, inches.</summary>
        public double CutHeight { get; set; }

        /// <summary>V604.</summary>
        public double TransferHeightPercent { get; set; }

        /// <summary>Feed for True Hole holes, inches per minute, or null for no F word.</summary>
        public double? Feed { get; set; }

        /// <summary>Feed for a True Hole's lead-in, inches per minute, or null for Feed.</summary>
        public double? LeadInFeed { get; set; }

        /// <summary>
        /// Early Off for True Hole holes, inches; 0 is off, null uses the process's Early Off.
        /// </summary>
        public double? EarlyOff { get; set; }

        /// <summary>Largest hole diameter cut with True Hole, inches.</summary>
        public double MaxDiameter { get; set; }

        /// <summary>True: height control goes off with <c>M50 N</c>; false: <c>M50</c>.</summary>
        public bool WriteM50N { get; set; } = true;
    }

    /// <summary>
    /// One True Hole row: the True Hole values of the process with this material, thickness and
    /// amps.
    /// </summary>
    public class PhoenixTrueHoleRow
    {
        [DisplayName("Material")]
        public string MaterialName { get; set; } = "";

        [DisplayName("Thickness (in)")]
        public double Thickness { get; set; }

        [DisplayName("Amps")]
        public double Amps { get; set; }

        /// <summary>V503, such as "1.99".</summary>
        [DisplayName("Material code")]
        public string MaterialCode { get; set; } = "";

        /// <summary>V505.</summary>
        [DisplayName("Gas code")]
        public double GasCode { get; set; }

        /// <summary>G43 kerf, inches.</summary>
        [DisplayName("Kerf (in)")]
        public double Kerf { get; set; }

        /// <summary>V600.</summary>
        [DisplayName("Arc voltage")]
        public double ArcVoltage { get; set; }

        /// <summary>V601, seconds.</summary>
        [DisplayName("Pierce time (s)")]
        public double PierceTime { get; set; }

        /// <summary>V602.</summary>
        [DisplayName("Pierce height %")]
        public double PierceHeightPercent { get; set; }

        /// <summary>V603, inches.</summary>
        [DisplayName("Cut height (in)")]
        public double CutHeight { get; set; }

        /// <summary>V604.</summary>
        [DisplayName("Transfer height %")]
        public double TransferHeightPercent { get; set; }

        /// <summary>Feed for True Hole holes, inches per minute, or null for no F word.</summary>
        [DisplayName("Feed")]
        public double? Feed { get; set; }

        /// <summary>Feed for a True Hole's lead-in, inches per minute, or null for Feed.</summary>
        [DisplayName("Lead-in feed")]
        [Description(
            "Feed written before a True Hole's lead-in (the cut chart's Lead In Feedrate). "
                + "Empty = the True Hole Feed."
        )]
        public double? LeadInFeed { get; set; }

        /// <summary>
        /// Early Off for True Hole holes, inches; 0 is off, null uses the process's Early Off.
        /// </summary>
        [DisplayName("Early Off")]
        [Description(
            "Stop the arc this far before the end of a True Hole (inches). "
                + "Empty = the process's Early Off. 0 = off."
        )]
        public double? EarlyOff { get; set; }

        /// <summary>Largest hole diameter cut with True Hole, inches.</summary>
        [DisplayName("Max diameter (in)")]
        public double MaxDiameter { get; set; }

        /// <summary>True: height control goes off with <c>M50 N</c>; false: <c>M50</c>.</summary>
        [DisplayName("M50 N")]
        [Description(
            "Turn height control off on True Hole holes with M50 N, as ProNest does where the "
                + "cut chart's Disable AHC is 2. Off: plain M50."
        )]
        public bool WriteM50N { get; set; } = true;

        internal PhoenixTrueHole ToTrueHole() =>
            new()
            {
                MaterialCode = MaterialCode,
                GasCode = GasCode,
                Kerf = Kerf,
                ArcVoltage = ArcVoltage,
                PierceTime = PierceTime,
                PierceHeightPercent = PierceHeightPercent,
                CutHeight = CutHeight,
                TransferHeightPercent = TransferHeightPercent,
                Feed = Feed,
                LeadInFeed = LeadInFeed,
                EarlyOff = EarlyOff,
                MaxDiameter = MaxDiameter,
                WriteM50N = WriteM50N,
            };
    }
}
