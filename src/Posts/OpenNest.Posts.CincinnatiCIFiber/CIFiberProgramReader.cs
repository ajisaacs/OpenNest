using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.CincinnatiCIFiber;

/// <summary>
/// Reads a CI Fiber program back into a <see cref="PostedProgram"/>: the programs
/// <see cref="CIFiberProgramWriter"/> writes, and programs other software writes for the same machine.
/// It inverts the writer's grammar (see its header comment and docs/cincinnati-ci-fiber-post-output.md):
/// sheet values from the <c>V.E.*</c> lines, sheets from <c>( Sheet number - n )</c>, parts from
/// <c>( Part #k )</c>, <c>( PART:name )</c>, <c>V.E.R4</c> and <c>( PART END )</c>, and each cut from
/// its pierce macro to <c>ZHSOFF</c>, split into lead-in (before the nozzle-cooling macro), cut and
/// lead-out (past the point a closed contour closes on). Coordinates are absolute and arc I/J are
/// offsets from the arc start, as the writer posts them; G91, G161 and modal moves from other
/// software are read too. A line it does not understand is a warning, never an exception.
/// </summary>
public sealed class CIFiberProgramReader
{
    /// <summary>The file extensions CI Fiber programs are saved with.</summary>
    public static IReadOnlyList<string> Extensions { get; } = new[] { ".cnc", ".nc" };

    /// <summary>
    /// The longest one match may take. Program lines and the start of a file that
    /// <see cref="Recognize"/> is given match in a small fraction of it; it stops a damaged file
    /// from stalling the read.
    /// </summary>
    private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

    private const RegexOptions AnyLineAnyCase = RegexOptions.Multiline | RegexOptions.IgnoreCase;

    private readonly CIFiberPostConfig _config;

    public CIFiberProgramReader(CIFiberPostConfig config)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>
    /// How sure the reader is that a file starting with <paramref name="head"/> is a CI Fiber
    /// program: the start macro call, the <c>V.E.</c> sheet values and <c>/L "</c> macro calls each
    /// add to the score; all three give 1, none 0. A start that cannot be scored in time gives 0.
    /// </summary>
    public double Recognize(string head)
    {
        if (string.IsNullOrWhiteSpace(head))
            return 0;

        try
        {
            return Score(head);
        }
        catch (RegexMatchTimeoutException)
        {
            return 0;
        }
    }

    private double Score(string head)
    {
        var score = 0.0;
        var startMacro = CIFiberPostConfig.CallName(_config.ProgramStartMacro);
        if ((startMacro.Length > 0 && HasLine(head, @"L\s+" + Regex.Escape(startMacro) + @"\s*$"))
            || HasLine(head, @"L\s+PROGRAMSTART(_2)?\.NC\s*$"))
            score += 0.4;
        if (HasLine(head, @"V\.E\.(MATERIAL|THICKNESS|X_SIZE|Y_SIZE|UNIT)\s*="))
            score += 0.3;
        if (HasLine(head, "/\\s*L\\s*\""))
            score += 0.3;
        return System.Math.Min(1.0, System.Math.Round(score, 6));
    }

    /// <summary>
    /// Whether a line of <paramref name="head"/> starts with <paramref name="pattern"/>, after
    /// any indent and in either case.
    /// </summary>
    private static bool HasLine(string head, string pattern) =>
        Regex.IsMatch(head, @"^\s*" + pattern, AnyLineAnyCase, MatchTimeout);

    /// <summary>Reads a whole program. <paramref name="sourceName"/> names it in warnings.</summary>
    /// <exception cref="PostedProgramReadException">
    /// The file holds no motion at all, or a match on it ran out of time; the message then says
    /// which pattern, on what text and in which method (<see cref="MatchTimeouts"/>).
    /// </exception>
    public PostedProgram Read(TextReader text, string sourceName)
    {
        ArgumentNullException.ThrowIfNull(text);

        try
        {
            var lines = new List<string>();
            string line;
            while ((line = text.ReadLine()) != null)
                lines.Add(line);

            return new ReadSession(_config, sourceName ?? "", lines).Run();
        }
        catch (RegexMatchTimeoutException timeout)
        {
            var name = string.IsNullOrEmpty(sourceName) ? "The program" : sourceName;
            throw new PostedProgramReadException(
                $"{name} could not be read: {MatchTimeouts.Describe(timeout)}.", timeout);
        }
    }

    /// <summary>A cut being read: the pierce macro up to ZHSOFF.</summary>
    private sealed class CutState
    {
        public PostedCut Cut { get; init; }

        /// <summary>The marker part the cut was started in; null outside every part.</summary>
        public PostedPart Owner { get; init; }

        public bool Etch { get; set; }

        /// <summary>The nozzle-cooling macro (L6) has run: the lead-in is over.</summary>
        public bool CutStarted { get; set; }

        /// <summary>Where the lead-in ended: the point a closed contour returns to.</summary>
        public Vector Closure { get; set; }

        public double LengthSinceClosure { get; set; }

        /// <summary>The path has returned to <see cref="Closure"/>; later moves are lead-out.</summary>
        public bool Closed { get; set; }

        /// <summary>A common-line remainder comment named this cut: an open through cut.</summary>
        public bool Remainder { get; set; }
    }

    private sealed record LayoutCopy(int Layout, int Copy, int Copies);

    private sealed class ReadSession
    {
        private const double PointTolerance = 1e-4;

        private const double MillimetersPerInch = 25.4;

