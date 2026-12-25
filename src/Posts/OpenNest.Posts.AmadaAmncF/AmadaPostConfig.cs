using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using OpenNest.PostSettings;

namespace OpenNest.Posts.AmadaAmncF
{
    /// <summary>One entry of the control's cutting parameter database, as <c>M102</c> names it.</summary>
    public sealed class AmadaMaterial
    {
        [DisplayName("Material")]
        [Description("The nest's material name.")]
        public string MaterialName { get; set; } = "";

        [DisplayName("Thickness (in)")]
        [Description("The nest's thickness in inches, for millimeter nests too.")]
        public double Thickness { get; set; }

        [DisplayName("Name on the control")]
        [Description("The material table's name on the control, exactly as it is there (M102).")]
        public string AmadaName { get; set; } = "";
    }

    /// <summary>
    /// Settings for the Amada AMNC-F post. Feeds, power, gas, kerf and pierce come from the
    /// control's own cutting parameter database, so there are none here.
    /// </summary>
    [PostSettingsSection(MaterialSection, 0,
        Description = "The control's material table for each material and thickness. A nest with no row here is refused.")]
    [PostSettingsSection(ConditionsSection, 1,
        Description = "Which of a material table's ten cut conditions (E1 to E10) each kind of cut uses.")]
    [PostSettingsSection(OutputSection, 2, Description = "How the program is numbered and labeled.")]
    [PostSettingsSection(MachineSection, 3, Description = "The machine's home position and table size.")]
    public sealed class AmadaPostConfig
    {
        private const string MaterialSection = "Materials";
        private const string ConditionsSection = "Cut conditions";
        private const string OutputSection = "Program output";
        private const string MachineSection = "Machine";

        /// <summary>Thickness difference, in inches, still treated as the same thickness.</summary>
        public const double ThicknessTolerance = 0.001;

        public const int MaxCondition = 10;

        /// <summary>The highest program number the control takes.</summary>
        public const int MaxProgramNumber = 8999;

        [DisplayName("Material tables")]
        [Description("The control's material table name for each material and thickness. The names must match the "
            + "control's cutting parameter database; the shipped row is only the manual's example.")]
        [PostSetting(MaterialSection, 0)]
        public List<AmadaMaterial> Materials { get; set; } = new()
        {
            new AmadaMaterial { MaterialName = "Stainless Steel", Thickness = 0.078, AmadaName = "SUS0.078" },
        };

        [DisplayName("Outside cuts (E)")]
        [Description("Cut condition for outside edges, cut-offs and open cuts.")]
        [PostSetting(ConditionsSection, 0, Minimum = 1, Maximum = MaxCondition)]
        public int OutsideCondition { get; set; } = 1;

        [DisplayName("Holes (E)")]
        [Description("Cut condition for holes and cutouts.")]
        [PostSetting(ConditionsSection, 1, Minimum = 1, Maximum = MaxCondition)]
        public int HoleCondition { get; set; } = 1;

        [DisplayName("Etch marks (E)")]
        [Description("Cut condition that etches without cutting through. 0 leaves etch marks out. Set it only to a "
            + "condition you know marks the surface: any other cuts the marks into the part.")]
        [PostSetting(ConditionsSection, 2, Minimum = 0, Maximum = MaxCondition)]
        public int MarkCondition { get; set; }

        [DisplayName("First program number (O)")]
        [Description("The first sheet's program number, 1 to 8999; each further sheet gets the next one.")]
        [PostSetting(OutputSection, 0, Minimum = 1, Maximum = MaxProgramNumber)]
        public int FirstProgramNumber { get; set; } = 1;

        [DisplayName("Note that the post is untried")]
        [Description("Write a comment at the top of each program saying the post hasn't been run on a machine. Clear "
            + "it once it has.")]
        [PostSetting(OutputSection, 1)]
        public bool NoteNotRunOnMachine { get; set; } = true;

        [DisplayName("Home X (in)")]
        [Description("The machine's X home position in inches, written as G92. 0 in both boxes writes G130 instead, "
            + "which sends the axes home to set the coordinates.")]
        [PostSetting(MachineSection, 0, Minimum = 0, Maximum = 10000, DecimalPlaces = 4)]
        public double HomeX { get; set; }

        [DisplayName("Home Y (in)")]
        [Description("The machine's Y home position in inches, written as G92. 0 in both boxes writes G130 instead.")]
        [PostSetting(MachineSection, 1, Minimum = 0, Maximum = 10000, DecimalPlaces = 4)]
        public double HomeY { get; set; }

        [DisplayName("Maximum table X")]
        [Description("Largest plate length (X) the table takes, in the nest's units. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 2, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableX { get; set; }

        [DisplayName("Maximum table Y")]
        [Description("Largest plate width (Y) the table takes, in the nest's units. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 3, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableY { get; set; }

        /// <summary>The first row for the material and thickness (inches), or null.</summary>
        public AmadaMaterial Find(string material, double thicknessInches) =>
            Materials?.FirstOrDefault(row => row != null
                && string.Equals(row.MaterialName?.Trim(), material?.Trim(), StringComparison.OrdinalIgnoreCase)
                && System.Math.Abs(row.Thickness - thicknessInches) <= ThicknessTolerance);
    }
}
