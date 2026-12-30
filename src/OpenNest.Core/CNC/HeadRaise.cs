using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.CNC
{
    /// <summary>
    /// A rapid the head must make raised because it passes over parts already cut, which may have
    /// tipped. Plan Cutting marks such a rapid only when no route avoids the crossing, and it
    /// marks the rapid out of a cutout's slug after its lead-out when it leaves that cutout once
    /// (see docs/cutting-planner.md): a
    /// <see cref="Marker"/> comment immediately before the <see cref="RapidMove"/>, or before the
    /// <see cref="SubProgramCall"/> whose arrival rapid it is, since a sub-program may be shared and
    /// is never marked itself. Plan Cutting also marks every rapid it chooses that is longer than
    /// <see cref="CuttingStrategy.CuttingParameters.LongRapidRaiseDistance"/> with the
    /// <see cref="SafetyMarker"/>, which asks for the machine's safety raise over warped plate.
    /// Rapid checks accept a crossing on a marked rapid. Posts write their machine's head raise
    /// before every marked rapid (or nothing, when the machine lifts the head after every cut), and
    /// refuse to post a marked program when it has none, since the rapid is unsafe head down.
    /// See docs/cutting-planner.md.
    /// </summary>
    public static class HeadRaise
    {
        /// <summary>The comment immediately before a rapid made with the head raised.</summary>
        public const string Marker = "HEAD RAISE";

        /// <summary>
        /// The comment immediately before a rapid Plan Cutting found longer than
        /// <see cref="CuttingStrategy.CuttingParameters.LongRapidRaiseDistance"/>: a head raise
        /// like <see cref="Marker"/>, for which a post writes its safety raise when it has one.
        /// </summary>
        public const string SafetyMarker = "SAFETY HEAD RAISE";

        /// <summary>Whether <paramref name="code"/> marks the next rapid as raised, either kind.</summary>
        public static bool IsMarker(ICode code) => code is Comment { Value: Marker or SafetyMarker };

        /// <summary>Whether <paramref name="code"/> marks the next rapid for the safety raise.</summary>
        public static bool IsSafetyMarker(ICode code) => code is Comment { Value: SafetyMarker };

        /// <summary>Whether <paramref name="program"/>'s own codes hold a marker.</summary>
        public static bool IsMarked(Program program)
        {
            if (program?.Codes == null)
                return false;
            foreach (var code in program.Codes)
                if (IsMarker(code))
                    return true;
            return false;
        }

        /// <summary>
        /// For each of <paramref name="codes"/>, whether it is a rapid made with the head raised, or a
        /// sub-program call whose arrival rapid is. A marker must be followed directly by a rapid or
        /// a call; anything else is a malformed program (<see cref="ArgumentException"/>), since a
        /// post could raise before the wrong move.
        /// </summary>
        public static bool[] RaisedMask(IReadOnlyList<ICode> codes)
        {
            ArgumentNullException.ThrowIfNull(codes);
            var mask = new bool[codes.Count];
            for (var i = 0; i < codes.Count; i++)
            {
                if (!IsMarker(codes[i]))
                    continue;
                if (i + 1 >= codes.Count || codes[i + 1] is not (RapidMove or SubProgramCall))
                    throw new ArgumentException("A head-raise marker is not followed by a rapid.");
                mask[i + 1] = true;
            }
            return mask;
        }

        /// <summary>
        /// A copy of <paramref name="program"/> with a marker before each of its own codes at
        /// <paramref name="rapids"/>, which must be rapids or sub-program calls not marked already.
        /// </summary>
        public static Program Mark(Program program, IReadOnlyCollection<int> rapids)
        {
            ArgumentNullException.ThrowIfNull(program);
            ArgumentNullException.ThrowIfNull(rapids);
            var marked = RaisedMask(program.Codes);
            var copy = (Program)program.Clone();
            for (var i = copy.Codes.Count - 1; i >= 0; i--)
            {
                if (!rapids.Contains(i))
                    continue;
                if (copy.Codes[i] is not (RapidMove or SubProgramCall) || marked[i])
                    throw new ArgumentException("Only an unmarked rapid or sub-program call can be marked for a head raise.");
                copy.Codes.Insert(i, new Comment(Marker));
            }
            return copy;
        }

        /// <summary>
        /// A copy of <paramref name="program"/> with each of its own codes at <paramref name="rapids"/>,
        /// which must be rapids or sub-program calls, marked for the safety raise: an existing
        /// <see cref="Marker"/> before one becomes a <see cref="SafetyMarker"/>, and an unmarked one
        /// gets a <see cref="SafetyMarker"/>.
        /// </summary>
        public static Program MarkSafety(Program program, IReadOnlyCollection<int> rapids)
        {
            ArgumentNullException.ThrowIfNull(program);
            ArgumentNullException.ThrowIfNull(rapids);
            var marked = RaisedMask(program.Codes);
            var copy = (Program)program.Clone();
            for (var i = copy.Codes.Count - 1; i >= 0; i--)
            {
                if (!rapids.Contains(i))
                    continue;
                if (copy.Codes[i] is not (RapidMove or SubProgramCall))
                    throw new ArgumentException("Only a rapid or sub-program call can be marked for a head raise.");
                if (!marked[i])
                    copy.Codes.Insert(i, new Comment(SafetyMarker));
                else if (!IsSafetyMarker(copy.Codes[i - 1]))
                    copy.Codes[i - 1] = new Comment(SafetyMarker);
            }
            return copy;
        }

        /// <summary>A copy of <paramref name="program"/> without the markers among its own codes.</summary>
        public static Program Unmarked(Program program)
        {
            ArgumentNullException.ThrowIfNull(program);
            var copy = (Program)program.Clone();
            copy.Codes.RemoveAll(IsMarker);
            return copy;
        }

        /// <summary>
        /// Refuses a nest a post cannot write, before any output is created: a marked rapid needs
        /// the post's head-raise code, and its markers must be well formed.
        /// </summary>
        public static void EnsurePostable(Nest nest, bool hasCode, string postName) =>
            PostMarkers.EnsurePostable(nest, hasCode, IsMarked, program => RaisedMask(program.Codes),
                name => $"{name} has rapids Plan Cutting marked to raise the head (over parts already cut, or "
                    + "longer than the safety raise distance), but "
                    + $"the {postName} post has no head-raise code. Enter it in \"Head raise\" in "
                    + $"the {postName} post settings.");
    }
}
