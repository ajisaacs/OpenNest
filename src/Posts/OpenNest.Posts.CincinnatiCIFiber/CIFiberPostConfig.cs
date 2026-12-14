using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text.Json;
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
        Description = "How a nest with more than one sheet is written, and the code that swaps pallets."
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
        Description = "Which cutting condition each contour gets, by its size: fast for large ones, medium, or slow for small holes. Cut-offs and common-line cuts always use fast."
    )]
    [PostSettingsSection(
        MacrosSection,
        5,
        Description = "Controller subroutines called around each contour and at program start and end. They must exist on the machine."
    )]
    public class CIFiberPostConfig
    {
        private const string MachineSection = "Machine";
        private const string SheetsSection = "Sheets";
        private const string MaterialSection = "Material";
        private const string OutputSection = "Program output";
        private const string ConditionsSection = "Cutting conditions";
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
        /// Value for V.E.UNIT when the nest is in millimeters. The TF5200
        /// metric unit code is unconfirmed; adjust if the controller rejects 0.
        /// </summary>
        [DisplayName("Unit code (millimeters)")]
        [Description("V.E.UNIT value written for millimeter nests. Unconfirmed on the controller.")]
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
        /// the etch macros are unconfirmed, and a missing mark is harmless while a wrong macro
        /// could cut the mark into the part.
        /// </summary>
        [DisplayName("Leave out etch marks")]
        [Description(
            "Do not write etch marks. On until Cincinnati confirms the etch macros (see Macros): a wrong one could cut the mark into the part. "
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
        /// Write each layout as its own program (NAME-1.cnc, NAME-2.cnc, ...), run once per
        /// plate quantity by the operator. When false (the default), every sheet, repeats
        /// included, goes into one program with a pallet change between sheets. A nest with a
        /// single layout always posts to the chosen file name.
        /// </summary>
        [DisplayName("One program per sheet")]
        [Description(
            "Off: one program cuts every sheet, repeats included, with a pallet change between sheets. "
                + "On: each layout is saved as its own program (JOB.cnc becomes JOB-1.cnc, JOB-2.cnc, ...) "
                + "and the operator runs it once per sheet."
        )]
        [PostSetting(SheetsSection, 0)]
        public bool OneProgramPerSheet { get; set; } = false;

        /// <summary>
        /// Line written to swap pallets: between sheets in a single program and, with
        /// <see cref="PalletChangeAtEnd"/>, after the last sheet. Cincinnati's CNC Codes Handbook
        /// calls M50 "Table In" and M51 "Table Out"; the machine owner reads M50 as the swap: the
        /// waiting pallet moves into the laser, which sends the cut pallet out. Not yet confirmed
        /// by Cincinnati. Blank writes no pallet change, so a program of several sheets is refused.
        /// </summary>
        [DisplayName("Pallet change code")]
        [Description(
            "Swaps pallets. M50 (Table In) should bring the waiting pallet in and send the cut sheet out, so load "
                + "the waiting pallet first. UNCONFIRMED by Cincinnati. Blank writes no pallet change, and a "
                + "program of several sheets is refused."
        )]
        [PostSetting(SheetsSection, 1)]
        public string PalletChangeCode { get; set; } = "M50";

        /// <summary>Also swap pallets after the last sheet, as Cincinnati's August 2026 program does.</summary>
        [DisplayName("Pallet change after last sheet")]
        [Description(
            "Also swap pallets at the end of the program. Cincinnati's August 2026 program does; their October 2026 samples do not."
        )]
        [PostSetting(SheetsSection, 2)]
        public bool PalletChangeAtEnd { get; set; } = true;

        /// <summary>
        /// Between sheets, call the end macro before the pallet change and the start macro after
        /// it, as running one program per sheet back to back would. Unconfirmed.
        /// </summary>
        [DisplayName("End and start macros between sheets")]
        [Description(
            "In a program of several sheets, call the end macro before each pallet change and the start macro after it, "
                + "as separate programs would. UNCONFIRMED by Cincinnati."
        )]
        [PostSetting(SheetsSection, 3)]
        public bool EndStartMacrosBetweenSheets { get; set; } = true;

        /// <summary>
        /// Write the V.E.* sheet values (material, thickness, size, unit) again after each pallet
        /// change. Needed when the sheets are different sizes. Unconfirmed.
        /// </summary>
        [DisplayName("Sheet values between sheets")]
        [Description(
            "In a program of several sheets, write the material, thickness, sheet size and unit again after each pallet "
                + "change. Without it, sheets of different sizes cannot share a program. UNCONFIRMED by Cincinnati."
        )]
        [PostSetting(SheetsSection, 4)]
        public bool SheetValuesBetweenSheets { get; set; } = true;

        /// <summary>
        /// Note in the header of a program of several sheets that the sheet change has not been
        /// run on the machine. Clear once it has.
        /// </summary>
        [DisplayName("Note that the sheet change is untried")]
        [Description(
            "Write a comment at the top of a program of several sheets saying the sheet change has not been tried on the "
                + "machine. Clear it once it has."
        )]
        [PostSetting(SheetsSection, 5)]
        public bool NoteUntriedSheetChange { get; set; } = true;

        /// <summary>
        /// Contours larger than this, in inches, get the fast condition. See
        /// <see cref="CIFiberContourSize"/> for the measure. Millimeter nests are converted.
        /// </summary>
        [DisplayName("Fast above (in)")]
        [Description(
            "Contours larger than this get the fast condition. The size is a circle's diameter, or the width across the narrow "
                + "way of any other closed shape (the length of an open path). Always in inches, for millimeter nests too."
        )]
        [PostSetting(ConditionsSection, 0, Minimum = 0, Maximum = 100, DecimalPlaces = 4)]
        public double FastAboveSize { get; set; } = 0.2;

        /// <summary>
        /// Contours up to this size, in inches, get the slow condition; those between it and
        /// <see cref="FastAboveSize"/> get medium. Unconfirmed. The default equals the fast limit,
        /// so medium is not used: Cincinnati's own program cuts its 0.15 in holes with L2, though
        /// another CAM system's table would give them L3, and no source states a slow limit.
        /// </summary>
        [DisplayName("Slow up to (in)")]
        [Description(
            "Contours up to this size get the slow condition; sizes between this and \"Fast above\" get medium. UNCONFIRMED: "
                + "Cincinnati has not given this limit. At 0.2, the same as \"Fast above\", medium is never used, which matches "
                + "Cincinnati's own program (0.15 in holes cut slow)."
        )]
        [PostSetting(ConditionsSection, 1, Minimum = 0, Maximum = 100, DecimalPlaces = 4)]
        public double SlowUpToSize { get; set; } = 0.2;

        /// <summary>Skippable global subroutine for large contours, cut-offs and common lines.</summary>
        [DisplayName("Fast condition (L4)")]
        [Description("Called before the lead-in of a large contour, and for cut-offs and common-line cuts.")]
        [PostSetting(ConditionsSection, 2)]
        public string LayerFast { get; set; } = "L4";

        /// <summary>Skippable global subroutine for medium contours.</summary>
        [DisplayName("Medium condition (L3)")]
        [Description("Called before the lead-in of a medium contour. Taken from another CAM system's settings; not seen in a Cincinnati program.")]
        [PostSetting(ConditionsSection, 3)]
        public string LayerMedium { get; set; } = "L3";

        /// <summary>Skippable global subroutine for small contours.</summary>
        [DisplayName("Slow condition (L2)")]
        [Description("Called before the lead-in of a small contour.")]
        [PostSetting(ConditionsSection, 4)]
        public string LayerSlow { get; set; } = "L2";

        /// <summary>Skippable global subroutine used to cancel comp / park between features.</summary>
        [DisplayName("Layer: cancel (L0)")]
        [Description("Called before each contour and at the end to cancel compensation and park.")]
        [PostSetting(MacrosSection, 0)]
        public string LayerCancel { get; set; } = "L0";

        /// <summary>Skippable global subroutine that switches the cut layer on.</summary>
        [DisplayName("Layer: cut on (L6)")]
        [Description("Switches the cut layer on after the lead-in.")]
        [PostSetting(MacrosSection, 1)]
        public string LayerCut { get; set; } = "L6";

        /// <summary>Skippable global subroutine at the end of each contour (head separation / comp off).</summary>
        [DisplayName("Layer: cut end (ZHSOFF)")]
        [Description("Called at the end of each contour (head separation).")]
        [PostSetting(MacrosSection, 2)]
        public string LayerCutEnd { get; set; } = "ZHSOFF";

        /// <summary>Skippable global subroutine written before an etch mark in place of <see cref="LayerCancel"/>.</summary>
        [DisplayName("Etch: start (L1)")]
        [Description("Called before each etch mark, in place of L0. UNCONFIRMED: taken from another CAM system's program, not from Cincinnati.")]
        [PostSetting(MacrosSection, 3)]
        public string LayerEtchStart { get; set; } = "L1";

        /// <summary>
        /// Skippable global subroutine that etches. The program it comes from writes "7", while every other call is
        /// "L" and a number, so L7 is taken to be the intended name. Unconfirmed.
        /// </summary>
        [DisplayName("Etch: on (L7)")]
        [Description("Called at the start of each etch mark. UNCONFIRMED: the program it comes from writes \"7\", which looks like a mistake for L7.")]
        [PostSetting(MacrosSection, 4)]
        public string LayerEtch { get; set; } = "L7";

        /// <summary>External program called once at program start.</summary>
        [DisplayName("Start macro")]
        [Description("Program called once at the start (L name).")]
        [PostSetting(MacrosSection, 5)]
        public string ProgramStartMacro { get; set; } = "PROGRAMSTART.NC";

        /// <summary>External program called after the last sheet.</summary>
        [DisplayName("End macro")]
        [Description("Program called after the last sheet (L name).")]
        [PostSetting(MacrosSection, 6)]
        public string ProgramEndMacro { get; set; } = "PROGRAMEND.NC";

        /// <summary>Block that locks the head height before a cut-off overcuts past the far sheet edge.</summary>
        [DisplayName("Head height lock")]
        [Description(
            "Written before a cut-off overcuts past the far sheet edge. Blank (either box) = not set: the overcut is left out and the cut stops at the nominal edge, with a warning when posting."
        )]
        [PostSetting(MacrosSection, 7)]
        public string HeadHeightLockCode { get; set; } = "";

        /// <summary>Block that releases the head height lock after a cut-off's overcut.</summary>
        [DisplayName("Head height unlock")]
        [Description(
            "Written after a cut-off's overcut, back at the nominal sheet edge. Blank (either box) = not set: the overcut is left out and the cut stops at the nominal edge, with a warning when posting."
        )]
        [PostSetting(MacrosSection, 8)]
        public string HeadHeightUnlockCode { get; set; } = "";

        /// <summary>
        /// Block that raises the head before a rapid Plan Cutting marked to raise it: over parts
        /// already cut, or a long rapid (<see cref="OpenNest.CNC.HeadRaise"/>).
        /// </summary>
        [DisplayName("Head raise")]
        [Description(
            "Written before each rapid Plan Cutting marks to raise the head: over parts already cut, or longer than \"Safety raise rapids over\" in Cutting Parameters. Blank = not set: a nest with such rapids is refused."
        )]
        [PostSetting(MacrosSection, 9)]
        public string HeadRaiseCode { get; set; } = "";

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
                + "assist gas, add a row per gas with the gas after a comma (\"Mild Steel, Air\"); the gas comes from the "
                + "nest, else from the thickness in Machine Configuration. A row without a gas is used for any gas that has "
                + "no row of its own."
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
            ["Stainless Steel"] = "SSN",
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
        public void ValidateTableSize(double lengthX, double widthY)
        {
            if (MaxTableX > 0 && lengthX > MaxTableX + ToleranceEpsilon)
                throw new InvalidOperationException(
                    $"Plate length {lengthX:0.###} exceeds maximum table X {MaxTableX:0.###}."
                );

            if (MaxTableY > 0 && widthY > MaxTableY + ToleranceEpsilon)
                throw new InvalidOperationException(
                    $"Plate width {widthY:0.###} exceeds maximum table Y {MaxTableY:0.###}."
                );
        }

        /// <summary>The cutting-condition macro for a contour of <paramref name="inches"/> size.</summary>
        public string ConditionFor(double inches)
        {
            if (inches > FastAboveSize + ToleranceEpsilon)
                return LayerFast;
            return inches > SlowUpToSize + ToleranceEpsilon ? LayerMedium : LayerSlow;
        }

        /// <summary>
        /// Reads saved settings. Those saved before conditions went by size hold two retired names.
        /// "LayerExteriorLeadin", the perimeter macro, becomes <see cref="LayerFast"/>.
        /// "LayerInteriorLeadin", the macro for every hole, becomes <see cref="LayerSlow"/>, so it now
        /// reaches small contours only: a saved L2 no longer slows large holes, and a name the shop
        /// changed on purpose is kept.
        /// </summary>
        public static CIFiberPostConfig FromJson(string json, JsonSerializerOptions options = null)
        {
            var config = JsonSerializer.Deserialize<CIFiberPostConfig>(json, options);
            if (config == null)
                return null;

            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            config.LayerFast = Retired(root, "LayerExteriorLeadin", nameof(LayerFast)) ?? config.LayerFast;
            config.LayerSlow = Retired(root, "LayerInteriorLeadin", nameof(LayerSlow)) ?? config.LayerSlow;
            return config;
        }

        // The value saved under a retired name, or null when there is none or the new name is saved too.
        private static string Retired(JsonElement root, string oldName, string newName) =>
            !root.TryGetProperty(newName, out _)
            && root.TryGetProperty(oldName, out var old)
            && old.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(old.GetString())
                ? old.GetString()
                : null;

        private const double ToleranceEpsilon = 1e-6;
    }
}