        private static readonly Regex Word = Pattern(@"\G\s*([A-Z])\s*([-+]?(?:\d+\.?\d*|\.\d+))");
        private static readonly Regex MacroCall = Pattern("^L\\s*\"([^\"]*)\"$");
        private static readonly Regex ExternalCall = Pattern(@"^L\s+([^\s""]+)$");
        private static readonly Regex Label = Pattern(@"^N(\d+)\s*:$");
        private static readonly Regex LineNumber = Pattern(@"^N\d+(?!\d|\s*:)\s*(?=\S)");
        private static readonly Regex Variable = Pattern(@"^V\.E\.([A-Z0-9_]+)\s*=\s*(.*)$");
        private static readonly Regex ControlMessage = Pattern(@"^#MSG\b");
        private static readonly Regex Dwell = Pattern(@"^G0?4\s+(?:\d+\.?\d*|\.\d+)$");
        private static readonly Regex PartCounter = Pattern(@"^V\.[EP]\.PART_NO\s*=");
        private static readonly Regex HeadLift = Pattern(@"^V\.P\.Z_LIFT\s*=\s*(.*)$");
        private static readonly Regex Parameter = Pattern(@"^P\d+\s*=");
        private static readonly Regex PartNumberComment = AnyCase(@"^PART\s*#\s*(\d+)$");
        private static readonly Regex PartNameComment = AnyCase(@"^PART\s*:\s*(.*)$");
        private static readonly Regex PartEndComment = AnyCase(@"^PART\s+END$");
        private static readonly Regex SheetComment = AnyCase(@"^SHEET\s+NUMBER\s*-\s*(\d+)$");
        private static readonly Regex LayoutComment =
            AnyCase(@"^LAYOUT\s+(\d+)\s*-\s*(\d+)\s+OF\s+(\d+)$");
        private static readonly Regex RunTimesComment =
            AnyCase(@"^RUN\s+THIS\s+PROGRAM\s+(\d+)\s+TIMES");
        private static readonly Regex RemainderComment = AnyCase(@"^COMMON\s+LINE\s+REMAINDER\b");
        // Drawing and program file types a part comment may name; any other dot belongs to the name.
        private static readonly Regex FileExtension = AnyCase(
            @"\.(dxf|dwg|dwf|svg|geo|step|stp|iges|igs|sat|sldprt|ipt|par|prt|nc|cnc|nest)$");

        private static Regex Pattern(string pattern, RegexOptions options = RegexOptions.None) =>
            new(pattern, RegexOptions.Compiled | options, MatchTimeout);

        private static Regex AnyCase(string pattern) => Pattern(pattern, RegexOptions.IgnoreCase);

        private readonly CIFiberPostConfig _config;
        private readonly List<string> _lines;
        private readonly PostedProgram _program;

        private readonly Dictionary<PostedSheet, LayoutCopy> _layouts = new();
        private readonly HashSet<PostedCut> _closed = new();

        private Vector _position;
        private bool _incremental;
        private bool _absoluteCenters;
        private int _motion = -1;

        private double? _xSize;
        private double? _ySize;
        private bool _sawThickness;
        private bool _sawUnit;

        private PostedSheet _sheet;
        private bool _sheetEnded;
        private PostedPart _part;
        private bool _partMarkers;

        private CutState _cut;
        private int _pendingLabel;
        private int _pendingLabelLine;
        private bool _raiseNext;
        private bool _lockNext;
        private PostedCut _lastCut;
        private bool _remainderNext;

        private bool _sawComment;
        private bool _sawMotion;
        private bool _ended;
        private int _ifDepth;
        private Units? _activeUnits;
        private int _runTimes;

        public ReadSession(CIFiberPostConfig config, string sourceName, List<string> lines)
        {
            _config = config;
            _lines = lines;
            _program = new PostedProgram { SourceName = sourceName };
        }

        public PostedProgram Run()
        {
            for (var index = 0; index < _lines.Count; index++)
            {
                var number = index + 1;
                if (_ended)
                {
                    var rest = _lines[index].Trim();
                    if (rest.Length > 0 && rest != "%")
                        _program.Note(number, "Lines after M30 are not read.");
                    continue;
                }

                // Configured blocks (head raise, head height lock) may span lines and look like any
                // code, so they are matched before the line is parsed.
                if (_ifDepth == 0)
                {
                    var raise = MatchBlock(_config.HeadRaiseCode, index);
                    if (raise > 0)
                    {
                        _raiseNext = true;
                        index += raise - 1;
                        continue;
                    }

                    // The cut-off overcut's head height lock and unlock do not change the path, but
                    // the cut they touch is marked (PostedCut.HeadHeightLocked).
                    var heightLock = MatchBlock(_config.HeadHeightLockCode, index);
                    var heightUnlock = MatchBlock(_config.HeadHeightUnlockCode, index);
                    if (heightLock > 0 || heightUnlock > 0)
                    {
                        HeightLock(locks: heightLock >= heightUnlock);
                        index += System.Math.Max(heightLock, heightUnlock) - 1;
                        continue;
                    }
                }

                ReadLine(_lines[index], number);
            }

            FinishCut(_lines.Count, missingEnd: true);
            if (!_ended)
                _program.Warn(_lines.Count, "The program ends without M30: it may be cut short.");

            if (!_sawMotion)
                throw new PostedProgramReadException(
                    $"{(_program.SourceName.Length > 0 ? _program.SourceName : "The program")} holds no motion: it is not a CI Fiber program."
                );

            _program.Sheets.RemoveAll(sheet => sheet.Parts.Count == 0);
            if (!_partMarkers)
                foreach (var sheet in _program.Sheets)
                    if (ContainmentGrouping.Group(sheet, _closed))
                        _program.Note(sheet.FirstLine, "With no part comments, cuts are grouped into parts by which encloses which, "
                            + "so a part's cuts are listed together and no longer in the order the program makes them.");

            // A cut-off is written as a part of its own whose every cut is open and uncompensated,
            // with no lead-in (a common-line shared cut has one).
            foreach (var part in _program.Sheets.SelectMany(sheet => sheet.Parts))
                if (!part.IsSheetCuts && part.Cuts.Count > 0
                    && part.Cuts.All(cut => cut.Kind == PostedCutKind.Open && !cut.MovesOn(LayerType.Leadin).Any()))
                    part.IsSheetCuts = true;

            if (!_sawUnit)
                _program.Warn(0, "The program gives no units (V.E.UNIT); it is read in inches.");

            FoldLayoutCopies();

            if (_runTimes > 0)
                foreach (var sheet in _program.Sheets)
                    sheet.Quantity *= _runTimes;

            return _program;
        }

        // ----- lines -----

