using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Symmetry
{
    /// <summary>
    /// A line the cut geometry mirrors across, drawn a little past the part at both ends.
    /// <paramref name="MatchesBends"/> says whether the bend lines mirror across it too.
    /// </summary>
    public sealed record SymmetryLine(Line Line, bool MatchesBends);

    /// <summary>What <see cref="SymmetryFinder"/> found on a part.</summary>
    /// <param name="Lines">The lines of symmetry; for a round part, two of them.</param>
    /// <param name="IsRound">Every line through the center is a line of symmetry.</param>
    public sealed record PartSymmetry(IReadOnlyList<SymmetryLine> Lines, bool IsRound)
    {
        public static readonly PartSymmetry None = new([], false);

        /// <summary>The result in a few words, for the user.</summary>
        public string Summary => Shape + BendNote;

        private string Shape
        {
            get
            {
                if (IsRound)
                    return "Round: symmetric about any line through its center";
                return Lines.Count switch
                {
                    0 => "No line of symmetry",
                    1 => "1 line of symmetry",
                    _ => $"{Lines.Count} lines of symmetry",
                };
            }
        }

        private string BendNote
        {
            get
            {
                var matching = Lines.Count(line => line.MatchesBends);
                if (matching == Lines.Count)
                    return "";
                if (matching == 0)
                    return ", but the bends don't match";
                return $", but the bends match only {matching}";
            }
        }
    }
}
