using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using OpenNest.CNC;
using OpenNest.CNC.Reading;
using OpenNest.Geometry;

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>One torch-on (or marker-on) stretch of a program, in plate coordinates.</summary>
    internal sealed class PhoenixReadCut
    {
        /// <summary>The line the torch or marker turns on at.</summary>
        public int Line { get; init; }

        public bool IsMark { get; init; }

        public Vector Pierce { get; init; }

        public KerfType Compensation { get; init; }

        public List<PhoenixReadMove> Moves { get; } = new();
    }

    /// <summary>A cutting move, and whether height control was on for it.</summary>
    internal sealed record PhoenixReadMove(Motion Motion, bool HeightOn);

    /// <summary>
    /// Follows a program as the control would: incremental moves, torch, marker, compensation and
    /// height control. It reads only what <see cref="PhoenixProgramWriter"/> writes. A line it does
    /// not know, a match that runs out of time (described by <see cref="MatchTimeouts"/>), or a
    /// code in a state that would damage something (a rapid with the torch on or the height
    /// frozen, a cut with the torch off), is a <see cref="FormatException"/>.
    /// </summary>
    internal sealed class PhoenixProgramReader
    {
        private const string Number = @"(-?(?:\d+\.?\d*|\.\d+))";

        /// <summary>
        /// The longest one match may take. The writer's lines match in a small fraction of it; it
        /// stops a damaged program from stalling the post.
        /// </summary>
        private static readonly TimeSpan MatchTimeout = TimeSpan.FromSeconds(1);

        private static readonly Regex Comment = Pattern(@"\([^()]*\)");
        private static readonly Regex Straight = Pattern($"^G0([01])X{Number}Y{Number}$");
        private static readonly Regex Curved =
            Pattern($"^G0([23])X{Number}Y{Number}I{Number}J{Number}$");
        private static readonly Regex Setting =
            Pattern($@"^(G59 V\d+ F{Number}|G43X{Number}|F{Number})$");
        private static readonly Regex HeightOff = Pattern($"^M50( N| H{Number})?$");

        private readonly List<PhoenixReadCut> _cuts = new();
        private readonly HashSet<string> _setup = new();
        private int _line;
        private Vector _position = Vector.Zero;
        private KerfType _compensation = KerfType.None;
        private PhoenixReadCut _cut;
        private bool _heightOn;
        private bool _ended;

        /// <summary>The program's marks and cuts in the order it makes them.</summary>
        public static List<PhoenixReadCut> Read(string program)
        {
            var reader = new PhoenixProgramReader();
            foreach (var line in program.Split('\n'))
            {
                reader._line++;
                try
                {
                    reader.ReadLine(Comment.Replace(line, "").Trim());
                }
                catch (RegexMatchTimeoutException timeout)
                {
                    throw reader.Fault(MatchTimeouts.Describe(timeout), timeout);
                }
            }
            reader.Require(reader._ended, "the program does not end with M02");
            return reader._cuts;
        }

        private static Regex Pattern(string pattern) =>
            new(pattern, RegexOptions.Compiled, MatchTimeout);

        private void ReadLine(string code)
        {
            if (code.Length == 0)
                return;
            Require(!_ended, "there is code after M02");

            if (Straight.Match(code) is { Success: true } straight)
                Move(straight);
            else if (Curved.Match(code) is { Success: true } curved)
                Move(curved);
            else if (HeightOff.IsMatch(code))
                _heightOn = false;
            else if (!Setting.IsMatch(code))
                ReadCode(code);
        }

        private void ReadCode(string code)
        {
            switch (code)
            {
                case "G20" or "G91" or "G92X0.Y0.":
                    Require(_cuts.Count == 0 && _position == Vector.Zero, $"{code} comes after the first move");
                    _setup.Add(code);
                    break;
                case "M51":
                    _heightOn = true;
                    break;
                case "G41" or "G42":
                    Require(_cut == null, "compensation changes with the torch on");
                    _compensation = code == "G41" ? KerfType.Left : KerfType.Right;
                    break;
                case "G40":
                    Require(_cut == null, "compensation ends with the torch on");
                    _compensation = KerfType.None;
                    break;
                case "M07" or "M07 HS" or "M09":
                    TurnOn(isMark: code == "M09");
                    break;
                case "M08" or "M08 RT" or "M10":
                    Require(_cut != null && _cut.IsMark == (code == "M10"), $"{code} turns off what is not on");
                    _cut = null;
                    break;
                case "M19" or "M36T1" or "M37T1":
                    Require(_cut == null, $"{code} comes with the torch on");
                    break;
                case "M02":
                    Require(_cut == null, "the program ends with the torch on");
                    _ended = true;
                    break;
                default:
                    throw Fault($"\"{code}\" is not understood");
            }
        }

        private void TurnOn(bool isMark)
        {
            Require(_cut == null, "the torch turns on twice");
            Require(_setup.Count == 3, "the torch turns on before G20, G91 and G92");
            _cut = new PhoenixReadCut { Line = _line, IsMark = isMark, Pierce = _position, Compensation = _compensation };
            _cuts.Add(_cut);
        }

        private void Move(Match match)
        {
            var end = _position + Point(match, 2);
            if (match.Groups[1].Value == "0")
            {
                Require(_cut == null, "it rapids with the torch on");
                Require(_heightOn, "it rapids with height control off");
                Require(_compensation == KerfType.None, "it rapids with compensation on");
            }
            else
            {
                Require(_cut != null, "it cuts with the torch off");
                _cut.Moves.Add(new PhoenixReadMove(CuttingMove(match, end), _heightOn));
            }
            _position = end;
        }

        private Motion CuttingMove(Match match, Vector end) => match.Groups[1].Value switch
        {
            "2" => new ArcMove(end, _position + Point(match, 4), RotationType.CW),
            "3" => new ArcMove(end, _position + Point(match, 4), RotationType.CCW),
            _ => new LinearMove(end),
        };

        private static Vector Point(Match match, int group) => new(Value(match, group), Value(match, group + 1));

        private static double Value(Match match, int group) =>
            double.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture);

        private void Require(bool condition, string fault)
        {
            if (!condition)
                throw Fault(fault);
        }

        private FormatException Fault(string fault, Exception cause = null) =>
            new($"line {_line}: {fault}", cause);
    }
}
