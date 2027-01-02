using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenNest;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Labels;

namespace OpenNest.Posts.CincinnatiCIFiber
{
    /// <summary>
    /// Emits the CI Fiber (TF5200) machine program: header, restart jump,
    /// per-sheet / per-part / per-contour blocks and the tail, matching the
    /// structure of the Cincinnati-supplied sample NC:
    ///
    /// <code>
    /// ( &lt;nest name&gt; )
    /// ( CONFIGURATION - CI FIBER 8K )
    /// ( &lt;month d, yyyy   hh:mm AM|PM&gt; )
    /// ( Material = Mild Steel .060 )
    /// V.E.MATERIAL = "MSN" ... V.E.SHEET_WEIGHT = 275.66 (when known) V.E.UNIT = 1
    /// G90
    /// L PROGRAMSTART.NC
    /// P3=V.E.R3
    /// $GOTO NP3:
    /// N0:
    ///   ( Sheet number - 1 )
    ///   ( Part #k ) ( PART:... ) V.E.R4=k
    ///     N&lt;n&gt;: /L "L1" V.E.R3=&lt;n&gt; G0X..Y..   (etch setup; etch marks first, when written)
    ///          /L "L7"  G1/G2/G3 ...  /L "ZHSOFF"   (etch)
    ///     N&lt;n&gt;: /L "L0" V.E.R3=&lt;n&gt; G0X..Y..   (pierce)
    ///          (/V.P.Z_LIFT=6.35 after L0 when the travel after the cut is short, if turned on)
    ///          /L "L4" (large) | /L "L3" (medium) | /L "L2" (small), by contour size,
    ///          then G41 | G42   (whichever puts the kerf in the scrap)
    ///          G1X..Y..          (lead-in, or G2/G3)
    ///          /L "L6"           (cool point)
    ///          G1/G2/G3 ...
    ///          /L "ZHSOFF"       (laser off, height sensing off)
    ///   ( PART END )
    ///   (between sheets, WriteSheetChange: M00, L CHANGE_PALLET.NC in metric between two checks of
    ///    which pallet is in, V.E.R3 and V.E.R4 of the next cut)
    /// /L "L0"
    /// L PROGRAMEND.NC
    /// M30
    /// %
    /// </code>
    ///
    /// Coordinates are spaceless (G1X1.234Y5.678); arcs post I/J incremental
    /// from the arc start (TF5200 G162 default). The beam moves over by the kerf
    /// radius during the first move after G41/G42, a line or an arc (TF5200 G139),
    /// so contours without a lead-in move are rejected with a clear error.
    /// </summary>
    public sealed class CIFiberProgramWriter
    {
        private readonly CIFiberPostConfig _config;
        private readonly CIFiberFormatter _fmt;
        private readonly CIFiberFormatter _header;

        /// <summary>
        /// The largest restart label and part number a program may hold: Cincinnati's CNC Codes
        /// Handbook lists V.E.R3 and V.E.R4 as 0 to 9999.
        /// </summary>
        public const int MaxRestartNumber = 9999;

        private const double MillimetersPerInch = 25.4;

        // The machine sample's header values (V.E.THICKNESS = 0.250, sheet size) have three decimals.
        private const int HeaderAccuracy = 3;

        // Cincinnati's programs write the sheet weight with two decimals (275.66).
        private const string SheetWeightFormat = "0.00";

        private const double CubicMillimetersPerCubicInch = 16387.064;

        private readonly PostMachineValues _machine;

        // The cuts being written that the head lifts less after.
        private readonly HashSet<PostContour> _lowLifts = new();

        /// <summary>The header line naming what posted the program (<see cref="PostSource"/>); null for none.</summary>
        public string SourceComment { get; init; }

        /// <summary>The time in the header; now unless a caller sets it.</summary>
        public Func<DateTime> Clock { get; init; } = () => DateTime.Now;

        /// <param name="config">The post settings.</param>
        /// <param name="machine">
        /// What the nest's machine holds for the nest's material and thickness (assist gas and
        /// density), handed over by the front end; null when it supplied none.
        /// </param>
        public CIFiberProgramWriter(CIFiberPostConfig config, PostMachineValues machine = null)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _machine = machine ?? PostMachineValues.None;
            _fmt = new CIFiberFormatter(config.PostedAccuracy);
            _header = new CIFiberFormatter(HeaderAccuracy);
        }

        /// <summary>One sheet to cut: its layout's number and which of its repeats it is.</summary>
        private sealed record SheetRun(Plate Plate, int Layout, int Copy, int Copies);

        /// <summary>A part's contours in posting order.</summary>
        private sealed record PartCut(Part Part, List<PostContour> Contours);