        private void ReadLine(string raw, int number)
        {
            var (text, comments) = SplitComments(raw);
            if (text.Length == 0)
            {
                if (_ifDepth == 0)
                    foreach (var comment in comments)
                        ReadComment(comment, number);
                return;
            }

            var upper = text.ToUpperInvariant();
            if (upper.StartsWith("$IF", StringComparison.Ordinal))
            {
                _ifDepth++;
                return;
            }
            if (upper.StartsWith("$ENDIF", StringComparison.Ordinal))
            {
                _ifDepth = System.Math.Max(0, _ifDepth - 1);
                return;
            }
            // The header's restart blocks hold another sheet's size, the one before the start macro moves
            // the head to the last zero, and the block before a pallet change stops the program with a
            // message; anything else in one is not read.
            if (_ifDepth > 0)
            {
                if (!Variable.IsMatch(upper) && !ControlMessage.IsMatch(upper) && upper is not ("M30" or "M71")
                    && !CIFiberPostConfig.LastZeroMove.Contains(upper))
                    _program.Warn(number, $"Not read inside a $IF block: {raw.Trim()}");
                return;
            }
            if (upper.StartsWith('$'))
                return; // the restart jump
            if (upper == "#FLUSH WAIT" || ControlMessage.IsMatch(upper) || PartCounter.IsMatch(upper))
                return; // the control waits, shows a message or resets its part count: nothing moves

            if (upper == "%")
            {
                if (_sawMotion)
                    End(number);
                return;
            }

            text = WithoutBlockDelete(text);
            upper = text.ToUpperInvariant();
            if (IsPalletChange(upper))
            {
                EndSheet(number);
                return;
            }
            if (Label.Match(upper) is { Success: true } label)
            {
                if (!TryNumber(label.Groups[1].Value, number, out var value) || value == 0)
                    return; // N0: is the restart jump's target at the top of the program
                FinishCut(number, missingEnd: true);
                _pendingLabel = value;
                _pendingLabelLine = number;
                return;
            }
            if (LineNumber.Match(upper) is { Success: true } lineNumber)
            {
                _program.Note(number, "Block numbers (N words) are ignored.");
                text = WithoutBlockDelete(text[lineNumber.Length..].TrimStart());
                upper = text.ToUpperInvariant();
            }

            if (MacroCall.Match(upper) is { Success: true } macro)
            {
                ReadMacro(macro.Groups[1].Value.Trim(), number);
                return;
            }
            if (ExternalCall.Match(upper) is { Success: true } external)
            {
                ReadExternalCall(external.Groups[1].Value, number);
                return;
            }
            if (Variable.Match(upper) is { Success: true } variable)
            {
                // Values keep their case (the material code is compared without it).
                var equals = text.IndexOf('=');
                ReadVariable(variable.Groups[1].Value, equals >= 0 ? text[(equals + 1)..].Trim() : "", number);
                return;
            }
            if (HeadLift.Match(upper) is { Success: true } lift)
            {
                EnsureCut(number);
                _cut.Cut.LiftAfter = ReadLift(lift.Groups[1].Value, number);
                return;
            }
            if (Dwell.IsMatch(upper))
                return;
            if (Parameter.IsMatch(upper))
                return; // P3=V.E.R3: the restart jump's label

            ReadWords(upper, raw.Trim(), number);
        }

        private static string WithoutBlockDelete(string text) => text.StartsWith('/') ? text[1..].TrimStart() : text;

        /// <summary>
        /// Splits a line into its code and its parenthesized comments (nested parentheses stay in
        /// their comment). A semicolon outside a comment starts a comment to the end of the line.
        /// </summary>
        private static (string Code, List<string> Comments) SplitComments(string raw)
        {
            var code = new System.Text.StringBuilder();
            var comments = new List<string>();
            var comment = new System.Text.StringBuilder();
            var depth = 0;
            foreach (var c in raw ?? "")
            {
                if (depth == 0)
                {
                    if (c == ';')
                        break;
                    if (c == '(')
                        depth = 1;
                    else
                        code.Append(c);
                    continue;
                }

                if (c == '(')
                    depth++;
                else if (c == ')' && --depth == 0)
                {
                    comments.Add(comment.ToString().Trim());
                    comment.Clear();
                    code.Append(' ');
                    continue;
                }
                comment.Append(c);
            }
            if (depth > 0)
                comments.Add(comment.ToString().Trim()); // an unclosed comment runs to the end of the line
            return (code.ToString().Trim(), comments);
        }

        private bool TryNumber(string digits, int number, out int value)
        {
            if (int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value))
                return true;
            _program.Warn(number, $"Number too large: {digits}.");
            return false;
        }

        private void ReadComment(string comment, int number)
        {
            var first = !_sawComment;
            _sawComment = true;

            if (PartNumberComment.Match(comment) is { Success: true } partNumber)
            {
                FinishCut(number, missingEnd: true);
                var part = OpenPart(number);
                if (TryNumber(partNumber.Groups[1].Value, number, out var value))
                    part.Number = value;
                return;
            }
            if (PartNameComment.Match(comment) is { Success: true } partName)
            {
                if (_part == null || _part.Name.Length > 0 || _part.Cuts.Count > 0)
                {
                    FinishCut(number, missingEnd: true);
                    OpenPart(number);
                }
                _part.Name = PartFileName(partName.Groups[1].Value);
                return;
            }
            if (PartEndComment.IsMatch(comment))
            {
                FinishCut(number, missingEnd: true);
                _partMarkers = true;
                _part = null;
                return;
            }
            if (SheetComment.IsMatch(comment))
            {
                FinishCut(number, missingEnd: true);
                _part = null;
                StartSheet(number);
                return;
            }
            if (LayoutComment.Match(comment) is { Success: true } layout)
            {
                var sheet = EnsureSheet(number);
                if (TryNumber(layout.Groups[1].Value, number, out var layoutNumber)
                    && TryNumber(layout.Groups[2].Value, number, out var copy)
                    && TryNumber(layout.Groups[3].Value, number, out var copies))
                    _layouts[sheet] = new LayoutCopy(layoutNumber, copy, copies);
                return;
            }
            if (RunTimesComment.Match(comment) is { Success: true } runTimes)
            {
                if (TryNumber(runTimes.Groups[1].Value, number, out var times))
                    _runTimes = times;
                return;
            }
            if (RemainderComment.IsMatch(comment))
            {
                if (_cut != null && _cut.Cut.Moves.Count == 0)
                    _cut.Remainder = true;
                else
                    _remainderNext = true;
                return;
            }

            // The program's first comment names it; every other comment (configuration, date,
            // material, sheet count) is information only.
            if (first)
                _program.Name = comment;
        }

        /// <summary>The part's name as a file name: no folder, no file extension.</summary>
        private static string PartFileName(string name)
        {
            var trimmed = (name ?? "").Trim();
            var slash = trimmed.LastIndexOfAny(new[] { '\\', '/' });
            if (slash >= 0)
                trimmed = trimmed[(slash + 1)..];
            return FileExtension.Replace(trimmed, "").Trim();
        }

