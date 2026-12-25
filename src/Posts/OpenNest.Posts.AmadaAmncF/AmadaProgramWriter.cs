using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CNC.Posting;
using OpenNest.Geometry;
using static OpenNest.Posts.AmadaAmncF.AmadaFormatter;

namespace OpenNest.Posts.AmadaAmncF
{
    /// <summary>
    /// Writes one plate as an AMNC-F program, from Amada's <i>CNC Laser Machine (AMNC-F)
    /// Programming Manual</i>, LASER-AMNC-F PRO-E01-200406. Page numbers here are that manual's.
    /// Every contour is pierced by its own M103 and ended by its own M104, which turns the beam
    /// off and lifts the head, so no rapid runs with the head down.
    /// </summary>
    internal sealed class AmadaProgramWriter
    {
        public const string PostName = "Amada AMNC-F";

        private const double MillimetersPerInch = 25.4;

        private readonly AmadaPostConfig _config;

        public AmadaProgramWriter(AmadaPostConfig config)
        {
            _config = config;
        }

        /// <summary>The header line naming what posted the program (<see cref="PostSource"/>); null for none.</summary>
        public string SourceComment { get; init; }

        /// <summary>The plates that get a program: those with parts to cut.</summary>
        public static IReadOnlyList<Plate> PostedPlates(Nest nest) =>
            nest.Plates.Where(p => p.CutParts.Any()).ToList();

        // ----- refusals -----

        /// <summary>
        /// The control's material table for the nest; refuses what this post cannot write, before
        /// any output exists.
        /// </summary>
        public string Validate(Nest nest)
        {
            var plates = PostedPlates(nest);
            if (plates.Count == 0)
                throw new InvalidOperationException("The nest has no parts to cut.");

            TableSize.EnsureFits(nest, _config.MaxTableX, _config.MaxTableY);
            DisplayPerimeterTail.EnsurePostable(nest);
            // M104 lifts the head after every contour, so a marked rapid needs no code of its own.
            HeadRaise.EnsurePostable(nest, true, PostName);
            HeadHeightLock.EnsurePostable(nest, false, PostName);
            CommonLineCuts.EnsurePostable(nest, new AmadaPostProcessor(_config));
            EnsureSettings(plates.Count);
            foreach (var part in plates.SelectMany(p => p.CutParts))
                EnsureMarksApart(part);
            return MaterialTable(nest);
        }

        private void EnsureSettings(int programs)
        {
            EnsureCondition("Outside cuts (E)", _config.OutsideCondition, 1);
            EnsureCondition("Holes (E)", _config.HoleCondition, 1);
            EnsureCondition("Etch marks (E)", _config.MarkCondition, 0);
            if (_config.FirstProgramNumber < 1
                || _config.FirstProgramNumber + programs - 1 > AmadaPostConfig.MaxProgramNumber)
                throw new InvalidOperationException(
                    $"The {PostName} post would number its programs from {_config.FirstProgramNumber}, but the control "
                        + $"takes 1 to {AmadaPostConfig.MaxProgramNumber}. Change \"First program number (O)\" in the post settings.");
            if (_config.HomeX < 0 || _config.HomeY < 0 || _config.HomeX > 0 != _config.HomeY > 0)
                throw new InvalidOperationException(
                    $"The {PostName} post needs both \"Home X (in)\" and \"Home Y (in)\", or 0 in both, in the post settings.");
        }

        private static void EnsureCondition(string setting, int condition, int minimum)
        {
            if (condition < minimum || condition > AmadaPostConfig.MaxCondition)
                throw new InvalidOperationException(
                    $"\"{setting}\" in the {PostName} post settings is {condition}; it must be {minimum} to {AmadaPostConfig.MaxCondition}.");
        }

        /// <summary>Refuses a path that mixes etch marks and cuts: one condition would run both.</summary>
        private static void EnsureMarksApart(Part part)
        {
            if (PostContours.Extract(part).Any(c => !c.IsMark && c.Cuts.Any(IsScribe)))
                throw new InvalidOperationException(
                    $"{DisplayPerimeterTail.PartName(part)} has etch marks and cuts in one path, so its marks would be cut. "
                        + "Run Plan Cutting on the plate again to separate them.");
        }

        private static bool IsScribe(Motion motion) =>
            motion is LinearMove { Layer: LayerType.Scribe } or ArcMove { Layer: LayerType.Scribe };

        private string MaterialTable(Nest nest)
        {
            var material = nest.Material?.Name ?? "";
            var thickness = nest.Units == Units.Millimeters ? nest.Thickness / MillimetersPerInch : nest.Thickness;
            var described = $"\"{material}\" at {thickness.ToString("0.####", CultureInfo.InvariantCulture)} in";
            var row = _config.Find(material, thickness)
                ?? throw new InvalidOperationException(
                    $"The {PostName} post has no material table for {described}. Add a row with the table's name on the "
                        + "control to \"Material tables\" in the post settings.");

            var name = row.AmadaName?.Trim() ?? "";
            if (name.Length == 0 || name.Any(c => c is '(' or ')' or < ' ' or > '~'))
                throw new InvalidOperationException(
                    $"The {PostName} post's material table row for {described} needs a \"Name on the control\" of plain "
                        + "letters, digits and signs, without parentheses.");
            return name;
        }

        // ----- writing -----

