using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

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

        private static TreadSide SideOf(string word) =>
            word.StartsWith("u", System.StringComparison.OrdinalIgnoreCase) ? TreadSide.Up : TreadSide.Down;
    }
}