        private void ReadMacro(string name, int number)
        {
            var pierce = Is(name, _config.LayerCancel, number);
            if (pierce || Is(name, _config.LayerEtchStart, number))
            {
                UnitsBack();
                // A rapid (and its raise or label) written before the macro stays with its cut.
                if (_cut == null || _cut.Cut.Moves.Count > 0)
                {
                    FinishCut(number, missingEnd: true);
                    StartCut(number);
                }
                else if (_pendingLabel > 0 && _cut.Cut.RestartLabel == 0)
                {
                    _cut.Cut.RestartLabel = _pendingLabel;
                    _cut.Cut.FirstLine = _pendingLabelLine;
                    _pendingLabel = 0;
                    _pendingLabelLine = 0;
                }
                _cut.Etch = !pierce;
                return;
            }
            if (Is(name, _config.LayerCutEnd, number))
            {
                UnitsBack();
                FinishCut(number, missingEnd: false);
                return;
            }
            if (Is(name, _config.LayerCut, number))
            {
                EnsureCut(number);
                if (!_cut.CutStarted)
                {
                    _cut.CutStarted = true;
                    _cut.Closure = _position;
                    _cut.LengthSinceClosure = 0;
                }
                return;
            }
            if (Is(name, _config.LayerEtch, number))
            {
                UnitsBack();
                EnsureCut(number);
                _cut.Etch = true;
                return;
            }
            foreach (var condition in new[] { _config.LayerLarge, _config.LayerMedium, _config.LayerSmall })
            {
                if (!Is(name, condition, number))
                    continue;
                UnitsBack();
                EnsureCut(number);
                _cut.Cut.Condition = condition.Trim();
                return;
            }

            _program.Warn(number, $"Unknown macro \"{name}\".");
        }

        /// <summary>
        /// Whether a macro called <paramref name="name"/> is the configured <paramref name="macro"/>,
        /// ignoring case. Another program writes the etch macro without its letter (<c>"7"</c> for
        /// <c>"L7"</c>); a bare number also matches the configured name it ends.
        /// </summary>
        private bool Is(string name, string macro, int number)
        {
            if (string.IsNullOrWhiteSpace(macro))
                return false;
            var configured = macro.Trim();
            if (string.Equals(name, configured, StringComparison.OrdinalIgnoreCase))
                return true;
            if (name.Length > 0 && name.All(char.IsDigit) && configured.Length == name.Length + 1
                && char.IsLetter(configured[0]) && configured.EndsWith(name, StringComparison.Ordinal))
            {
                _program.Note(number, $"Macro \"{name}\" is read as \"{configured}\".");
                return true;
            }
            return false;
        }

        /// <summary>
        /// Whether a line swaps pallets: the configured code, or either one a CI Fiber program is
        /// known to use, since the program may come from other settings or other software.
        /// </summary>
        private bool IsPalletChange(string line) =>
            Same(line, WithoutBlockDelete(CIFiberPostConfig.CodeLine(_config.PalletChangeCode)?.Trim() ?? ""))
            || Same(line, CIFiberPostConfig.ChangePalletCall)
            || Same(line, CIFiberPostConfig.TableInCode);

        private void EndSheet(int number)
        {
            FinishCut(number, missingEnd: true);
            _part = null;
            _sheetEnded = true;
        }

        // Cincinnati's nesting software calls these around every sheet of a program of several.
        private const string SeveralSheetsStart = "PROGRAMSTART_2.NC";
        private const string SeveralSheetsEnd = "PROGRAMEND_2.NC";

        private void ReadExternalCall(string name, int number)
        {
            if (IsPalletChange($"L {name}") || Same(name, SeveralSheetsEnd))
            {
                EndSheet(number);
                return;
            }
            if (Same(name, CIFiberPostConfig.CallName(_config.ProgramStartMacro)) || Same(name, SeveralSheetsStart))
            {
                UnitsBack();
                return;
            }
            if (Same(name, CIFiberPostConfig.CallName(_config.ProgramEndMacro)))
            {
                FinishCut(number, missingEnd: true);
                _part = null;
                return;
            }
            _program.Warn(number, $"Unknown program call \"L {name}\".");
        }