        /// <param name="materialTable">The name <see cref="Validate"/> returned.</param>
        /// <param name="index">The program's place among the nest's programs, from 0.</param>
        public void Write(Nest nest, Plate plate, string materialTable, int index, DateTime date, TextWriter w)
        {
            WriteHeader(nest, plate, index, date, w);
            WriteCoordinates(nest.Units, w);
            Line(w, "M100");
            Line(w, $"M102({materialTable})");
            foreach (var part in plate.CutParts)
                WritePart(part, w);
            Line(w, "M101");
            // Home return; it also ends the program (I-21).
            Line(w, "G50");
            Line(w, "%");
        }

        private void WriteHeader(Nest nest, Plate plate, int index, DateTime date, TextWriter w)
        {
            // A comment right after the number shows in the control's program list (I-19).
            Line(w, $"O{_config.FirstProgramNumber + index:0000}({CommentText(nest.Name)})");
            Line(w, $"(DATE : {date.ToString("MM-dd-yy", CultureInfo.InvariantCulture)})");
            if (SourceComment != null)
                Line(w, $"({CommentText(SourceComment)})");
            if (_config.NoteNotRunOnMachine)
                Line(w, "(POST WRITTEN FROM THE MANUAL - NOT RUN ON A MACHINE YET)");
            var units = nest.Units == Units.Millimeters ? "MM" : "IN";
            var size = $"{Coordinate(plate.Size.Length)} X {Coordinate(plate.Size.Width)} {units}";
            Line(w, $"(SHEET = {size})");
            if (plate.Quantity > 1)
                Line(w, $"(RUN {plate.Quantity} TIMES)");
        }

        /// <summary>
        /// Units, then the coordinate system they reset: G92 with the machine's home position, or
        /// G130, which sends the axes home (I-7, I-8, I-47).
        /// </summary>
        private void WriteCoordinates(Units units, TextWriter w)
        {
            var metric = units == Units.Millimeters;
            Line(w, metric ? "G21" : "G20");
            if (_config.HomeX > 0)
            {
                var scale = metric ? MillimetersPerInch : 1;
                Line(w, $"G92{Point(new Vector(_config.HomeX * scale, _config.HomeY * scale))}");
            }
            else
                Line(w, "G130");
            Line(w, "G90");
        }

        private void WritePart(Part part, TextWriter w)
        {
            Line(w, $"(PART {CommentText(part.BaseDrawing?.Name)})");
            foreach (var cut in CompensatedContours.Extract(part))
            {
                if (!cut.Contour.IsMark)
                    WriteContour(cut, cut.IsHole ? _config.HoleCondition : _config.OutsideCondition, w);
                else if (_config.MarkCondition > 0)
                    WriteContour(cut, _config.MarkCondition, w);
            }
        }

        private static void WriteContour(CompensatedContour cut, int condition, TextWriter w)
        {
            var contour = cut.Contour;
            // G41 leaves the part right of travel, G42 left of it. Compensation starts on the
            // rapid to the pierce, never on an arc (I-22, I-23).
            var compensation = cut.Kerf switch
            {
                KerfType.Left => "G41",
                KerfType.Right => "G42",
                _ => "",
            };
            Line(w, $"E{condition}");
            Line(w, $"G00{compensation}{Point(contour.Pierce)}");
            // M103 lowers the head and pierces; A0 leaves the pierce out (I-25).
            Line(w, contour.IsMark ? "M103A0" : "M103");

            var position = contour.Pierce;
            foreach (var motion in PostedMoves(contour))
            {
                WriteMotion(motion, position, w);
                position = motion.EndPoint;
            }

            Line(w, "M104");
            if (compensation != "")
                Line(w, "G00G40");
        }

        /// <summary>
        /// The contour's moves, less a cut-off's overcut past the far sheet edge: the post has no
        /// head-height lock for it, so the cut stops at the nominal edge.
        /// </summary>
        private static IEnumerable<Motion> PostedMoves(PostContour contour)
        {
            if (contour.LeadIn != null)
                yield return contour.LeadIn;
            foreach (var motion in contour.LeadInExtra)
                yield return motion;
            for (var i = 0; i < contour.Cuts.Count; i++)
            {
                if (!contour.HeadLocks.LastOrDefault(change => change.Before <= i).Lock)
                    yield return contour.Cuts[i];
            }
        }

        /// <summary>
        /// One cutting move. An arc whose rounded words would make another arc is written as a
        /// line when it is a sliver, and ending exactly where it starts when it is a full circle.
        /// </summary>
        private static void WriteMotion(Motion motion, Vector start, TextWriter w)
        {
            var end = Round(motion.EndPoint);
            var postedStart = Round(start);
            if (motion is ArcMove arc)
            {
                var toCenter = Round(arc.CenterPoint - start);
                var posted = new ArcMove(end, postedStart + toCenter, arc.Rotation);
                var survives = arc.SurvivesRounding(start, posted, postedStart);
                if (survives || arc.SweepFrom(start) > System.Math.PI)
                {
                    var code = arc.Rotation == RotationType.CW ? "G02" : "G03";
                    // I and J run from the arc's start whatever G90 says (I-12).
                    Line(w, $"{code}{Point(survives ? end : postedStart)}I{Coordinate(toCenter.X)}J{Coordinate(toCenter.Y)}");
                    return;
                }
            }
            if (end.DistanceTo(postedStart) > 0)
                Line(w, $"G01{Point(end)}");
        }
    }
}
