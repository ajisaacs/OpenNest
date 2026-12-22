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
                + "0.001 in is posted."
        )]
        [PostSetting(ProcessSection, 0)]
        public List<PhoenixProcess> Processes { get; set; } = DefaultProcesses();

        /// <summary>The material and thickness's first process, or null.</summary>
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

        /// <summary>Feed for holes, inches per minute.</summary>
        public double InternalFeed { get; set; }
    }
}
