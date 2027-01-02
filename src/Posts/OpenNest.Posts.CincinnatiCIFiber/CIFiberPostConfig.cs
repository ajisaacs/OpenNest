using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.PostSettings;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Configuration for the Cincinnati CI Fiber (TF5200 / nLight CLX) post-processor.
    /// All layer macro names, header variable names and the material code map are
    /// editable so the post can serve other CI Fiber tables, not only the 4020.
    /// </summary>
    [PostSettingsSection(
        MachineSection,
        0,
        Description = "Which CI Fiber table this configuration drives and the largest sheet it accepts."
    )]
    [PostSettingsSection(
        SheetsSection,
        1,
        Description = "How a nest with more than one sheet is written. The pallet change code is under Macros."
    )]
    [PostSettingsSection(
        MaterialSection,
        2,
        Description = "Maps OpenNest material names to the controller's V.E.MATERIAL code."
    )]
    [PostSettingsSection(
        OutputSection,
        3,
        Description = "Number format, units, and what the posted program includes."
    )]
    [PostSettingsSection(
        ConditionsSection,
        4,
        Description = "Which cutting condition each contour gets, by its size: small (L2), medium (L3) or large (L4). Cut-offs and common-line cuts always use large. The codes are under Macros."
    )]
    [PostSettingsSection(
        HeadLiftSection,
        5,
        Description = "How far the head lifts between cuts. The machine lifts it after every cut by the material's Z Lift, set on the control."
    )]
    [PostSettingsSection(
        MacrosSection,
        6,
        Description = "The codes a program calls, in the order it uses them. Click a code to change it. Each must exist on the machine."
    )]
    public class CIFiberPostConfig
    {
        private const string MachineSection = "Machine";
        private const string SheetsSection = "Sheets";
        private const string MaterialSection = "Material";
        private const string OutputSection = "Program output";
        private const string ConditionsSection = "Cutting conditions";
        private const string HeadLiftSection = "Head lift";
        private const string MacrosSection = "Macros";

        /// <summary>Emitted in the "( CONFIGURATION - ... )" header comment.</summary>
        [DisplayName("Configuration name")]
        [Description("Shown in the program header comment ( CONFIGURATION - ... ).")]
        [PostSetting(MachineSection, 0)]
        public string ConfigurationName { get; set; } = "CI FIBER 8K";

        /// <summary>
        /// Decimal places for posted coordinates and arc centers. Four keeps every arc's end
        /// within 0.0001 in of its radius; at three, small arcs can miss it by over 0.001 in,
        /// which the controller may reject. Header values keep the sample's three decimals.
        /// </summary>
        [DisplayName("Posted accuracy")]
        [Description("Decimal places for coordinates and arc centers. Fewer than 4 can leave small arcs ending off their radius by more than 0.001 in. Header values always use 3, as in the machine sample.")]
        [PostSetting(OutputSection, 0, Minimum = 0, Maximum = 6)]
        public int PostedAccuracy { get; set; } = 4;

        /// <summary>Value for V.E.UNIT when the nest is in inches.</summary>
        [DisplayName("Unit code (inches)")]
        [Description("V.E.UNIT value written for inch nests.")]
        [PostSetting(OutputSection, 1, Minimum = 0, Maximum = 99)]
        public int InchUnitCode { get; set; } = 1;

        /// <summary>
        /// Value for V.E.UNIT when the nest is in millimeters. The machine's macros read 0 as
        /// metric (G71) and 1 as inches.
        /// </summary>
        [DisplayName("Unit code (millimeters)")]
        [Description(
            "V.E.UNIT value written for millimeter nests. The machine's macros read 0 as metric. "
                + "No metric program has been run yet."
        )]
        [PostSetting(OutputSection, 2, Minimum = 0, Maximum = 99)]
        public int MetricUnitCode { get; set; } = 0;

        /// <summary>
        /// Write each sheet's weight as V.E.SHEET_WEIGHT, as every Cincinnati program seen does.
        /// The line is left out when the material's density is not known. This replaces
        /// "EmitSheetWeight", which wrote a weight of 0 and was off by default; settings saved
        /// under that name no longer turn the weight off.
        /// </summary>
        [DisplayName("Sheet weight")]
        [Description(
            "Write each sheet's weight (V.E.SHEET_WEIGHT), as Cincinnati's own programs do: pounds for inch nests, kilograms "
                + "for millimeter nests. Left out when the material has no density, on the nest or in Machine Configuration."
        )]
        [PostSetting(OutputSection, 3)]
        public bool WriteSheetWeight { get; set; } = true;

        /// <summary>
        /// Leave out etch marks (contours whose moves are all LayerType.Scribe). On by default:
        /// no etch mark has been run on the machine from this post yet, and a missing mark is harmless
        /// while a wrong one could cut into the part.
        /// </summary>
        [DisplayName("Leave out etch marks")]
        [Description(
            "Do not write etch marks. On until a test mark has been run on the machine: a wrong one could cut into the part. "
                + "Clear to write each part's marks before its holes and outside."
        )]
        [PostSetting(OutputSection, 4)]
        public bool SkipScribe { get; set; } = true;

        /// <summary>Maximum plate length (X) this configuration drives; 0 disables the check.</summary>
        [DisplayName("Maximum table X")]
        [Description("Largest plate length (X) this table accepts. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 1, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableX { get; set; } = 160.25;

        /// <summary>Maximum plate width (Y) this configuration drives; 0 disables the check.</summary>
        [DisplayName("Maximum table Y")]
        [Description("Largest plate width (Y) this table accepts. Posting a larger plate fails. 0 disables the check.")]
        [PostSetting(MachineSection, 2, Minimum = 0, Maximum = 10000, DecimalPlaces = 3)]
        public double MaxTableY { get; set; } = 81.25;

        /// <summary>
        /// Write each layout as its own program (NAME-1.nc, NAME-2.nc, ...), run once per
        /// plate quantity by the operator. This is the default, the form that has cut parts, and the
        /// one the control's screen can draw. When false, every sheet, repeats included, goes into
        /// one program with a pallet change between sheets. A nest with a single layout always posts
        /// to the chosen file name.
        /// </summary>
        [DisplayName("One program per sheet")]
        [Description(
            "On: each layout is saved as its own program (JOB.nc becomes JOB-1.nc, JOB-2.nc, ...) "
                + "and the operator runs it once per sheet. "
                + "Off: one program cuts every sheet, repeats included, with a pallet change between sheets, which "
                + "has not been tried on the machine. The control's screen then draws all the sheets on top of each other."
        )]
        [PostSetting(SheetsSection, 0)]
        public bool OneProgramPerSheet { get; set; } = true;

        /// <summary>
        /// The pallet change program on the control. Its pallet swap button and, when the swap option
        /// is on, its end macro run it too.
        /// </summary>
        internal const string ChangePalletProgram = "CHANGE_PALLET.NC";
        internal const string ChangePalletCall = "L " + ChangePalletProgram;

        /// <summary>The handbook's "Table In", which ends Cincinnati's August 2026 program.</summary>
        internal const string TableInCode = "M50";

        /// <summary>
        /// Line written to swap the pallets between two sheets of one program. After the last sheet
        /// the end macro swaps them when the control's own pallet swap option is on, so this code is
        /// never written there. Blank writes no pallet change, so a program of several sheets is
        /// refused.
        /// </summary>
        [Description(
            "Swaps the pallets between two sheets of one program: the waiting pallet comes in and the cut sheet goes out. "
                + "CHANGE_PALLET.NC is what the control's own pallet swap button runs. UNCONFIRMED between two cut sheets. "
                + "After the last sheet the end macro swaps them, if the control's pallet swap option is on. Blank refuses a "
                + "program of several sheets. Enter a program (NAME.NC), a macro (L#), or a whole line."
        )]
        [PostSetting(MacrosSection, 1)]
        [PostCode("Program", "Pallet change", "Swaps the pallets between two sheets")]
        [JsonConverter(typeof(CodeLineConverter))]
        public string PalletChangeCode { get; set; } = ChangePalletProgram;

        /// <summary>
        /// Stop (M00) before each pallet change until the operator presses start. The end macro swaps
        /// only when the operator has marked the waiting pallet ready; calling the pallet change
        /// directly skips that check.
        /// </summary>
        [DisplayName("Stop before each pallet change")]
        [Description(
            "The program stops (M00) before it swaps the pallets, until the operator presses start: check that the next "
                + "sheet is loaded and the area is clear. This pallet change does not wait for Pallet Ready, so clear this only "
                + "when every sheet is sure to be loaded in time."
        )]
        [PostSetting(SheetsSection, 1)]
        public bool PauseBeforePalletChange { get; set; } = true;

        /// <summary>
        /// Note in the header of a program of several sheets that the sheet change has not been
        /// run on the machine. Clear once it has.
        /// </summary>
        [DisplayName("Note that the sheet change is untried")]
        [Description(
            "Write a comment at the top of a program of several sheets saying the sheet change has not been tried on the "
                + "machine. Clear it once it has."
        )]
        [PostSetting(SheetsSection, 2)]
        public bool NoteUntriedSheetChange { get; set; } = true;

        /// <summary>
        /// The move to the zero the last program used, in the form the control's own programs move
        /// in machine coordinates: rotation off, absolute millimeters without a work offset, head
        /// up, then the rapid. The start macro saved that zero in millimeters.
        /// </summary>
        internal static readonly IReadOnlyList<string> LastZeroMove = new[]
        {
            "#ROTATION OFF",
            "G90 G71 G53",
            "G00 Z0",
            "G00 X V.E.X_WORK_OFFSET Y V.E.Y_WORK_OFFSET",
        };

        /// <summary>
        /// Move the head to the zero the last program used before the start macro takes the head's
        /// position as this program's zero. Left out of a restart. Run on the machine 12/31/2026.
        /// </summary>
        [DisplayName("Start at the last zero")]
        [Description(
            "Before the start macro, the head raises and moves to the zero the last program started from, so the "
                + "operator does not jog it to the sheet's corner. A restart skips the move. The head goes wherever the "
                + "last program started, so after a program started somewhere else, post once with this cleared and set "
                + "the head at the corner by hand."
        )]
        [PostSetting(SheetsSection, 3)]
        public bool StartAtLastZero { get; set; }

        /// <summary>
        /// Contours larger than this, in inches, get the large contour condition. See
        /// <see cref="CIFiberContourSize"/> for the measure. Millimeter nests are converted.
        /// Cincinnati's own programs use medium up to 0.83 in and large from 1 in.
        /// </summary>
        [DisplayName("Large contours above (in)")]
        [Description(
            "Contours larger than this get the large contour condition. The size is a circle's diameter, or for any other "
                + "closed shape the diameter of the circle with the same area (the longer side of an open path). Always in "
                + "inches, for millimeter nests too. UNCONFIRMED: Cincinnati's own programs use L3 up to 0.83 in and L4 "
                + "from 1 in; the limit between is a guess."
        )]
        [PostSetting(ConditionsSection, 0, Minimum = 0, Maximum = 100, DecimalPlaces = 4)]
        public double LargeAboveDiameter { get; set; } = 0.9;

        // The limit's default until a Cincinnati nest was seen cutting a 0.83 in contour as medium.
        private const double FirstLargeAboveDiameter = 0.75;

        /// <summary>
        /// Contours up to this size, in inches, get the small contour condition; those between it
        /// and <see cref="LargeAboveDiameter"/> get medium. Cincinnati's own programs use small up to
        /// 0.3 in and medium from 0.4 in.
        /// </summary>
        [DisplayName("Small contours up to (in)")]
        [Description(
            "Contours up to this size get the small contour condition; sizes between this and \"Large contours above\" get "
                + "medium. UNCONFIRMED: Cincinnati's own programs use L2 up to 0.3 in and L3 from 0.4 in; the limit "
                + "between is a guess. Set both limits the same to leave medium out."
        )]
        [PostSetting(ConditionsSection, 1, Minimum = 0, Maximum = 100, DecimalPlaces = 4)]
        public double SmallUpToDiameter { get; set; } = 0.375;

        /// <summary>Skippable global subroutine with the large contour cutting parameters.</summary>
        [Description(
            "Large contour cutting parameters. Called before the lead-in of a large contour, and for cut-offs and "
                + "common-line cuts."
        )]
        [PostSetting(MacrosSection, 6)]
        [PostCode("Each cut", "Pierce and cut, large", "Contours over the large limit, and cut-offs")]
        public string LayerLarge { get; set; } = "L4";

        /// <summary>Skippable global subroutine with the medium contour cutting parameters.</summary>
        [Description(
            "Medium contour cutting parameters. Called before the lead-in of a medium contour, as in Cincinnati's "
                + "calibration program."
        )]
        [PostSetting(MacrosSection, 5)]
        [PostCode("Each cut", "Pierce and cut, medium", "Contours between the two limits")]
        public string LayerMedium { get; set; } = "L3";

        /// <summary>Skippable global subroutine with the small contour cutting parameters.</summary>
        [Description("Small contour cutting parameters. Called before the lead-in of a small contour.")]
        [PostSetting(MacrosSection, 4)]
        [PostCode("Each cut", "Pierce and cut, small", "Contours up to the small limit")]
        public string LayerSmall { get; set; } = "L2";

        /// <summary>
        /// Skippable global subroutine that prepares a through-cut (pierce heights, focus, head lift),
        /// called before the rapid to it and once more before the end macro. The pierce itself is in
        /// the condition macro.
        /// </summary>
        [Description(
            "Gets the next cut ready (pierce heights, focus, head lift). The pierce itself is in L2, L3 "
                + "and L4. Called before the rapid to each through-cut and before the end macro."
        )]
        [PostSetting(MacrosSection, 3)]
        [PostCode("Each cut", "Setup", "Gets the next cut ready")]
        public string LayerCancel { get; set; } = "L0";

        /// <summary>
        /// Skippable global subroutine for the cool point, called after each lead-in where Cincinnati's
        /// programs call it: the laser goes off and on again there when the material asks for it.
        /// </summary>
        [Description(
            "Called after the lead-in of each cut. For a material with the cool point on, the laser goes off there for the "
                + "material's delay and on again; for others it does nothing."
        )]
        [PostSetting(MacrosSection, 7)]
        [PostCode("Each cut", "Cool point", "Beam off, a wait, beam on, if the material asks")]
        public string LayerCut { get; set; } = "L6";

        /// <summary>Skippable global subroutine at the end of each contour: laser and gas off, compensation canceled, head lifted.</summary>
        [Description(
            "Called at the end of each contour and etch mark: laser and gas off, compensation canceled, and the head lifted by "
                + "the material's lift height."
        )]
        [PostSetting(MacrosSection, 8)]
        [PostCode("Each cut", "End of cut", "Beam and gas off, lifts the head; also ends a mark")]
        public string LayerCutEnd { get; set; } = "ZHSOFF";

        /// <summary>
        /// Skippable global subroutine with the etch (marking) setup, written before an etch mark's
        /// rapid in place of <see cref="LayerCancel"/>.
        /// </summary>
        [Description(
            "Etch setup (mark height, focus, head lift). Called before the rapid to each etch mark, in place of L0."
        )]
        [PostSetting(MacrosSection, 9)]
        [PostCode("Etching", "Setup", "Gets the next mark ready")]
        public string LayerEtchStart { get; set; } = "L1";

        /// <summary>Skippable global subroutine that runs the etch (marking), written after the rapid to the mark.</summary>
        [Description(
            "Lowers the head and turns the laser on with the material's marking power and speed, with no pierce. Called after "
                + "the rapid to each etch mark, before its moves."
        )]
        [PostSetting(MacrosSection, 10)]
        [PostCode("Etching", "Etch", "Marks the part, with no pierce")]
        public string LayerEtch { get; set; } = "L7";

        /// <summary>External program called once at program start.</summary>
        [Description("Program called once at the start (L name). It takes the head's position as the sheet's zero.")]
        [PostSetting(MacrosSection, 0)]
        [PostCode("Program", "Start", "Takes the head's position as the sheet's zero")]
        public string ProgramStartMacro { get; set; } = "PROGRAMSTART.NC";

        /// <summary>External program called after the last sheet.</summary>
        [Description(
            "Program called after the last sheet (L name). It raises the head, and swaps the pallets "
                + "when the control's pallet swap option is on and the waiting pallet is marked ready."
        )]
        [PostSetting(MacrosSection, 2)]
        [PostCode("Program", "End", "Raises the head, then swaps pallets if that is on")]
        public string ProgramEndMacro { get; set; } = "PROGRAMEND.NC";

        /// <summary>Block that locks the head height before a cut-off overcuts past the far sheet edge.</summary>
        [Description(
            "Enter a macro (L#) or a whole line. Stops height following before a cut-off runs past the far sheet edge. The control's own macro is "
                + "L16, not yet tried from OpenNest. With Lock or Unlock not set, the overcut is left out "
                + "and the cut stops at the nominal edge, with a warning when posting."
        )]
        [PostSetting(MacrosSection, 11)]
        [PostCode("Head height", "Lock", "Holds the height at the far sheet edge")]
        [JsonConverter(typeof(CodeLineConverter))]
        public string HeadHeightLockCode { get; set; } = "";

        /// <summary>
        /// Block that releases the head height lock when a cut-off started at the far edge is back over
        /// the sheet. A cut-off that ends past the edge has no sheet to follow, so it ends locked.
        /// </summary>
        [Description(
            "Enter a macro (L#) or a whole line. Starts height following again, only for a cut-off that starts at the far edge, once it is back "
                + "over the sheet. A cut-off that ends past the edge ends locked. The control's own macro is "
                + "L15, not yet tried from OpenNest. With Lock or Unlock not set, the overcut is left "
                + "out and the cut stops at the nominal edge, with a warning when posting."
        )]
        [PostSetting(MacrosSection, 12)]
        [PostCode("Head height", "Unlock", "Follows the sheet again")]
        [JsonConverter(typeof(CodeLineConverter))]
        public string HeadHeightUnlockCode { get; set; } = "";

        /// <summary>
        /// How far inside the nominal far sheet edge the head height is locked, in inches, so a sheet
        /// a little short of nominal is still under the nozzle. The control's skeleton programs use 10 mm.
        /// </summary>
        [DisplayName("Lock before edge (in)")]
        [Description(
            "How far before the far sheet edge the head height is locked, in inches, so a sheet that is "
                + "a little short is still under the nozzle. Used only when Lock and Unlock are both set."
        )]
        [PostSetting(MacrosSection, 14, Minimum = 0, Maximum = 12, DecimalPlaces = 3)]
        public double HeadHeightLockDistance
        {
            get => _headHeightLockDistance;
            set => _headHeightLockDistance = System.Math.Max(0, value);
        }

        private double _headHeightLockDistance = 0.4;

        /// <summary>
        /// Block that raises the head higher before a rapid Plan Cutting marked to raise it: over parts
        /// already cut, or a long rapid (<see cref="OpenNest.CNC.HeadRaise"/>). Blank by default: the
        /// cut end macro already lifts the head after every cut, by the material's lift height.
        /// </summary>
        [Description(
            "Optional. The machine already lifts the head after every cut (ZHSOFF), by the material's "
                + "lift height. Enter a macro (L#) or a whole line only to go higher before a rapid Plan Cutting marks: over "
                + "parts already cut, or longer than \"Safety raise rapids over\" in Cutting Parameters. "
                + "Blank writes nothing extra."
        )]
        [PostSetting(MacrosSection, 13)]
        [PostCode("Head height", "Extra raise", "Goes higher before the rapids that need it")]
        [JsonConverter(typeof(CodeLineConverter))]
        public string HeadRaiseCode { get; set; } = "";

        /// <summary>
        /// Lift the head by <see cref="ShortTravelLift"/> instead of the material's lift when the
        /// next cut is close and nothing already cut lies between (<see cref="CIFiberShortTravels"/>).
        /// Off by default: not yet run on the machine.
        /// </summary>
        [DisplayName("Lift less on short travels")]
        [Description(
            "The head lifts only by \"Short travel lift\" when the next cut is close and the way there passes over nothing "
                + "already cut. Every other travel keeps the material's lift, and so do etch marks, cut-offs and common "
                + "lines. Not yet tried on the machine: a part tipped up beside the path can still be hit, so dry run it "
                + "with the laser off, then try scrap."
        )]
        [PostSetting(HeadLiftSection, 0)]
        public bool LowerLiftOnShortTravels { get; set; }

        /// <summary>The lift on a short travel, in inches, for millimeter nests too.</summary>
        [DisplayName("Short travel lift (in)")]
        [Description(
            "How far the head lifts on a short travel, always in inches. It replaces the material's lift, so keep "
                + "it below that. Most materials pierce at 0.4 in or higher, so with less than that the head may still rise "
                + "when it gets there. Used only with \"Lift less on short travels\" on."
        )]
        [PostSetting(HeadLiftSection, 1, Minimum = SmallestShortTravelLift, Maximum = LargestShortTravelLift, DecimalPlaces = 3)]
        public double ShortTravelLift
        {
            get => _shortTravelLift;
            set => _shortTravelLift = System.Math.Clamp(value, SmallestShortTravelLift, LargestShortTravelLift);
        }

        private double _shortTravelLift = 0.25;

        // Well clear of the 0.02 to 0.04 in the head cuts at, so a mistyped 0 never drags the nozzle.
        private const double SmallestShortTravelLift = 0.1;

        // The lift most materials have already.
        private const double LargestShortTravelLift = 1;

        /// <summary>The longest travel, in inches, that counts as short.</summary>
        [DisplayName("Short travels up to (in)")]
        [Description(
            "The longest travel that counts as short, from the end of one cut to the next pierce, always in inches. "
                + "Used only with \"Lift less on short travels\" on."
        )]
        [PostSetting(HeadLiftSection, 2, Minimum = 0, Maximum = 200, DecimalPlaces = 3)]
        public double ShortTravelUpTo { get; set; } = 2;

        /// <summary>Whether the head-raise block is set.</summary>
        public bool HasHeadRaiseCode() => !string.IsNullOrWhiteSpace(HeadRaiseCode);

        /// <summary>Whether both head-height lock blocks are set.</summary>
        public bool HasHeadHeightLockCodes() =>
            !string.IsNullOrWhiteSpace(HeadHeightLockCode) && !string.IsNullOrWhiteSpace(HeadHeightUnlockCode);

        /// <summary>
        /// Material name (case-insensitive) to machine material code map for
        /// V.E.MATERIAL. A key of the form "name, gas" ("Mild Steel, Air") is the code for that
        /// material cut with that assist gas; a key without a gas serves every gas that has no
        /// row of its own (see <see cref="ResolveMaterialCode"/>). The setter re-keys any assigned
        /// map (including one deserialized from JSON, which is case-sensitive) case-insensitively;
        /// if names collide by case, the later entry wins.
        /// </summary>
        [DisplayName("Material codes")]
        [Description(
            "Material name (not case-sensitive) and the code written to V.E.MATERIAL. For a material cut with more than one "
                + "assist gas, add a row per gas with the gas after a comma (\"Mild Steel, O2\"); the gas comes from the "
                + "nest, else from the thickness in Machine Configuration. A row without a gas is used for any gas that has "
                + "no row of its own. The control's library has MSN (mild steel, nitrogen), MS (mild steel, oxygen), "
                + "SSN (stainless, nitrogen) and AL (aluminum, nitrogen)."
        )]
        [PostSetting(MaterialSection, 0, KeyHeader = "Material name", ValueHeader = "Machine code")]
        public Dictionary<string, string> MaterialCodes
        {
            get => _materialCodes;
            set => _materialCodes = IgnoreCase(value);
        }

        private Dictionary<string, string> _materialCodes = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Mild Steel"] = "MSN",
            ["Mild Steel, O2"] = "MS",
            ["Stainless Steel"] = "SSN",
            ["Aluminum"] = "AL",
        };

        private static Dictionary<string, string> IgnoreCase(Dictionary<string, string> map)
        {
            if (map == null || map.Comparer == StringComparer.OrdinalIgnoreCase)
                return map;

            var copy = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in map)
                copy[entry.Key] = entry.Value;
            return copy;
        }

        /// <summary>V.E.MATERIAL code for a nest with no material name.</summary>
        [DisplayName("Default material code")]
        [Description(
            "Code used when the nest has no material. A named material missing from the table above is refused rather than posted with this code, so stainless or aluminum is never cut as steel."
        )]
        [PostSetting(MaterialSection, 1)]
        public string DefaultMaterialCode { get; set; } = "MSN";

        /// <summary>
        /// The V.E.MATERIAL code for <paramref name="materialName"/> cut with
        /// <paramref name="assistGas"/>, or null when a named material has no mapping (or an
        /// unnamed one has no default): the caller must refuse. The row for the material and gas
        /// ("Mild Steel, Air") wins; without one, or without a gas, the material's own row is
        /// used, so a table that names no gas posts as it did before gases were read.
        /// </summary>
        public string ResolveMaterialCode(string materialName, string assistGas = null)
        {
            string code = null;
            if (string.IsNullOrWhiteSpace(materialName))
                code = DefaultMaterialCode;
            else if (string.IsNullOrWhiteSpace(assistGas) || !TryMaterialCode($"{materialName}, {assistGas}", out code))
                TryMaterialCode(materialName, out code);

            return string.IsNullOrWhiteSpace(code) ? null : code;
        }

        // Finds a row by its key, ignoring case and the spaces around each comma, so
        // "Mild Steel,air" and "Mild Steel, Air" are one row. A row with a blank code counts
        // as no row.
        private bool TryMaterialCode(string key, out string code)
        {
            code = null;
            if (MaterialCodes == null)
                return false;

            var wanted = MaterialKey(key);
            foreach (var entry in MaterialCodes)
            {
                if (string.IsNullOrWhiteSpace(entry.Value)
                    || !string.Equals(MaterialKey(entry.Key), wanted, StringComparison.OrdinalIgnoreCase))
                    continue;
                code = entry.Value;
                return true;
            }
            return false;
        }

        private static string MaterialKey(string key)
        {
            var parts = (key ?? "").Split(',');
            for (var i = 0; i < parts.Length; i++)
                parts[i] = parts[i].Trim();
            return string.Join(", ", parts);
        }

        /// <summary>
        /// Throws if the plate exceeds the configured table envelope.
        /// Zero limits disable the check.
        /// </summary>
        public void ValidateTableSize(double lengthX, double widthY) =>
            TableSize.EnsureFits(lengthX, widthY, MaxTableX, MaxTableY);

        /// <summary>The cutting-condition macro for a contour of <paramref name="inches"/> size.</summary>
        public string ConditionFor(double inches)
        {
            if (inches > LargeAboveDiameter + SizeTolerance)
                return LayerLarge;
            return inches > SmallUpToDiameter + SizeTolerance ? LayerMedium : LayerSmall;
        }

        /// <summary>The line that calls one of the machine's macros, such as <c>/L "L4"</c>.</summary>
        internal static string MacroCall(string name) => $"/L \"{name}\"";

        /// <summary>
        /// The text written for a pallet change or head height code. A macro's name alone ("L16") and a
        /// program's ("CHANGE_PALLET.NC") are called like those in the other settings; anything else,
        /// such as an M code or a whole line, is written as typed.
        /// </summary>
        internal static string CodeLine(string code)
        {
            if (MacroName.IsMatch(code ?? ""))
                return MacroCall(code.Trim().ToUpperInvariant());
            return ProgramName.IsMatch(code ?? "") ? $"L {code.Trim()}" : code;
        }

        /// <summary>
        /// The name a whole line calls, when <see cref="CodeLine"/> would write that same line for it;
        /// otherwise the code unchanged.
        /// </summary>
        internal static string CodeName(string line)
        {
            var name = CalledName.Match(line ?? "").Groups["name"].Value;
            return name.Length > 0 && CodeLine(name) == line.Trim() ? name : line;
        }

        private static readonly Regex CalledName = new(@"^\s*(/L ""(?<name>[^""]+)""|L (?<name>\S+))\s*$", RegexOptions.CultureInvariant);

        private static readonly Regex ProgramName = new(@"^\s*[^\s/""]+\.NC\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex MacroName = new(@"^\s*L[0-9]+\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// A called program's name without the "L" someone may type in front of it, as the pallet code
        /// needs; written as typed it would give "L L NAME".
        /// </summary>
        internal static string CallName(string name) => TypedCall.Replace(name ?? "", "").Trim();

        private static readonly Regex TypedCall = new(@"^\s*/?\s*L\s+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// Reads saved settings, including names since retired. The conditions were first saved as
        /// fast and slow: "LayerFast" and "LayerSlow" become <see cref="LayerLarge"/> and
        /// <see cref="LayerSmall"/>. Before conditions went by size, "LayerExteriorLeadin", the
        /// perimeter macro, becomes <see cref="LayerLarge"/>, and "LayerInteriorLeadin", the macro
        /// for every hole, becomes <see cref="LayerSmall"/>, so it now reaches small contours only:
        /// a saved L2 no longer slows large holes, and a name the shop changed on purpose is kept.
        /// A newer name wins over an older one saved beside it. Limits saved as "LargeAboveSize",
        /// "SmallUpToSize", "FastAboveSize" or "SlowUpToSize" measured a contour's narrow width, so
        /// they are dropped for the defaults. Settings from before
        /// <see cref="LargeAboveDiameter"/> also saved the M50 every one of them started with, which
        /// becomes the current default, and settings from before <see cref="PauseBeforePalletChange"/>
        /// lose a large limit saved at its first default.
        /// </summary>
        public static CIFiberPostConfig FromJson(string json, JsonSerializerOptions options = null)
        {
            var config = JsonSerializer.Deserialize<CIFiberPostConfig>(json, options);
            if (config == null)
                return null;

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            config.LayerLarge = RetiredName(root, nameof(LayerLarge), "LayerFast", "LayerExteriorLeadin") ?? config.LayerLarge;
            config.LayerSmall = RetiredName(root, nameof(LayerSmall), "LayerSlow", "LayerInteriorLeadin") ?? config.LayerSmall;

            var beforeChangePalletCall = !root.TryGetProperty(nameof(LargeAboveDiameter), out _);
            if (beforeChangePalletCall && config.PalletChangeCode?.Trim() == TableInCode)
                config.PalletChangeCode = ChangePalletProgram;

            // Saving writes every setting, so older settings hold the old default whether chosen or not.
            var beforeNewLimit = !root.TryGetProperty(nameof(PauseBeforePalletChange), out _);
            if (beforeNewLimit && config.LargeAboveDiameter == FirstLargeAboveDiameter)
                config.LargeAboveDiameter = new CIFiberPostConfig().LargeAboveDiameter;
            return config;
        }

        // The name saved under the newest retired name present, or null when the current name is
        // saved or no retired one holds a name.
        private static string RetiredName(JsonElement root, string name, params string[] retired)
        {
            if (root.TryGetProperty(name, out _))
                return null;
            foreach (var oldName in retired)
            {
                if (root.TryGetProperty(oldName, out var old))
                    return old.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(old.GetString())
                        ? old.GetString()
                        : null;
            }
            return null;
        }

        // Coordinates rounded to a program's three decimals move a hole's size by up to about 0.0015
        // in, and the limits are common hole sizes.
        private const double SizeTolerance = 0.002;
    }
}
