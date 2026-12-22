using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Text.Json;
using OpenNest.PostSettings;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// Settings for the Hypertherm Phoenix post: the plasma process (cut-chart values) written
    /// before every contour, chosen by the nest's material and thickness.
    /// </summary>
    [PostSettingsSection(
        ProcessSection,
        0,
        Description = "The HPR260XD process for each material and thickness. A nest with no "
            + "matching row is refused."
    )]
    [PostSettingsSection(
        MarkingSection,
        1,
        Description = "How etch marks are written. Every mark on a plate is etched before its "
            + "first cut."
    )]
    public class PhoenixPostConfig
    {
        private const string ProcessSection = "Processes";
        private const string MarkingSection = "Marking";

        /// <summary>Thickness difference, in inches, still treated as the same thickness.</summary>
        public const double ThicknessTolerance = 0.001;

        /// <summary>Feed written before each etch mark, inches per minute.</summary>
        [DisplayName("Mark feed")]
        [Description("Feed written before each etch mark (in/min).")]
        [PostSetting(MarkingSection, 0, Minimum = 1)]
        public double MarkFeed { get; set; } = 120;

        [DisplayName("Process table")]
        [Description(
            "Cut-chart values for each material and thickness (inches). The first row whose "
                + "material matches the nest's (ignoring case) and whose thickness is within "
                + "0.001 in is posted. Several rows can share a material and thickness (for "
                + "example two amperages): the first row for a material and thickness is used; "
                + "move the row you want first."
        )]
        [PostSetting(ProcessSection, 0)]
        public List<PhoenixProcess> Processes { get; set; } = DefaultProcesses();

        /// <summary>
        /// The material and thickness's first process in table order, or null. Rows that share a
        /// material and thickness (other amps or a Fine Feature entry) are never chosen by Find.
        /// </summary>
        public PhoenixProcess Find(string materialName, double thickness) =>
            Processes?.FirstOrDefault(p =>
                p != null
                && string.Equals(
                    p.MaterialName?.Trim(),
                    materialName?.Trim(),
                    StringComparison.OrdinalIgnoreCase
                )
                && System.Math.Abs(p.Thickness - thickness) <= ThicknessTolerance
            );

        public static PhoenixPostConfig FromJson(
            string json,
            JsonSerializerOptions options = null
        ) =>
            JsonSerializer.Deserialize<PhoenixPostConfig>(json, options);

        /// <summary>The HPR260XD 130 A processes shipped with the post.</summary>
        public static List<PhoenixProcess> DefaultProcesses() =>
            new()
            {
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
            };
    }

    /// <summary>
    /// One plasma process: the G59 V502-V507 and V600-V604 values, the kerf and the feeds.
    /// </summary>
    public class PhoenixProcess
    {
        public string MaterialName { get; set; } = "";

        /// <summary>Thickness in inches.</summary>
        public double Thickness { get; set; }

        /// <summary>The thickness as the header names it, such as "1/4" or "11GA".</summary>
        public string ThicknessLabel { get; set; } = "";

        public double Amps { get; set; }

        /// <summary>V503: 1 mild steel, 2 stainless; may carry a suffix such as "1.99".</summary>
        public string MaterialCode { get; set; } = "";

        /// <summary>V505.</summary>
        public double GasCode { get; set; }

        /// <summary>V507.</summary>
        public double ThicknessCode { get; set; }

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

        /// <summary>Feed for outside contours and open cuts, inches per minute.</summary>
        public double ExternalFeed { get; set; }

        /// <summary>
        /// Feed for holes, inches per minute, used when <see cref="InternalFeedClasses"/> is empty.
        /// </summary>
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

        /// <summary>
        /// Hole feed by size, in order: the first class whose maximum size is at least the hole's
        /// size sets the hole feed to the external feed times its factor.
        /// </summary>
        [DisplayName("Hole feed classes")]
        [Description(
            "Hole feed by hole size (in): the first row whose maximum size is at least the "
                + "hole's diameter (or longest side) cuts it at the external feed times the "
                + "factor. A larger hole cuts at the external feed. Empty = every hole cuts at "
                + "the internal feed."
        )]
        public List<PhoenixFeedClass> InternalFeedClasses { get; set; } = new();

        /// <summary>Writes <c>M08 RT</c> when the next rapid crosses nothing already cut.</summary>
        [DisplayName("Retract to transfer height")]
        [Description(
            "End a cut with M08 RT (retract only to the transfer height) when the rapid to the "
                + "next cut crosses nothing already cut. Never after the last cut or around a "
                + "cut-off."
        )]
        public bool RetractToTransferHeight { get; set; }

        /// <summary>Cut small round holes with the <see cref="TrueHole"/> process.</summary>
        [DisplayName("Use True Hole")]
        [Description(
            "Cut round holes up to the True Hole maximum diameter with the True Hole process."
        )]
        public bool UseTrueHole { get; set; }

        /// <summary>The True Hole process for this material, thickness and amps, or null.</summary>
        [DisplayName("True Hole")]
        [Description("The True Hole cut-chart values. Empty = this process has no True Hole.")]
        [TypeConverter(typeof(ExpandableObjectConverter))]
        public PhoenixTrueHole TrueHole { get; set; }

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
        /// The copy keeps the amps, thickness code and Early Off; its external and internal feeds
        /// are the True Hole feed, and <see cref="WriteFeeds"/> is false when that feed is empty.
        /// </summary>
        public PhoenixProcess ForHole(bool isCircle, double diameter)
        {
            var hole = TrueHole;
            if (!UseTrueHole || hole == null || !isCircle || diameter > hole.MaxDiameter)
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
                EarlyOff = EarlyOff,
                RetractToTransferHeight = RetractToTransferHeight,
            };
        }
    }

    /// <summary>One hole feed class: holes up to <see cref="MaxSize"/> cut at a factor.</summary>
    public class PhoenixFeedClass
    {
        /// <summary>Largest hole size in the class, inches.</summary>
        [DisplayName("Maximum size")]
        [Description("Largest hole diameter (or longest side) in this class (in).")]
        public double MaxSize { get; set; }

        /// <summary>Hole feed as a fraction of the external feed.</summary>
        [DisplayName("Factor")]
        [Description("Hole feed as a fraction of the external feed, such as 0.6.")]
        public double Factor { get; set; } = 1.0;
    }

    /// <summary>
    /// The True Hole cut-chart values that replace the process's for small round holes.
    /// </summary>
    public class PhoenixTrueHole
    {
        /// <summary>V503, such as "1.99".</summary>
        [DisplayName("Material code")]
        [Description("V503 for True Hole, such as 1.99.")]
        public string MaterialCode { get; set; } = "1.99";

        /// <summary>V505.</summary>
        [DisplayName("Gas code")]
        [Description("V505 for True Hole.")]
        public double GasCode { get; set; }

        /// <summary>G43 kerf, inches.</summary>
        [DisplayName("Kerf")]
        [Description("Kerf for True Hole (in).")]
        public double Kerf { get; set; }

        /// <summary>V600.</summary>
        [DisplayName("Arc voltage")]
        public double ArcVoltage { get; set; }

        /// <summary>V601, seconds.</summary>
        [DisplayName("Pierce time")]
        public double PierceTime { get; set; }

        /// <summary>V602.</summary>
        [DisplayName("Pierce height %")]
        public double PierceHeightPercent { get; set; }

        /// <summary>V603, inches.</summary>
        [DisplayName("Cut height")]
        public double CutHeight { get; set; }

        /// <summary>V604.</summary>
        [DisplayName("Transfer height %")]
        public double TransferHeightPercent { get; set; }

        /// <summary>Feed for True Hole holes, inches per minute, or null for no F word.</summary>
        [DisplayName("Feed")]
        [Description("Feed for True Hole holes (in/min). Empty = the control's cut-chart feed.")]
        public double? Feed { get; set; }

        /// <summary>Largest hole diameter cut with True Hole, inches.</summary>
        [DisplayName("Maximum diameter")]
        [Description("Largest round hole cut with True Hole (in).")]
        public double MaxDiameter { get; set; }
    }
}
