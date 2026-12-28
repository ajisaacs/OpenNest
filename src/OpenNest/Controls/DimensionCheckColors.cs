using System.Drawing;
using OpenNest.Dimensions;

namespace OpenNest.Controls
{
    /// <summary>
    /// The color that says how a file's dimension compares with its geometry, on the dark CAD
    /// view and in the Dimension Check window's white list.
    /// </summary>
    internal static class DimensionCheckColors
    {
        internal static readonly Color Matches = Color.FromArgb(110, 190, 255);
        internal static readonly Color Differs = Color.FromArgb(255, 95, 85);

        /// <summary>
        /// Drawn to a scale, across a shortened view, or marked not to scale.
        /// </summary>
        internal static readonly Color Scaled = Color.FromArgb(255, 150, 50);

        /// <summary>Not verified, never shown as a match.</summary>
        internal static readonly Color NotVerified = Color.FromArgb(180, 200, 200, 200);

        internal static Color OnView(DimensionFinding finding) =>
            Pick(finding, Matches, Differs, Scaled, NotVerified);

        internal static Color InList(DimensionFinding finding) =>
            Pick(
                finding,
                Color.FromArgb(0, 95, 175),
                Color.FromArgb(200, 30, 30),
                Color.FromArgb(175, 85, 0),
                SystemColors.GrayText);

        private static Color Pick(
            DimensionFinding finding, Color matches, Color differs, Color scaled, Color unknown) =>
            finding switch
            {
                { Status: DimensionStatus.Differs } => differs,
                { Status: DimensionStatus.NotToScale or DimensionStatus.Shortened } => scaled,
                { Status: DimensionStatus.Matches, Scale: not null } => scaled,
                { Status: DimensionStatus.Matches } => matches,
                _ => unknown,
            };
    }
}