        private void ReadVariable(string name, string value, int number)
        {
            switch (name)
            {
                case "MATERIAL":
                    ReadMaterial(value.Trim().Trim('"').Trim(), number);
                    return;
                case "THICKNESS":
                    if (Number(value, number, name) is { } thickness)
                    {
                        if (!_sawThickness)
                        {
                            _sawThickness = true;
                            _program.Thickness = thickness;
                        }
                        else if (System.Math.Abs(thickness - _program.Thickness) > 1e-9)
                            _program.Warn(number, $"The thickness changes to {value}; only the first, {_program.Thickness.ToString(CultureInfo.InvariantCulture)}, is kept.");
                    }
                    return;
                case "X_SIZE":
                    if (Number(value, number, name) is { } length)
                    {
                        _xSize = length;
                        if (_sheet is { Parts.Count: 0 })
                            _sheet.Length = length;
                    }
                    return;
                case "Y_SIZE":
                    if (Number(value, number, name) is { } width)
                    {
                        _ySize = width;
                        if (_sheet is { Parts.Count: 0 })
                            _sheet.Width = width;
                    }
                    return;
                case "UNIT":
                    ReadUnit(value, number);
                    return;
                case "SHEET_WEIGHT":
                case "R3":
                    return;
                case "R4":
                    if (_part != null && _part.Cuts.Count == 0
                        && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var partNumber))
                        _part.Number = partNumber;
                    return;
                default:
                    _program.Warn(number, $"Unknown value V.E.{name}.");
                    return;
            }
        }

        private double ReadLift(string value, int number)
        {
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lift))
                return lift;
            _program.Warn(number, $"V.P.Z_LIFT is not a number: \"{value}\".");
            return double.NaN;
        }

        private double? Number(string value, int number, string name)
        {
            if (double.TryParse(value.Trim().Trim('"'), NumberStyles.Float, CultureInfo.InvariantCulture, out var result))
                return result;
            _program.Warn(number, $"V.E.{name} is not a number: \"{value}\".");
            return null;
        }

        private void ReadUnit(string value, int number)
        {
            if (!int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
            {
                _program.Warn(number, $"V.E.UNIT is not a unit code: \"{value}\"; read as inches.");
                return;
            }

            var units = code == _config.InchUnitCode ? Units.Inches
                : code == _config.MetricUnitCode ? Units.Millimeters
                : (Units?)null;
            if (units == null)
            {
                _program.Warn(number, $"Unknown unit code V.E.UNIT = {code}; read as inches.");
                units = Units.Inches;
            }

            if (!_sawUnit)
            {
                _sawUnit = true;
                _program.Units = units.Value;
            }
            else if (units != _program.Units)
                _program.Warn(number, $"The units change to {units}; the program is read in {_program.Units}.");
        }

        /// <summary>
        /// The material from the post's material table: the plain row's name, and the gas of a row
        /// for that material and a gas; the code itself when no row has it.
        /// </summary>
        private void ReadMaterial(string code, int number)
        {
            if (_program.MaterialCode.Length > 0)
            {
                if (!string.Equals(_program.MaterialCode, code, StringComparison.OrdinalIgnoreCase))
                    _program.Warn(number, $"The material changes to \"{code}\"; only the first, \"{_program.MaterialCode}\", is kept.");
                return;
            }

            _program.MaterialCode = code;
            string plain = null, gasMaterial = null, gas = null;
            foreach (var entry in _config.MaterialCodes ?? new Dictionary<string, string>())
            {
                if (string.IsNullOrWhiteSpace(entry.Key)
                    || !string.Equals(entry.Value?.Trim(), code, StringComparison.OrdinalIgnoreCase))
                    continue;
                var comma = entry.Key.IndexOf(',');
                if (comma < 0)
                    plain ??= entry.Key.Trim();
                else if (gasMaterial == null)
                {
                    gasMaterial = entry.Key[..comma].Trim();
                    gas = entry.Key[(comma + 1)..].Trim();
                }
            }

            if (plain != null)
            {
                _program.MaterialName = plain;
                if (gasMaterial != null && string.Equals(gasMaterial, plain, StringComparison.OrdinalIgnoreCase))
                    _program.AssistGas = gas;
            }
            else if (gasMaterial != null)
            {
                _program.MaterialName = gasMaterial;
                _program.AssistGas = gas;
            }
            else
            {
                _program.MaterialName = code;
                _program.Warn(number, $"Material code \"{code}\" has no row in the post's material codes.");
            }
        }

        // ----- words -----

        private void ReadWords(string code, string original, int number)
        {
            var words = new List<(char Letter, double Value)>();
            var at = 0;
            for (var match = Word.Match(code); match.Success; match = Word.Match(code, at))
            {
                words.Add((match.Groups[1].Value[0],
                    double.Parse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture)));
                at = match.Index + match.Length;
                if (at >= code.Length)
                    break;
            }
            if (words.Count == 0 || code[at..].Trim().Length > 0)
            {
                _program.Warn(number, $"Not understood: {original}");
                return;
            }

            double? x = null, y = null, i = null, j = null;
            var raise = false;
            var unknownG = false;
            foreach (var (letter, value) in words)
            {
                switch (letter)
                {
                    case 'G':
                        unknownG |= !ReadG(value, number);
                        break;
                    case 'M':
                        if (ReadM(value, number))
                            raise = true;
                        if (_ended)
                            return;
                        break;
                    case 'X':
                        x = value;
                        break;
                    case 'Y':
                        y = value;
                        break;
                    case 'I':
                        i = value;
                        break;
                    case 'J':
                        j = value;
                        break;
                    case 'F':
                        break; // feed rates belong to the machine's cutting conditions
                    case 'Z':
                        if (!raise)
                            _program.Warn(number, $"Z word ignored: {original}");
                        break;
                    default:
                        _program.Warn(number, $"{letter} word ignored: {original}");
                        break;
                }
            }

            // A code not understood may not be a move (G4 X2 dwells): its coordinates are not followed.
            if (unknownG || (x == null && y == null && i == null && j == null))
                return;
            if (_motion < 0)
            {
                _program.Warn(number, $"Coordinates with no motion code: {original}");
                return;
            }

            var scale = UnitScale();
            x *= scale;
            y *= scale;
            i *= scale;
            j *= scale;

            var target = _incremental
                ? _position + new Vector(x ?? 0, y ?? 0)
                : new Vector(x ?? _position.X, y ?? _position.Y);
            switch (_motion)
            {
                case 0:
                    Rapid(target, number);
                    break;
                case 1:
                    Cut(new LinearMove(target), number);
                    break;
                default:
                    if (i == null && j == null)
                    {
                        _program.Warn(number, $"Arc with no I or J, read as a line: {original}");
                        Cut(new LinearMove(target), number);
                        break;
                    }
                    var center = _absoluteCenters
                        ? new Vector(i ?? _position.X, j ?? _position.Y)
                        : _position + new Vector(i ?? 0, j ?? 0);
                    Cut(new ArcMove(target, center, _motion == 2 ? RotationType.CW : RotationType.CCW), number);
                    break;
            }
        }

        // The start macro and every cutting macro but the cool point put the units back to what
        // V.E.UNIT says.
        private void UnitsBack() => _activeUnits = null;

        /// <summary>
        /// What turns a coordinate into the program's units: 1 unless <c>G70</c> or <c>G71</c> left the
        /// control in the other ones. With no unit code, or one for both, the program's are not known.
        /// </summary>
        private double UnitScale()
        {
            if (_activeUnits == null || !_sawUnit || _activeUnits == _program.Units || _config.InchUnitCode == _config.MetricUnitCode)
                return 1;
            return _activeUnits == Units.Millimeters ? 1 / MillimetersPerInch : MillimetersPerInch;
        }

        /// <summary>Reads a G code; false when it is not known.</summary>
        private bool ReadG(double value, int number)
        {
            if (value != System.Math.Floor(value))
            {
                _program.Warn(number, $"Unknown G code G{value.ToString(CultureInfo.InvariantCulture)}.");
                return false;
            }

            switch ((int)value)
            {
                case 0:
                case 1:
                case 2:
                case 3:
                    _motion = (int)value;
                    return true;
                case 40:
                    _program.Note(number, "G40 (compensation off) is read as the end of the cut's compensation.");
                    return true;
                case 41:
                    EnsureCut(number);
                    _cut.Cut.Compensation = PostedCompensation.Left;
                    return true;
                case 42:
                    EnsureCut(number);
                    _cut.Cut.Compensation = PostedCompensation.Right;
                    return true;
                case 70:
                    _activeUnits = Units.Inches;
                    return true;
                case 71:
                    _activeUnits = Units.Millimeters;
                    return true;
                case 90:
                    _incremental = false;
                    return true;
                case 91:
                    _incremental = true;
                    _program.Note(number, "G91: coordinates are read as incremental.");
                    return true;
                case 140:
                case 141:
                    _program.Note(number, $"G{(int)value} (contour masking) does not change the path.");
                    return true;
                case 161:
                    _absoluteCenters = true;
                    _program.Note(number, "G161: arc centers are read as absolute.");
                    return true;
                case 162:
                    _absoluteCenters = false;
                    return true;
                case 17:
                    return true; // the XY plane, the only one a laser cuts in
                case 32:
                case 33:
                    _program.Note(number, $"G{(int)value} is not a standard code on this controller; read as a head height "
                        + "lock (G32) or unlock (G33), which marks the cut it touches.");
                    HeightLock(locks: (int)value == 32);
                    return true;
                default:
                    _program.Warn(number, $"Unknown G code G{(int)value}.");
                    return false;
            }
        }

        /// <summary>Reads an M code; true when it raises the head (M104).</summary>
        private bool ReadM(double value, int number)
        {
            var code = (int)value;
            if (value == code && (code == 30 || code == 2))
            {
                End(number);
                return false;
            }
            if (value == code && (code == 0 || code == 1))
                return false; // a stop for the operator
            if (value == code && code == 104)
            {
                _raiseNext = true;
                _program.Note(number, "M104 is read as a head raise before the next rapid.");
                return true;
            }
            if (IsPalletChange($"M{value.ToString(CultureInfo.InvariantCulture)}"))
            {
                EndSheet(number);
                return false;
            }
            _program.Warn(number, $"Unknown M code M{value.ToString(CultureInfo.InvariantCulture)}.");
            return false;
        }

        private void End(int number)
        {
            FinishCut(number, missingEnd: true);
            _ended = true;
        }

        // ----- cuts -----

        private void Rapid(Vector target, int number)
        {
            _sawMotion = true;
            if (_cut != null && _cut.Cut.Moves.Count > 0)
            {
                // A rapid inside a cut starts another one under the same macros: the next stroke
                // of an etched text, or a contour another program cuts without a new pierce macro.
                var etch = _cut.Etch;
                var condition = _cut.Cut.Condition;
                FinishCut(number, missingEnd: true);
                StartCut(number);
                _cut.Etch = etch;
                _cut.Cut.Condition = condition;
            }
            EnsureCut(number);
            _cut.Cut.Pierce = target;
            if (_raiseNext)
            {
                _cut.Cut.RaisedBefore = true;
                _raiseNext = false;
            }
            _position = target;
        }

        private void Cut(Motion move, int number)
        {
            _sawMotion = true;
            EnsureCut(number);
            var start = _position;
            var state = _cut;

            LayerType layer;
            if (state.Etch)
                layer = LayerType.Scribe;
            else if (!state.CutStarted)
                layer = LayerType.Leadin;
            else if (state.Closed)
                layer = LayerType.Leadout;
            else
            {
                layer = LayerType.Cut;
                state.LengthSinceClosure += move is ArcMove ? double.PositiveInfinity : start.DistanceTo(move.EndPoint);
                if (state.LengthSinceClosure > PointTolerance && Near(move.EndPoint, state.Closure))
                    state.Closed = true;
            }

            SetLayer(move, layer);
            state.Cut.Moves.Add(move);
            _position = move.EndPoint;
        }

        private void EnsureCut(int number)
        {
            if (_cut == null)
                StartCut(number);
        }

        private void StartCut(int number)
        {
            _cut = new CutState
            {
                Cut = new PostedCut
                {
                    Pierce = _position,
                    RestartLabel = _pendingLabel,
                    FirstLine = _pendingLabel > 0 ? _pendingLabelLine : number,
                },
                Owner = _part,
                Remainder = _remainderNext,
            };
            _pendingLabel = 0;
            _pendingLabelLine = 0;
            _remainderNext = false;
            if (_lockNext)
                MarkHeight(_cut.Cut, locks: true);
            _lockNext = false;
        }

        /// <summary>
        /// A head height lock or unlock: it marks the cut being read; between cuts, a lock marks the
        /// next cut and an unlock the last one.
        /// </summary>
        private void HeightLock(bool locks)
        {
            if (_cut != null)
                MarkHeight(_cut.Cut, locks);
            else if (locks)
                _lockNext = true;
            else if (_lastCut != null)
                MarkHeight(_lastCut, locks: false);
        }

        private static void MarkHeight(PostedCut cut, bool locks)
        {
            cut.HeadHeightLocked = true;
            // The cutting condition starts height following itself, so a change ahead of it is not in the cut.
            var beforePierce = cut.Moves.Count == 0 && string.IsNullOrEmpty(cut.Condition);
            cut.HeadLocks.Add((beforePierce ? -1 : cut.Moves.Count, locks));
        }

        /// <summary>Ends the cut being read; one with no moves (a pierce macro before the end macro) is dropped.</summary>
        private void FinishCut(int number, bool missingEnd)
        {
            var state = _cut;
            _cut = null;
            if (state == null || state.Cut.Moves.Count == 0)
                return;
            _lastCut = state.Cut;

            if (missingEnd)
                _program.Note(number, $"A cut ends without \"{_config.LayerCutEnd}\".");

            var cut = state.Cut;
            bool closed;
            if (state.Etch)
            {
                cut.Kind = PostedCutKind.Mark;
                foreach (var move in cut.Moves)
                    SetLayer(move, LayerType.Scribe);
                closed = false;
            }
            else
            {
                if (state.CutStarted)
                {
                    closed = state.Closed;
                    // Cool point called before the lead-in: find where the contour closes instead.
                    if (!closed && !cut.Moves.Any(move => PostedCut.LayerOf(move) == LayerType.Leadin))
                        closed = SplitWithoutCutMacro(cut, onlyIfClosed: true);
                }
                else
                {
                    _program.Note(cut.FirstLine, $"A cut has no \"{_config.LayerCut}\"; its lead-in is taken to end where the path first reaches the point it closes on.");
                    closed = SplitWithoutCutMacro(cut, onlyIfClosed: false);
                }
                cut.Kind = cut.Compensation == PostedCompensation.None && !closed && !state.Remainder
                    ? PostedCutKind.Open
                    : PostedCutKind.Through;
            }
            if (closed)
                _closed.Add(cut);

            var owner = state.Owner;
            if (owner == null)
            {
                var sheet = EnsureSheet(cut.FirstLine);
                owner = sheet.Parts.Count > 0 && sheet.Parts[^1].IsSheetCuts ? sheet.Parts[^1] : null;
                if (owner == null)
                {
                    owner = new PostedPart { IsSheetCuts = true };
                    sheet.Parts.Add(owner);
                }
            }
            owner.Cuts.Add(cut);
        }

        /// <summary>
        /// Layers a cut read without the nozzle-cooling macro: the lead-in runs to the first point
        /// the path later returns to (the pierce itself when it is on the contour), the contour
        /// returns to it, and anything after is lead-out. A path that never closes keeps one lead-in
        /// move when it is compensated, unless <paramref name="onlyIfClosed"/> leaves its layers as they
        /// are. Returns whether it closes.
        /// </summary>
        private static bool SplitWithoutCutMacro(PostedCut cut, bool onlyIfClosed)
        {
            var moves = cut.Moves;
            const int MostLeadInMoves = 10;
            for (var s = -1; s < System.Math.Min(moves.Count - 1, MostLeadInMoves); s++)
            {
                var point = s < 0 ? cut.Pierce : moves[s].EndPoint;
                var from = point;
                var length = 0.0;
                for (var e = s + 1; e < moves.Count; e++)
                {
                    length += moves[e] is ArcMove ? double.PositiveInfinity : from.DistanceTo(moves[e].EndPoint);
                    from = moves[e].EndPoint;
                    if (length <= PointTolerance || !Near(moves[e].EndPoint, point))
                        continue;

                    for (var k = 0; k < moves.Count; k++)
                        SetLayer(moves[k], k <= s ? LayerType.Leadin : k <= e ? LayerType.Cut : LayerType.Leadout);
                    return true;
                }
            }

            if (onlyIfClosed)
                return false;
            var leadIn = cut.Compensation != PostedCompensation.None && moves.Count > 1 ? 1 : 0;
            for (var k = 0; k < moves.Count; k++)
                SetLayer(moves[k], k < leadIn ? LayerType.Leadin : LayerType.Cut);
            return false;
        }

        private static void SetLayer(Motion move, LayerType layer)
        {
            switch (move)
            {
                case LinearMove line:
                    line.Layer = layer;
                    break;
                case ArcMove arc:
                    arc.Layer = layer;
                    break;
            }
        }

        internal static bool Near(Vector a, Vector b) =>
            System.Math.Abs(a.X - b.X) <= PointTolerance && System.Math.Abs(a.Y - b.Y) <= PointTolerance;

        // ----- parts and sheets -----

        private PostedPart OpenPart(int number)
        {
            _partMarkers = true;
            var part = new PostedPart();
            EnsureSheet(number).Parts.Add(part);
            _part = part;
            return part;
        }

        private PostedSheet EnsureSheet(int number)
        {
            if (_sheet == null || _sheetEnded)
                StartSheet(number);
            return _sheet;
        }

        private void StartSheet(int number)
        {
            _sheetEnded = false;
            if (_sheet is { Parts.Count: 0 } && !_layouts.ContainsKey(_sheet))
            {
                _sheet.FirstLine = number;
                _sheet.Length = _xSize ?? 0;
                _sheet.Width = _ySize ?? 0;
                return;
            }

            _sheet = new PostedSheet { Length = _xSize ?? 0, Width = _ySize ?? 0, FirstLine = number };
            _program.Sheets.Add(_sheet);
        }

        /// <summary>
        /// Folds the repeats of one layout (<c>( Layout k - i of n )</c>) into one sheet cut that many
        /// times, when every repeat cuts the same. Repeats that differ stay separate sheets.
        /// </summary>
        private void FoldLayoutCopies()
        {
            var sheets = _program.Sheets;
            for (var s = 0; s < sheets.Count; s++)
            {
                if (!_layouts.TryGetValue(sheets[s], out var layout))
                    continue;

                var end = s + 1;
                while (end < sheets.Count && _layouts.TryGetValue(sheets[end], out var next) && next.Layout == layout.Layout)
                    end++;

                var copies = end - s;
                if (!Enumerable.Range(s + 1, copies - 1).All(c => SameLayout(sheets[s], sheets[c])))
                {
                    _program.Warn(sheets[s].FirstLine, $"The {copies} copies of layout {layout.Layout} do not cut the same; they are kept as separate sheets.");
                    s = end - 1;
                    continue;
                }

                if (copies != layout.Copies)
                    _program.Warn(sheets[s].FirstLine, $"Layout {layout.Layout} is marked as {layout.Copies} sheets, but the program cuts {copies}.");
                sheets[s].Quantity = copies;
                sheets.RemoveRange(s + 1, copies - 1);
            }
        }

        private static bool SameLayout(PostedSheet a, PostedSheet b)
        {
            if (a.Length != b.Length || a.Width != b.Width || a.Parts.Count != b.Parts.Count)
                return false;
            for (var p = 0; p < a.Parts.Count; p++)
            {
                var pa = a.Parts[p];
                var pb = b.Parts[p];
                if (pa.Name != pb.Name || pa.Number != pb.Number || pa.IsSheetCuts != pb.IsSheetCuts || pa.Cuts.Count != pb.Cuts.Count)
                    return false;
                for (var c = 0; c < pa.Cuts.Count; c++)
                    if (!SameCut(pa.Cuts[c], pb.Cuts[c]))
                        return false;
            }
            return true;
        }

        private static bool SameCut(PostedCut a, PostedCut b)
        {
            if (a.Kind != b.Kind || a.Condition != b.Condition || a.Compensation != b.Compensation
                || a.RaisedBefore != b.RaisedBefore || a.LiftAfter != b.LiftAfter || !a.HeadLocks.SequenceEqual(b.HeadLocks)
                || !Near(a.Pierce, b.Pierce) || a.Moves.Count != b.Moves.Count)
                return false;
            for (var m = 0; m < a.Moves.Count; m++)
            {
                var ma = a.Moves[m];
                var mb = b.Moves[m];
                if (ma.GetType() != mb.GetType() || PostedCut.LayerOf(ma) != PostedCut.LayerOf(mb) || !Near(ma.EndPoint, mb.EndPoint))
                    return false;
                if (ma is ArcMove arcA && mb is ArcMove arcB
                    && (arcA.Rotation != arcB.Rotation || !Near(arcA.CenterPoint, arcB.CenterPoint)))
                    return false;
            }
            return true;
        }

        // ----- helpers -----

        /// <summary>Whether a line is the configured code, ignoring case and spaces.</summary>
        private static bool Same(string line, string configured) =>
            !string.IsNullOrWhiteSpace(configured)
            && string.Equals(Squeeze(line), Squeeze(configured), StringComparison.OrdinalIgnoreCase);

        private static string Squeeze(string text) =>
            new string((text ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());

        /// <summary>
        /// How many lines from <paramref name="index"/> make up the configured block
        /// <paramref name="code"/> (one or more lines), or 0 when they do not.
        /// </summary>
        private int MatchBlock(string code, int index)
        {
            if (string.IsNullOrWhiteSpace(code))
                return 0;

            var wanted = CIFiberPostConfig.CodeLine(code).Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var at = index;
            foreach (var line in wanted)
            {
                while (at < _lines.Count && _lines[at].Trim().Length == 0 && at > index)
                    at++;
                if (at >= _lines.Count || !Same(_lines[at].Trim(), line))
                    return 0;
                at++;
            }
            return at - index;
        }
    }

    /// <summary>
    /// Groups the cuts of a program with no part markers into parts: each closed cut joins the
    /// smallest closed perimeter around it (a closed cut inside an odd number of others is a hole),
    /// open cuts and marks join the part they lie inside, and the rest are sheet cuts. Parts keep the
    /// order of their first cut.
    /// </summary>
    private static class ContainmentGrouping
    {
        private sealed class Outline
        {
            public PostedCut Cut { get; init; }
            public List<Vector> Points { get; init; }
            public double Area { get; init; }
            public double MinX { get; init; }
            public double MinY { get; init; }
            public double MaxX { get; init; }
            public double MaxY { get; init; }
        }

        /// <summary>Groups the sheet's cuts; true when that changes their order (a part cut in several runs).</summary>
        public static bool Group(PostedSheet sheet, HashSet<PostedCut> closed)
        {
            var cuts = sheet.Cuts.ToList();
            var outlines = cuts.Where(closed.Contains).Select(OutlineOf).Where(o => o != null).ToList();

            var parent = new Dictionary<PostedCut, Outline>();
            foreach (var outline in outlines)
                parent[outline.Cut] = Smallest(outlines, outline.Points[0], outline);

            int Depth(PostedCut cut)
            {
                var depth = 0;
                for (var p = parent[cut]; p != null && depth < outlines.Count; p = parent[p.Cut])
                    depth++;
                return depth;
            }

            var perimeterOf = new Dictionary<PostedCut, PostedCut>();
            foreach (var cut in cuts)
            {
                if (parent.ContainsKey(cut))
                {
                    perimeterOf[cut] = Depth(cut) % 2 == 0 ? cut : parent[cut].Cut;
                    continue;
                }

                var inside = TestPoint(cut) is { } point ? Smallest(outlines, point, null) : null;
                perimeterOf[cut] = inside != null && Depth(inside.Cut) % 2 == 0 ? inside.Cut : null;
            }

            var parts = new List<PostedPart>();
            var byPerimeter = new Dictionary<PostedCut, PostedPart>();
            PostedPart sheetRun = null;
            foreach (var cut in cuts)
            {
                var perimeter = perimeterOf[cut];
                if (perimeter == null)
                {
                    if (sheetRun == null)
                    {
                        sheetRun = new PostedPart { IsSheetCuts = true };
                        parts.Add(sheetRun);
                    }
                    sheetRun.Cuts.Add(cut);
                    continue;
                }

                sheetRun = null;
                if (!byPerimeter.TryGetValue(perimeter, out var part))
                {
                    part = new PostedPart();
                    byPerimeter[perimeter] = part;
                    parts.Add(part);
                }
                part.Cuts.Add(cut);
            }

            var reordered = !parts.SelectMany(part => part.Cuts).SequenceEqual(cuts);
            sheet.Parts.Clear();
            sheet.Parts.AddRange(parts);
            return reordered;
        }

        /// <summary>The smallest outline other than <paramref name="self"/> around <paramref name="point"/>.</summary>
        private static Outline Smallest(List<Outline> outlines, Vector point, Outline self)
        {
            Outline best = null;
            foreach (var outline in outlines)
            {
                if (outline == self || (self != null && outline.Area <= self.Area)
                    || point.X < outline.MinX || point.X > outline.MaxX || point.Y < outline.MinY || point.Y > outline.MaxY
                    || (best != null && outline.Area >= best.Area) || !Contains(outline.Points, point))
                    continue;
                best = outline;
            }
            return best;
        }

        /// <summary>A point on an open cut or mark: the middle of its first cutting move.</summary>
        private static Vector? TestPoint(PostedCut cut)
        {
            var from = cut.Pierce;
            foreach (var move in cut.Moves)
            {
                var layer = PostedCut.LayerOf(move);
                if (layer is LayerType.Cut or LayerType.Scribe)
                    return move is ArcMove ? move.EndPoint : new Vector((from.X + move.EndPoint.X) / 2, (from.Y + move.EndPoint.Y) / 2);
                from = move.EndPoint;
            }
            return null;
        }

        private static Outline OutlineOf(PostedCut cut)
        {
            var from = cut.Pierce;
            var points = new List<Vector>();
            foreach (var move in cut.Moves)
            {
                var layer = PostedCut.LayerOf(move);
                if (layer == LayerType.Cut)
                {
                    if (points.Count == 0)
                        points.Add(from);
                    if (move is ArcMove arc)
                        AddArc(points, from, arc);
                    else
                        points.Add(move.EndPoint);
                }
                from = move.EndPoint;
            }
            if (points.Count < 3)
                return null;

            var area = 0.0;
            for (var i = 0; i < points.Count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % points.Count];
                area += a.X * b.Y - b.X * a.Y;
            }

            return new Outline
            {
                Cut = cut,
                Points = points,
                Area = System.Math.Abs(area) / 2,
                MinX = points.Min(p => p.X),
                MinY = points.Min(p => p.Y),
                MaxX = points.Max(p => p.X),
                MaxY = points.Max(p => p.Y),
            };
        }

        private static void AddArc(List<Vector> points, Vector start, ArcMove arc)
        {
            var center = arc.CenterPoint;
            var radius = center.DistanceTo(start);
            var a0 = PortableMath.Atan2(start.Y - center.Y, start.X - center.X);
            var a1 = PortableMath.Atan2(arc.EndPoint.Y - center.Y, arc.EndPoint.X - center.X);
            var full = ReadSession.Near(start, arc.EndPoint);
            var sweep = a1 - a0;
            if (arc.Rotation == RotationType.CCW)
            {
                if (full || sweep <= 0)
                    sweep += 2 * System.Math.PI;
            }
            else if (full || sweep >= 0)
                sweep -= 2 * System.Math.PI;

            var steps = System.Math.Max(4, (int)System.Math.Ceiling(System.Math.Abs(sweep) / (System.Math.PI / 16)));
            for (var k = 1; k < steps; k++)
            {
                var angle = a0 + sweep * k / steps;
                points.Add(new Vector(center.X + radius * PortableMath.Cos(angle), center.Y + radius * PortableMath.Sin(angle)));
            }
            points.Add(arc.EndPoint);
        }

        private static bool Contains(List<Vector> polygon, Vector point)
        {
            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var a = polygon[i];
                var b = polygon[j];
                if ((a.Y > point.Y) != (b.Y > point.Y)
                    && point.X < (b.X - a.X) * (point.Y - a.Y) / (b.Y - a.Y) + a.X)
                    inside = !inside;
            }
            return inside;
        }
    }
}
