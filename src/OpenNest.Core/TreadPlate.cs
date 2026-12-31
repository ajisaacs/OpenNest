using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Symmetry;

namespace OpenNest
{
    /// <summary>
    /// What tread plate (floor, diamond or checker plate) asks of a nest: which materials are
    /// tread plate, and how a drawing's notes say which side the tread is on. See
    /// docs/tread-plate.md.
    /// </summary>
    public static class TreadPlate
    {
        private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        private static readonly Regex MaterialName = new(
            @"\btread|\b(floor|diamond|check(er|ered)?)[\s-]*(plate|plt|pl)\b", Options);

        // "TREAD SIDE UP/DOWN" names no side.
        private static readonly Regex SideNote = new(
            @"\btread(\s+plate)?(\s+side)?[\s:-]+(?<side>up|down|dn)\b(?!\s*(/|or\b))", Options);

        /// <summary>Whether the material's name or grade says it is tread plate.</summary>
        public static bool IsTreadPlate(Material material) =>
            material != null
            && (MaterialName.IsMatch(material.Name ?? "") || MaterialName.IsMatch(material.Grade ?? ""));

        /// <summary>
        /// The side the notes put the tread on; not set when none does, or when they disagree.
        /// </summary>
        public static TreadSide ReadNotes(IEnumerable<string> notes)
        {
            var sides = notes
                .Where(note => note != null)
                .SelectMany(note => SideNote.Matches(note))
                .Select(match => SideOf(match.Groups["side"].Value))
                .Distinct()
                .ToList();
            return sides.Count == 1 ? sides[0] : TreadSide.NotSet;
        }

        /// <summary>The side the tread is on once the part is turned over.</summary>
        public static TreadSide Flipped(TreadSide side) => side switch
        {
            TreadSide.Up => TreadSide.Down,
            TreadSide.Down => TreadSide.Up,
            _ => TreadSide.NotSet,
        };

        /// <summary>
        /// <paramref name="note"/> with any side it puts the tread on swapped, as it reads once the
        /// part is turned over.
        /// </summary>
        public static string TurnNoteOver(string note) =>
            note == null
                ? null
                : SideNote.Replace(note, match =>
                {
                    var side = match.Groups["side"];
                    var turned = Flipped(SideOf(side.Value)) == TreadSide.Up ? "UP" : "DOWN";
                    if (side.Value == side.Value.ToLowerInvariant())
                        turned = turned.ToLowerInvariant();
                    return match.Value[..(side.Index - match.Index)] + turned;
                });

        /// <summary>"TREAD UP" or "TREAD DOWN", as reports and labels print it.</summary>
        public static string Label(TreadSide side) => side switch
        {
            TreadSide.Up => "TREAD UP",
            TreadSide.Down => "TREAD DOWN",
            _ => "TREAD SIDE NOT SET",
        };

        /// <summary>
        /// Whether cutting the drawing with the tread on the other side makes a different part: it
        /// is formed after cutting, etched, or has no line of symmetry.
        /// </summary>
        public static bool SideMatters(Drawing drawing, Units units)
        {
            if (drawing.IsFormed)
                return true;
            if (drawing.Program == null)
                return false;

            var geometry = ConvertProgram.ToGeometry(drawing.Program);
            return geometry.Exists(entity => SpecialLayers.IsMark(entity.Layer))
                || !SymmetryFinder.Find(geometry, null, SymmetryFinder.ToleranceFor(units)).Lines.Any();
        }

        /// <summary>
        /// What a report says of the drawing cut from <paramref name="material"/>: its tread side,
        /// or that it is not set when it matters. Null when there is nothing to say, as for any
        /// material but tread plate.
        /// </summary>
        public static string LabelFor(Material material, Units units, Drawing drawing) =>
            IsTreadPlate(material) && (drawing.TreadSide != TreadSide.NotSet || SideMatters(drawing, units))
                ? Label(drawing.TreadSide)
                : null;

        /// <summary>
        /// How the sheet lies for the parts cut from <paramref name="plate"/>, as reports and the
        /// plate view say it; null when there is nothing to say. Parts that come out the same
        /// either way up follow the others.
        /// </summary>
        public static string LabelFor(Material material, Units units, Plate plate) =>
            LabelFor(material, plate, drawing => SideMatters(drawing, units));

        /// <summary>
        /// <see cref="LabelFor(Material, Units, Plate)"/> with the answers of
        /// <see cref="SideMatters"/> supplied, for a view that remembers them between repaints.
        /// </summary>
        public static string LabelFor(Material material, Plate plate, Func<Drawing, bool> sideMatters)
        {
            if (!IsTreadPlate(material))
                return null;

            var drawings = DrawingsCutFrom(plate);
            var sides = drawings
                .Where(sideMatters)
                .Select(drawing => drawing.TreadSide)
                .ToHashSet();
            if (sides.Contains(TreadSide.Up) && sides.Contains(TreadSide.Down))
                return MixedLabel;
            if (sides.Contains(TreadSide.NotSet))
                return Label(TreadSide.NotSet);
            if (sides.Count == 1)
                return Label(sides.Single());

            var noted = drawings
                .Select(drawing => drawing.TreadSide)
                .Where(side => side != TreadSide.NotSet)
                .Distinct()
                .ToList();
            return noted.Count == 1 ? Label(noted[0]) : null;
        }

        /// <summary>The label of a sheet whose parts need the tread on both sides.</summary>
        public const string MixedLabel = "TREAD SIDES MIXED";

        /// <summary>The drawings the plate's sheet is cut into, each once.</summary>
        internal static IReadOnlyList<Drawing> DrawingsCutFrom(Plate plate) =>
            plate.CutParts
                .Select(part => part?.BaseDrawing)
                .Where(drawing => drawing is { IsCutOff: false })
                .Distinct<Drawing>(ReferenceEqualityComparer.Instance)
                .ToList();

        private static TreadSide SideOf(string word) =>
            word.StartsWith("u", StringComparison.OrdinalIgnoreCase) ? TreadSide.Up : TreadSide.Down;
    }
}
