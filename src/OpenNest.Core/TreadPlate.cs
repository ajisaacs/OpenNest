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
            @"(?<!\b(no|non|not)[\s_-]*)(?<![a-z])tread(?!stone)"
                + @"|(?<![a-z])(floor|flr|diamond|che(ck|qu)(er|ered)?|chkd)[\s_-]*(plates?|plt|pl)(?![a-z])"
                + @"|\bcheckered\b|\bA-?786\b",
            Options);

        // The words after a side that take it back: "UP OR DOWN", "UP & DOWN" name no side. A second
        // "TREAD SIDE DOWN" is left to be read as well, so that the two disagree.
        private const string OtherSide =
            @"(?!\s*\)?\s*(/|,|&|\+|-|or\b|and\b)\s*(side\s+)?(up|down|dn)\b)";

        // "TREAD SIDE UP" may run over lines and take a mark or IS before the side. Without SIDE,
        // "TREAD UP" must be on one line and have no number after it, as a bend note has. An angle
        // after either is a bend's. "NOT TO SCALE" takes nothing back.
        private static readonly Regex SideNote = new(
            @"(?<!\b(not|never|don['’]t)\b(?!\s+(to\s+)?scale\b)[^.,;\n]{0,30})(?<!\bstair\s+)\btread([\s-]*plate)?"
                + @"([\s-]+side(\s+is)?[\s:,(-]+(?<side>up|down|dn)\b"
                + @"|[ \t]*[:-]?[ \t]*\b(?<side>up|down|dn)\b(?![ \t]*(r[ \t]*)?\.?\d))"
                + @"(?![ \t]*\d+(\.\d+)?[ \t]*(°|deg))"
                + OtherSide,
            Options);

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
        /// Whether a drawing of <paramref name="nest"/> is cut from tread plate: the nest's material
        /// decides, or the drawing's own when the nest has none.
        /// </summary>
        public static bool IsTreadPlate(Nest nest, Drawing drawing) =>
            IsTreadPlate(IsBlank(nest.Material) ? drawing.Material : nest.Material);

        private static bool IsBlank(Material material) =>
            string.IsNullOrWhiteSpace(material?.Name) && string.IsNullOrWhiteSpace(material?.Grade);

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
            if (geometry.Exists(entity => SpecialLayers.IsMark(entity.Layer)))
                return true;

            var cut = geometry
                .Where(entity => entity.Layer != SpecialLayers.Leadin && entity.Layer != SpecialLayers.Leadout)
                .Where(EntityRoles.CanOutline)
                .ToList();
            return cut.Count > 0
                && SymmetryFinder.Find(cut, null, SymmetryFinder.ToleranceFor(units)).Lines.Count == 0;
        }

        /// <summary>
        /// What a report says of the nest's drawing: its tread side, or that it is not set when it
        /// matters. Null when there is nothing to say, as for any material but tread plate.
        /// </summary>
        public static string LabelFor(Nest nest, Drawing drawing) =>
            IsTreadPlate(nest, drawing)
            && (drawing.TreadSide != TreadSide.NotSet || SideMatters(drawing, nest.Units))
                ? Label(drawing.TreadSide)
                : null;

        /// <summary>
        /// How the sheet lies for the parts cut from <paramref name="plate"/>, as reports and the
        /// plate view say it; null when there is nothing to say. Parts that come out the same
        /// either way up follow the others. <paramref name="sideMatters"/> answers
        /// <see cref="SideMatters"/>, which is slow on a dense outline, so callers remember it.
        /// </summary>
        public static string LabelFor(Nest nest, Plate plate, Func<Drawing, bool> sideMatters)
        {
            var drawings = DrawingsCutFrom(nest, plate);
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

        /// <summary><see cref="SideMatters"/> looked up once for each drawing.</summary>
        public static Func<Drawing, bool> RememberSideMatters(Units units)
        {
            var answers = new Dictionary<Drawing, bool>(ReferenceEqualityComparer.Instance);
            return drawing =>
            {
                if (!answers.TryGetValue(drawing, out var matters))
                    answers[drawing] = matters = SideMatters(drawing, units);
                return matters;
            };
        }

        /// <summary>The label of a sheet whose parts need the tread on both sides.</summary>
        public const string MixedLabel = "TREAD SIDES MIXED";

        /// <summary>The tread plate drawings the plate's sheet is cut into, each once.</summary>
        internal static IReadOnlyList<Drawing> DrawingsCutFrom(Nest nest, Plate plate) =>
            DrawingsOn(plate).Where(drawing => IsTreadPlate(nest, drawing)).ToList();

        /// <summary>
        /// The plate's drawings that name a tread side though they are not cut from tread plate,
        /// each once.
        /// </summary>
        internal static IReadOnlyList<Drawing> SidesWithoutTreadPlate(Nest nest, Plate plate) =>
            DrawingsOn(plate)
                .Where(drawing => drawing.TreadSide != TreadSide.NotSet && !IsTreadPlate(nest, drawing))
                .ToList();

        private static IEnumerable<Drawing> DrawingsOn(Plate plate) =>
            plate.CutParts
                .Select(part => part?.BaseDrawing)
                .Where(drawing => drawing is { IsCutOff: false })
                .Distinct<Drawing>(ReferenceEqualityComparer.Instance);

        private static TreadSide SideOf(string word) =>
            word.StartsWith("u", StringComparison.OrdinalIgnoreCase) ? TreadSide.Up : TreadSide.Down;
    }
}