        /// <summary>
        /// Writes every posted sheet into one program, each plate as often as its quantity, with a
        /// pallet change between sheets. With "One program per sheet" a layout is written once and
        /// the header says how often to run it.
        /// </summary>
        public void Write(Nest nest, TextWriter w)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));

            HeadHeightLock.EnsurePostable(nest, _config.HasHeadHeightLockCodes(), "Cincinnati CI Fiber",
                reversesFarEdgeStarts: true);
            // The cut end macro lifts the head after every cut, so a marked rapid needs no code of its own.
            HeadRaise.EnsurePostable(nest, true, "Cincinnati CI Fiber");
            EnsureMaterialMapped(nest);

            var runs = new List<SheetRun>();
            var plates = PostedPlates.Of(nest);
            for (var i = 0; i < plates.Count; i++)
            {
                var copies = Copies(plates[i]);
                var written = _config.OneProgramPerSheet ? 1 : copies;
                for (var copy = 1; copy <= written; copy++)
                    runs.Add(new SheetRun(plates[i], i + 1, copy, copies));
            }
            Write(nest, runs, 1, w);
        }

        /// <summary>How many times a plate is cut: at least once, as in the Cincinnati CL post.</summary>
        private static int Copies(Plate plate) => System.Math.Max(plate.Quantity, 1);

        /// <summary>
        /// Refuses a cut profile the machine lacks and a material with no V.E.MATERIAL code:
        /// posting under another profile or material's code would have the machine cut it with
        /// that gas or material's technology.
        /// </summary>
        private void EnsureMaterialMapped(Nest nest)
        {
            if (_machine.MissingCutProfileMessage(nest) is { } missing)
                throw new InvalidOperationException(missing);
            var materialName = nest.Material?.Name ?? "";
            var gas = AssistGas(nest);
            if (_config.ResolveMaterialCode(materialName, gas) == null)
                throw new InvalidOperationException(MissingMaterialMessage(materialName, gas));
        }

        /// <summary>
        /// The gas the nest is cut with: its cut profile's, else the nest's own, else the one its
        /// machine holds for the material and thickness; blank when none names one.
        /// </summary>
        private string AssistGas(Nest nest)
        {
            if (!string.IsNullOrWhiteSpace(_machine.CutProfile?.AssistGas))
                return _machine.CutProfile.AssistGas.Trim();
            return !string.IsNullOrWhiteSpace(nest.AssistGas)
                ? nest.AssistGas.Trim()
                : (_machine.AssistGas ?? "").Trim();
        }

        /// <summary>
        /// The weight of one whole sheet, in pounds for an inch nest and kilograms for a millimeter
        /// one, or null when the thickness or the material's density is not known. The nest
        /// material's density wins, then the machine catalog's, as in the nest report.
        /// </summary>
        private double? SheetWeight(Nest nest, Plate sheet)
        {
            var density = nest.Material?.Density ?? 0;
            if (!(density > 0) || !double.IsFinite(density))
                density = _machine.MaterialDensity;
            if (sheet == null || !(density > 0) || !double.IsFinite(density) || !(nest.Thickness > 0))
                return null;

            var volume = sheet.Volume(nest.Thickness);
            if (!double.IsFinite(volume) || volume <= 0)
                return null;

            // Densities are pounds per cubic inch whatever the nest's units.
            return nest.Units == Units.Millimeters
                ? volume / CubicMillimetersPerCubicInch * density * WeightUnitHelper.KilogramsPerPound
                : volume * density;
        }

        private static string MissingMaterialMessage(string materialName, string gas)
        {
            if (string.IsNullOrWhiteSpace(materialName))
                return "The nest has no material and the Cincinnati CI Fiber post has no default material code. "
                    + "Set the nest's material before posting.";

            var name = materialName.Trim();
            return string.IsNullOrWhiteSpace(gas)
                ? $"The Cincinnati CI Fiber post has no material code for \"{name}\". "
                    + "Add it to the post's material codes before posting."
                : $"The Cincinnati CI Fiber post has no material code for \"{name}\" cut with {gas}. Add a row for "
                    + $"\"{name}, {gas}\" (or \"{name}\", for every gas) to the post's material codes before posting.";
        }

        /// <summary>
        /// Writes one sheet as a complete program. Contour labels restart at 1;
        /// <paramref name="sheetNumber"/> only labels the sheet comment.
        /// </summary>
        public void WriteSheet(Nest nest, Plate sheet, int sheetNumber, TextWriter w)
        {
            if (nest == null)
                throw new ArgumentNullException(nameof(nest));
            if (sheet == null)
                throw new ArgumentNullException(nameof(sheet));

            HeadHeightLock.EnsurePostable(nest, _config.HasHeadHeightLockCodes(), "Cincinnati CI Fiber",
                reversesFarEdgeStarts: true);
            HeadRaise.EnsurePostable(nest, true, "Cincinnati CI Fiber");
            EnsureMaterialMapped(nest);
            Write(nest, new[] { new SheetRun(sheet, sheetNumber, 1, Copies(sheet)) }, sheetNumber, w);
        }

        /// <summary>
        /// Throws if any sheet exceeds the table, or if one program would hold several sheets that
        /// the settings give it no way to change between.
        /// </summary>
        public void Validate(IReadOnlyList<Plate> sheets, bool singleProgram)
        {
            foreach (var sheet in sheets)
                _config.ValidateTableSize(sheet.Size.Length, sheet.Size.Width);

            if (!singleProgram || sheets.Count < 2)
                return;

            if (string.IsNullOrWhiteSpace(_config.PalletChangeCode))
                throw new InvalidOperationException(
                    "One program cannot cut several sheets without a pallet change: the next sheet would be "
                        + "cut on top of the last. Set \"Pallet change\" under Macros in the post "
                        + "settings, or turn on \"One program per sheet\"."
                );
        }

        private static bool SameSize(Size a, Size b) =>
            System.Math.Abs(a.Length - b.Length) < 1e-6 && System.Math.Abs(a.Width - b.Width) < 1e-6;

        private void Write(Nest nest, IReadOnlyList<SheetRun> runs, int firstSheetNumber, TextWriter w)
        {
            // Check every sheet before writing anything.
            Validate(runs.Select(run => run.Plate).ToList(), singleProgram: true);
            var inchesPerUnit = nest.Units == Units.Millimeters ? 1.0 / MillimetersPerInch : 1.0;
            var lockDistance = _config.HeadHeightLockDistance / inchesPerUnit;
            var cuts = runs.Select(run => run.Plate).Distinct()
                .ToDictionary(plate => plate, plate => PartCuts(plate, lockDistance));
            var firstLabels = NumberSheets(runs, cuts);
            FindLowLifts(cuts.Values, nest.Units);

            WriteHeader(nest, runs.Count > 0 ? runs[0].Plate : nest.Plates.FirstOrDefault(), runs, w);
            WriteRestartSheetSizes(nest, runs, firstLabels, w);
            WriteProgramStart(w);
            CIFiberFormatter.Line(w, "P3=V.E.R3");
            CIFiberFormatter.Line(w, "$GOTO NP3:");
            CIFiberFormatter.Line(w, "N0:");

            for (var s = 0; s < runs.Count; s++)
            {
                var run = runs[s];
                var parts = cuts[run.Plate];
                if (s > 0)
                {
                    var firstPart = parts.FindIndex(part => part.Contours.Count > 0) + 1;
                    WriteSheetChange(nest, runs[s - 1].Plate, run.Plate, firstLabels[s], firstPart, w);
                }

                CIFiberFormatter.Line(w, $"( Sheet number - {firstSheetNumber + s} )");
                if (run.Copies > 1 && !_config.OneProgramPerSheet)
                    CIFiberFormatter.Line(w, $"( Layout {run.Layout} - {run.Copy} of {run.Copies} )");
                WriteSheet(parts, firstLabels[s], inchesPerUnit, w);
            }

            WriteTail(w);
        }

        private void FindLowLifts(IEnumerable<List<PartCut>> sheets, Units units)
        {
            _lowLifts.Clear();
            foreach (var parts in sheets)
            {
                var cuts = parts.SelectMany(cut => cut.Contours.Select(contour => (cut.Part, Contour: contour))).ToList();
                var steps = cuts.Select(cut => new CIFiberShortTravels.Step(cut.Part, cut.Contour.Pierce,
                    CIFiberShortTravels.MovesOf(cut.Contour), cut.Contour.Raised, cut.Contour.IsMark,
                    CIFiberShortTravels.KeepsFullLift(cut.Part, cut.Contour))).ToList();
                var low = CIFiberShortTravels.LowLifts(steps, _config, units);
                _lowLifts.UnionWith(cuts.Where((_, i) => low[i]).Select(cut => cut.Contour));
            }
        }

        /// <summary>
        /// The restart label each sheet's contours start at. Labels count up through the program, so
        /// each names one cut on one sheet; a program that would need more than
        /// <see cref="MaxRestartNumber"/> is refused.
        /// </summary>
        private static List<int> NumberSheets(IReadOnlyList<SheetRun> runs, Dictionary<Plate, List<PartCut>> cuts)
        {
            var labels = new List<int>();
            var next = 1;
            foreach (var run in runs)
            {
                var parts = cuts[run.Plate];
                if (parts.Count > MaxRestartNumber)
                    throw new InvalidOperationException(
                        $"A sheet has {parts.Count} parts and cut-offs, but the control numbers at most {MaxRestartNumber} (V.E.R4)."
                    );
                labels.Add(next);
                next += parts.Sum(part => part.Contours.Count);
            }

            var needed = next - 1;
            if (needed > MaxRestartNumber)
                throw new InvalidOperationException(
                    $"The program needs {needed} restart numbers for its {runs.Count} sheet(s), but the control "
                        + $"allows at most {MaxRestartNumber} (V.E.R3). "
                        + (
                            runs.Count > 1
                                ? "Turn on \"One program per sheet\", or split the sheets between nests."
                                : "Split the sheet's parts between sheets."
                        )
                );
            return labels;
        }

        /// <summary>
        /// A restart runs the start macro with the header's values and then jumps past every sheet
        /// change. When sheets differ in size, this gives the start macro the size (and weight) of
        /// the sheet that holds the restart label instead of the first sheet's.
        /// </summary>
        private void WriteRestartSheetSizes(Nest nest, IReadOnlyList<SheetRun> runs, List<int> firstLabels, TextWriter w)
        {
            for (var s = 1; s < runs.Count; s++)
            {
                if (SameSize(runs[s].Plate.Size, runs[s - 1].Plate.Size))
                    continue;
                CIFiberFormatter.Line(w, $"$IF V.E.R3 >= {firstLabels[s]}");
                WriteSheetSize(nest, runs[s].Plate, w);
                CIFiberFormatter.Line(w, "$ENDIF");
            }
        }

        private void WriteProgramStart(TextWriter w)
        {
            CIFiberFormatter.Line(w, "G90");
            if (_config.StartAtLastZero)
                WriteMoveToLastZero(w);
            WriteCall(_config.ProgramStartMacro, w);
        }

        /// <summary>
        /// The start macro takes the head's position as the sheet's zero, so the head goes to the
        /// last one first. Run on the machine 12/31/2026. A restart keeps the head where it is: the
        /// start macro restores the saved zero itself, and the restart number is 0 on a fresh start.
        /// </summary>
        private static void WriteMoveToLastZero(TextWriter w)
        {
            CIFiberFormatter.Line(w, "$IF V.E.R3 == 0");
            foreach (var line in CIFiberPostConfig.LastZeroMove)
                CIFiberFormatter.Line(w, line);
            CIFiberFormatter.Line(w, "$ENDIF");
        }

        private static void WriteCall(string macro, TextWriter w) =>
            CIFiberFormatter.Line(w, $"L {CIFiberPostConfig.CallName(macro)}");

        /// <summary>
        /// The lines between two sheets of one program. NOT yet run on the machine. The end and start
        /// macros are left out: the start macro would take wherever the head stopped as the new
        /// sheet's zero, so every sheet keeps the first one's. V.E.R3 and V.E.R4 get the new sheet's
        /// first label and part once the swap is checked, so a restart before its first cut does not
        /// repeat the last cut of the sheet that just left. <paramref name="firstPart"/> is 0 when the
        /// sheet has nothing to cut.
        /// </summary>
        private void WriteSheetChange(Nest nest, Plate last, Plate next, int firstLabel, int firstPart, TextWriter w)
        {
            if (_config.PauseBeforePalletChange)
                CIFiberFormatter.Line(w, "M00");
            WritePalletCheck(w);
            // The pallet macro lifts the head to Z1, meaning millimeters: 1 in is past the axis limit.
            CIFiberFormatter.Line(w, "G90 G71");
            CIFiberFormatter.Line(w, CIFiberPostConfig.CodeLine(_config.PalletChangeCode).Trim());
            WriteSwapCheck(w);
            CIFiberFormatter.Line(w, nest.Units == Units.Millimeters ? "G90 G71" : "G90 G70");

            // Part numbers start over, and the control compares them with the last one it cut, for the
            // operator's stop at each part.
            CIFiberFormatter.Line(w, "V.E.PART_NO=0");
            CIFiberFormatter.Line(w, "V.P.PART_NO=0");
            if (firstPart > 0)
            {
                CIFiberFormatter.Line(w, $"V.E.R3={firstLabel}");
                CIFiberFormatter.Line(w, $"V.E.R4={firstPart}");
            }
            if (!ReferenceEquals(last, next))
                WriteSheetSize(nest, next, w);
        }

        // Holds the control's look-ahead until the lines before it have run.
        private const string WaitForMachine = "#FLUSH WAIT";

        // Which table is in the machine: 1 for the one that is.
        private const string TopTableIn = "V.E.TOP_TABLE_IN";
        private const string BottomTableIn = "V.E.BOTTOM_TABLE_IN";

        // Parameters none of the control's macros use, holding both flags across the swap.
        private const string TopBefore = "P60";
        private const string BottomBefore = "P61";

        /// <summary>
        /// Stops when the control sees neither table in the machine, since the pallet macro would
        /// return without swapping; otherwise notes which one is in for <see cref="WriteSwapCheck"/>.
        /// </summary>
        private static void WritePalletCheck(TextWriter w)
        {
            CIFiberFormatter.Line(w, WaitForMachine);
            CIFiberFormatter.Line(w, $"$IF {TopTableIn} == 0");
            CIFiberFormatter.Line(w, $"$IF {BottomTableIn} == 0");
            WriteStop("NO PALLET DETECTED IN THE MACHINE - PROGRAM STOPPED", w);
            CIFiberFormatter.Line(w, "$ENDIF");
            CIFiberFormatter.Line(w, "$ENDIF");
            CIFiberFormatter.Line(w, $"{TopBefore}={TopTableIn}");
            CIFiberFormatter.Line(w, $"{BottomBefore}={BottomTableIn}");
        }

        /// <summary>
        /// Stops unless the other table is now in the machine. A swap interrupted partway can bring
        /// the same pallet back and still return, and the next sheet would be cut on top of the last.
        /// </summary>
        private static void WriteSwapCheck(TextWriter w)
        {
            CIFiberFormatter.Line(w, WaitForMachine);
            CIFiberFormatter.Line(w, "G04 0.5"); // as the pallet macro waits between table moves
            CIFiberFormatter.Line(w, WaitForMachine);
            foreach (var (now, expected) in new[] { (TopTableIn, BottomBefore), (BottomTableIn, TopBefore) })
            {
                CIFiberFormatter.Line(w, $"$IF {now} != {expected}");
                WriteStop("PALLETS DID NOT SWAP - CHECK WHICH SHEET IS IN THE MACHINE", w);
                CIFiberFormatter.Line(w, "$ENDIF");
            }
        }

        /// <summary>Shows the operator why, turns the fume extraction off as the end macro does, and ends the program.</summary>
        private static void WriteStop(string message, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"#MSG SYN HMI [\"{message}\"]");
            CIFiberFormatter.Line(w, "M71");
            CIFiberFormatter.Line(w, "M30");
        }

        private void WriteHeader(Nest nest, Plate firstSheet, IReadOnlyList<SheetRun> runs, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"( {nest.Name ?? ""} )");
            CIFiberFormatter.Line(w, $"( CONFIGURATION - {_config.ConfigurationName} )");
            CIFiberFormatter.Line(
                w,
                "( "
                    + Clock().ToString("MMMM d, yyyy   hh:mm tt", CultureInfo.InvariantCulture)
                    + " )"
            );

            if (SourceComment != null)
                CIFiberFormatter.Line(w, $"( {SourceComment} )");

            var materialName = nest.Material?.Name ?? "";
            var thickness = _header.Fixed(nest.Thickness);
            if (thickness.StartsWith("0"))
                thickness = thickness.Substring(1); // sample posts ".060"
            CIFiberFormatter.Line(w, $"( Material = {materialName} {thickness} )".TrimEnd());
            if (_machine.CutProfile?.OperatorNote(AssistGas(nest)) is { } note)
                CIFiberFormatter.Line(w, $"( {note} )");

            if (runs.Count > 1)
                CIFiberFormatter.Line(
                    w,
                    _config.NoteUntriedSheetChange
                        ? $"( {runs.Count} SHEETS - SHEET CHANGE NOT YET TRIED ON THE MACHINE )"
                        : $"( {runs.Count} SHEETS )"
                );
            else if (_config.OneProgramPerSheet && runs.Count == 1 && runs[0].Copies > 1)
                CIFiberFormatter.Line(w, $"( RUN THIS PROGRAM {runs[0].Copies} TIMES - {runs[0].Copies} SHEETS )");

            WriteSheetValues(nest, firstSheet, w);
        }

        /// <summary>The V.E.* values that describe a sheet to the control.</summary>
        private void WriteSheetValues(Nest nest, Plate sheet, TextWriter w)
        {
            var materialName = nest.Material?.Name ?? "";
            var gas = AssistGas(nest);
            var code = _config.ResolveMaterialCode(materialName, gas)
                ?? throw new InvalidOperationException(MissingMaterialMessage(materialName, gas));
            CIFiberFormatter.Line(w, $"V.E.MATERIAL = \"{code}\"");
            CIFiberFormatter.Line(w, $"V.E.THICKNESS = {_header.Fixed(nest.Thickness)}");

            WriteSheetSize(nest, sheet, w);

            var unit = nest.Units == Units.Millimeters
                ? _config.MetricUnitCode
                : _config.InchUnitCode;
            CIFiberFormatter.Line(w, $"V.E.UNIT = {unit}");
        }

        /// <summary>The sheet's size and, when it is known and wanted, its weight.</summary>
        private void WriteSheetSize(Nest nest, Plate sheet, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"V.E.X_SIZE = {_header.Fixed(sheet?.Size.Length ?? 0.0)}");
            CIFiberFormatter.Line(w, $"V.E.Y_SIZE = {_header.Fixed(sheet?.Size.Width ?? 0.0)}");

            if (_config.WriteSheetWeight && SheetWeight(nest, sheet) is { } weight)
                CIFiberFormatter.Line(
                    w,
                    $"V.E.SHEET_WEIGHT = {weight.ToString(SheetWeightFormat, CultureInfo.InvariantCulture)}"
                );
        }

        private void WriteTail(TextWriter w)
        {
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCancel));
            WriteCall(_config.ProgramEndMacro, w);
            CIFiberFormatter.Line(w, "M30");
            CIFiberFormatter.Line(w, "%");
        }

        // Plate order is the cut sequence, cut-offs included: the user sets
        // where each cut-off runs, so the post must not reorder them.
        private void WriteSheet(List<PartCut> parts, int contourNumber, double inchesPerUnit, TextWriter w)
        {
            for (var i = 0; i < parts.Count; i++)
            {
                WritePart(parts[i], i + 1, contourNumber, inchesPerUnit, w);
                contourNumber += parts[i].Contours.Count;
            }
        }

        /// <summary>
        /// Each part's contours in posting order: its etch marks, then its cuts in placed order. A
        /// path mixing marks and cuts is refused, so a mark never runs through the cut macros. When
        /// marks are left out, a head raise planned for a mark's rapid moves to the next contour,
        /// since the head now travels straight there.
        /// </summary>
        private List<PartCut> PartCuts(Plate plate, double lockDistance)
        {
            var parts = new List<PartCut>();
            var raise = false;
            var leavesFarEdge = false;
            foreach (var part in plate.CutParts)
            {
                var marks = new List<PostContour>();
                var cuts = new List<PostContour>();
                var reversed = IsReversed(part);
                raise |= reversed;
                var contours = reversed ? [ReversedCutOff(part)] : PlannedContours(part, lockDistance);
                foreach (var contour in contours)
                {
                    if (!contour.IsMark && contour.Cuts.Any(PostContours.IsScribe))
                        throw new InvalidOperationException(
                            $"Part \"{PartName(part)}\" has etch marks and cuts in one path, so its marks would be cut. "
                                + "Run Plan Cutting on the plate again to separate them."
                        );

                    if (contour.IsMark && _config.SkipScribe)
                    {
                        raise |= contour.Raised;
                        continue;
                    }

                    contour.Raised |= raise;
                    raise = false;
                    (contour.IsMark ? marks : cuts).Add(contour);
                }
                var written = marks.Concat(cuts).ToList();
                parts.Add(new PartCut(part, written));
                if (leavesFarEdge && written.Count > 0)
                {
                    written[0].Raised = true;
                    leavesFarEdge = false;
                }
                // A segment planned from the far edge but written as one cut ends there instead.
                leavesFarEdge |= reversed
                    || part.BaseDrawing?.IsCutOff == true && CutOff.StartsAtFarEdge(part.Program) && contours.Count == 1;
            }

            // The grain marks (the drops' and any placed by hand) are etched before anything is cut
            // (docs/grain-marks.md), as the first part's leading marks so part numbers are unchanged.
            if (!_config.SkipScribe && parts.Count > 0 && GrainMarks.PostPart(plate) is { } grain)
            {
                var marks = PostContours.Extract(grain);
                var first = parts[0].Contours.FirstOrDefault();
                // The plan measured the part's arrival from the machine's start; it now starts where
                // the marks end.
                if (marks.Count > 0 && first != null && GrainMarks.ArrivalNeedsSafetyRaise(plate,
                        marks[^1].Cuts[^1].EndPoint, first.IsMark ? CIFiberContourSize.StartOf(first) : first.Pierce))
                    first.Raised = true;
                parts[0].Contours.InsertRange(0, marks);
            }
            return parts;
        }

        /// <summary>
        /// The part's contours as planned, with a cut-off's head-height lock moved inside the far edge.
        /// </summary>
        private IReadOnlyList<PostContour> PlannedContours(Part part, double lockDistance)
        {
            var planned = PostContours.Extract(part);
            return part.BaseDrawing?.IsCutOff == true && _config.HasHeadHeightLockCodes()
                ? CIFiberHeadLock.LockedInsideEdge(planned, lockDistance)
                : planned;
        }

        /// <summary>
        /// Whether <paramref name="part"/> is a cut-off segment planned from the far sheet edge that
        /// is cut toward that edge instead, since there are no codes to lock the head height there.
        /// </summary>
        private bool IsReversed(Part part) =>
            !_config.HasHeadHeightLockCodes() && part.BaseDrawing?.IsCutOff == true
                && CutOff.CanCutTowardFarEdge(part.Program);

        /// <summary>
        /// The segment cut the other way: from its near end to the nominal far edge, whose locked
        /// overcut <see cref="WriteCutOffContour"/> leaves out. The rapids to and from it are not the
        /// planned ones, so <see cref="PartCuts"/> marks both to raise the head.
        /// </summary>
        private static PostContour ReversedCutOff(Part part) =>
            PostContours.Flatten(CutOff.ReverseAtFarEdge(part.Program), part.Location).Single();

        /// <summary>
        /// The first part whose etch marks are written ahead of cuts placed before them, described for
        /// pre-post verification, or null when the program keeps the placed order.
        /// </summary>
        public string EtchOrderChange(Nest nest)
        {
            if (_config.SkipScribe || nest == null)
                return null;

            for (var p = 0; p < nest.Plates.Count; p++)
            {
                var parts = nest.Plates[p].Parts;
                for (var i = 0; i < parts.Count; i++)
                {
                    if (parts[i]?.DisplayOnly == true)
                        continue;
                    var cutSeen = false;
                    foreach (var contour in PostContours.Flatten(parts[i]?.Program, Vector.Zero))
                    {
                        if (contour.IsMark && cutSeen)
                            return $"etches each part's marks before its cuts, which changes the order of plate {p + 1}, part {i + 1}";
                        cutSeen |= !contour.IsMark;
                    }
                }
            }
            return null;
        }

        private void WritePart(PartCut cut, int partNumber, int contourNumber, double inchesPerUnit, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"( Part #{partNumber} )");
            CIFiberFormatter.Line(w, $"( PART:{PartName(cut.Part)} )");
            CIFiberFormatter.Line(w, $"V.E.R4={partNumber}");

            var isCutOff = cut.Part.BaseDrawing.IsCutOff;
            foreach (var contour in cut.Contours)
            {
                if (contour.IsMark)
                    WriteMark(contour, contourNumber, w);
                else if (isCutOff)
                    WriteCutOffContour(contour, contourNumber, w);
                else if (contour.IsCommonLine)
                    WriteCommonLineContour(contour, contourNumber, w);
                else
                    WriteContour(contour, contourNumber, inchesPerUnit, w);
                contourNumber++;
            }

            CIFiberFormatter.Line(w, "( PART END )");
        }

        /// <summary>
        /// An etch mark: the etch setup (L1) in place of the pierce (L0) before the rapid, the etch
        /// (L7) after it in place of the contour condition, no lead-in (a mark stored with one starts
        /// where it ends) and no G41/G42. The macro meanings are unconfirmed.
        /// </summary>
        private void WriteMark(PostContour contour, int contourNumber, TextWriter w)
        {
            var start = CIFiberContourSize.StartOf(contour);
            CIFiberFormatter.Line(w, $"N{contourNumber}:");
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerEtchStart));
            CIFiberFormatter.Line(w, $"V.E.R3={contourNumber}");
            WriteRapid(contour.Raised, start, w);
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerEtch));

            var prev = start;
            foreach (var motion in contour.Cuts)
            {
                CIFiberFormatter.Line(w, FormatMotion(motion, prev));
                prev = motion.EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCutEnd));
        }

        /// <summary>
        /// The cutting condition for a contour by its size. A common-line remainder is a piece of an
        /// outside edge, whose own size says nothing, so it gets the large condition.
        /// </summary>
        private string ConditionFor(PostContour contour, double inchesPerUnit) =>
            contour.RemainderWinding != null
                ? _config.LayerLarge
                : _config.ConditionFor(CIFiberContourSize.Of(contour) * inchesPerUnit);

        private void WriteRapidToPierce(PostContour contour, TextWriter w) =>
            WriteRapid(contour.Raised, contour.Pierce, w);

        // The cut before has lifted the head by the material's lift height; the head raise block, when
        // set, takes it higher for a rapid marked as long or passing over parts already cut.
        private void WriteRapid(bool raised, Vector target, TextWriter w)
        {
            if (raised && _config.HasHeadRaiseCode())
                CIFiberFormatter.Line(w, CIFiberPostConfig.CodeLine(_config.HeadRaiseCode));
            CIFiberFormatter.Line(w, $"G0X{Fmt(target.X)}Y{Fmt(target.Y)}");
        }

        private void WriteContour(PostContour contour, int contourNumber, double inchesPerUnit, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"N{contourNumber}:");
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCancel));
            if (_lowLifts.Contains(contour))
                CIFiberFormatter.Line(w, CIFiberShortTravels.LiftLine(_config));
            CIFiberFormatter.Line(w, $"V.E.R3={contourNumber}");
            WriteRapidToPierce(contour, w);

            if (contour.LeadIn == null)
                throw new InvalidOperationException(
                    $"Contour {contourNumber} has no lead-in move. The control moves the beam over by the "
                        + "kerf radius during the first move after G41/G42, which would then be part of the "
                        + "cut; assign lead-ins before posting."
                );

            CIFiberFormatter.Line(w, SkippableLine(ConditionFor(contour, inchesPerUnit)));
            // G41 leaves the product right of travel, G42 left (Cincinnati CNC
            // handbook); the contour's kerf side puts the kerf in the scrap.
            CIFiberFormatter.Line(w, contour.Kerf == KerfType.Right ? "G42" : "G41");

            var prev = contour.LeadIn.EndPoint;
            CIFiberFormatter.Line(w, FormatMotion(contour.LeadIn, contour.Pierce));

            // Additional lead-layer moves (e.g. CleanHole arc) still run
            // before the cool point (L6) is called.
            foreach (var extra in contour.LeadInExtra)
            {
                CIFiberFormatter.Line(w, FormatMotion(extra, prev));
                prev = extra.EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCut));

            foreach (var cut in contour.Cuts)
            {
                CIFiberFormatter.Line(w, FormatMotion(cut, prev));
                prev = cut.EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCutEnd));
        }

        /// <summary>
        /// Cut-offs are open straight lines with no lead-in: the line is the
        /// beam centerline (CutOffSettings clearance already allows for kerf)
        /// and an open line has no inside/outside, so no G41/G42 is selected
        /// and no lead-in is needed. The large
        /// condition still runs, so the pierce sequence matches a large contour.
        /// </summary>
        private void WriteCutOffContour(PostContour contour, int contourNumber, TextWriter w)
        {
            CIFiberFormatter.Line(w, $"N{contourNumber}:");
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCancel));
            CIFiberFormatter.Line(w, $"V.E.R3={contourNumber}");
            WriteRapidToPierce(contour, w);
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerLarge));
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCut));

            var prev = contour.Pierce;
            if (contour.LeadIn != null)
            {
                CIFiberFormatter.Line(w, FormatMotion(contour.LeadIn, prev));
                prev = contour.LeadIn.EndPoint;
            }

            foreach (var motion in contour.LeadInExtra)
            {
                CIFiberFormatter.Line(w, FormatMotion(motion, prev));
                prev = motion.EndPoint;
            }

            // The overcut past the far sheet edge runs with the head height locked.
            // Without lock codes that stretch is left out instead: the cut stops at the nominal far
            // edge (PostedContours has turned round a segment started there, which this cannot shorten).
            var hasLockCodes = _config.HasHeadHeightLockCodes();
            var skippingLockedLeg = false;
            for (var i = 0; i <= contour.Cuts.Count; i++)
            {
                foreach (var (_, locks) in contour.HeadLocks.Where(change => change.Before == i))
                {
                    if (hasLockCodes)
                        CIFiberFormatter.Line(w, CIFiberPostConfig.CodeLine(
                            locks ? _config.HeadHeightLockCode : _config.HeadHeightUnlockCode));
                    else
                        skippingLockedLeg = locks;
                }
                if (i == contour.Cuts.Count)
                    break;
                if (skippingLockedLeg)
                    continue;
                CIFiberFormatter.Line(w, FormatMotion(contour.Cuts[i], prev));
                prev = contour.Cuts[i].EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCutEnd));
        }

        /// <summary>
        /// A common line's shared cut (docs/common-line-cutting.md): the cut-off form with a real
        /// lead-in. The line is the beam centerline between two parts one kerf apart, so no
        /// G41/G42 is selected; the large condition runs, then the straight lead-in, nozzle
        /// cooling, the cut and its lead-out. Unconfirmed on the machine: that a contour after a
        /// compensated one starts uncompensated, as the post never writes G40.
        /// </summary>
        private void WriteCommonLineContour(PostContour contour, int contourNumber, TextWriter w)
        {
            if (contour.LeadIn is not (null or LinearMove) || contour.LeadInExtra.Count > 0)
                throw new InvalidOperationException(
                    $"Contour {contourNumber} is a common-line shared cut with a lead-in that is not one straight move."
                );

            CIFiberFormatter.Line(w, $"N{contourNumber}:");
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCancel));
            CIFiberFormatter.Line(w, $"V.E.R3={contourNumber}");
            WriteRapidToPierce(contour, w);
            CIFiberFormatter.Line(w, SkippableLine(_config.LayerLarge));

            var prev = contour.Pierce;
            if (contour.LeadIn != null)
            {
                CIFiberFormatter.Line(w, FormatMotion(contour.LeadIn, prev));
                prev = contour.LeadIn.EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCut));
            foreach (var cut in contour.Cuts)
            {
                CIFiberFormatter.Line(w, FormatMotion(cut, prev));
                prev = cut.EndPoint;
            }

            CIFiberFormatter.Line(w, SkippableLine(_config.LayerCutEnd));
        }

        /// <summary>Source file name without extension, else the drawing name.</summary>
        private static string PartName(Part part)
        {
            var name = part.BaseDrawing?.Name ?? "";
            var source = part.BaseDrawing?.Source?.Path;
            if (!string.IsNullOrEmpty(source))
                return Path.GetFileNameWithoutExtension(source);

            return name;
        }

        private string Fmt(double value) => _fmt.Coord(value);

        /// <summary>
        /// One motion line: G0/G1/G2/G3 with spaceless X/Y, plus I/J for arcs.
        /// I/J are incremental from the arc START (TF5200 G162/basic default,
        /// verified against the machine sample): center minus arc start point.
        /// </summary>
        private string FormatMotion(Motion motion, Vector arcStart)
        {
            var end = motion.EndPoint;
            if (motion is ArcMove rounded && !SurvivesRounding(rounded, arcStart))
            {
                // A sliver is posted as a line, and a full circle ending exactly where it starts.
                if (rounded.SweepFrom(arcStart) <= System.Math.PI)
                    motion = new LinearMove(end);
                else
                    end = arcStart;
            }

            var prefix = MovePrefix(motion);
            var line = $"{prefix}X{Fmt(end.X)}Y{Fmt(end.Y)}";

            if (motion is ArcMove arc)
            {
                var i = arc.CenterPoint.X - arcStart.X;
                var j = arc.CenterPoint.Y - arcStart.Y;
                line += $"I{Fmt(i)}J{Fmt(j)}";
            }

            return line;
        }

        /// <summary>Whether the arc's posted words, I/J from its start, still make the same arc.</summary>
        private bool SurvivesRounding(ArcMove arc, Vector start)
        {
            var postedStart = Rounded(start);
            var posted = new ArcMove(Rounded(arc.EndPoint), postedStart + Rounded(arc.CenterPoint - start), arc.Rotation);
            return arc.SurvivesRounding(start, posted, postedStart);
        }

        private Vector Rounded(Vector point) => new(_fmt.Round(point.X), _fmt.Round(point.Y));

        private static string SkippableLine(string macroName) => CIFiberPostConfig.MacroCall(macroName);

        private static string MovePrefix(Motion motion) =>
            motion switch
            {
                RapidMove => "G0",
                ArcMove a => a.Rotation == RotationType.CW ? "G2" : "G3",
                _ => "G1",
            };
    }
}
