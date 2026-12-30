using System;
using System.Collections.Generic;

namespace OpenNest.CNC
{
    /// <summary>
    /// The head-height lock around a cut-off's overcut past the nominal far sheet edge. Stock can
    /// arrive wider than nominal, so a cut-off overcuts past the far edge to cut the oversize off;
    /// past the real edge there is no material to sense, so the head height is locked first. A
    /// cut-off program marks the locked stretch with a <see cref="Lock"/> comment and ends it with an
    /// <see cref="Unlock"/> comment; a rapid between them keeps the head locked and is not a head
    /// raise. Posts write each marker as their machine's lock or unlock code. A post with no code
    /// configured leaves the locked overcut out instead, so the cut stops at the nominal far edge
    /// (never past it unlocked). A segment started at the far edge cannot be shortened that way: a
    /// post that <see cref="IPostVerificationSupport.ReversesFarEdgeStarts"/> cuts it toward that
    /// edge where it can, and any other post refuses it.
    /// See docs/automatic-scrap-cutoffs.md.
    /// </summary>
    public static class HeadHeightLock
    {
        /// <summary>The comment before the first motion made with the head height locked.</summary>
        public const string Lock = "HEAD HEIGHT LOCK";

        /// <summary>The comment after the last motion made with the head height locked.</summary>
        public const string Unlock = "HEAD HEIGHT UNLOCK";

        public static bool IsLock(ICode code) => code is Comment { Value: Lock };

        public static bool IsUnlock(ICode code) => code is Comment { Value: Unlock };

        /// <summary>Whether <paramref name="program"/>'s own codes hold a lock marker.</summary>
        public static bool IsMarked(Program program)
        {
            if (program?.Codes == null)
                return false;
            foreach (var code in program.Codes)
                if (IsLock(code))
                    return true;
            return false;
        }

        /// <summary>
        /// For each of <paramref name="codes"/>, whether the head height is locked while it runs: the
        /// codes after a lock marker up to its unlock marker. Markers must alternate, starting with a
        /// lock and ending unlocked; anything else is a malformed program (<see cref="ArgumentException"/>),
        /// since a post that lost track of the lock could cut off the sheet unlocked or never unlock.
        /// </summary>
        public static bool[] LockedMask(IReadOnlyList<ICode> codes)
        {
            ArgumentNullException.ThrowIfNull(codes);
            var mask = new bool[codes.Count];
            var locked = false;
            for (var i = 0; i < codes.Count; i++)
            {
                if (IsLock(codes[i]))
                {
                    if (locked)
                        throw new ArgumentException("A head-height lock is set twice without an unlock.");
                    locked = true;
                }
                else if (IsUnlock(codes[i]))
                {
                    if (!locked)
                        throw new ArgumentException("A head-height unlock has no lock before it.");
                    locked = false;
                }
                else
                    mask[i] = locked;
            }
            if (locked)
                throw new ArgumentException("A head-height lock is never released.");
            return mask;
        }

        /// <summary>
        /// Whether a post without lock codes can still write <paramref name="program"/> by leaving out
        /// its locked stretch: the cut then stops at the nominal far edge. That holds only when the
        /// locked stretch is the cut-only overcut leg. A segment started at the far edge rapids inside
        /// its lock, and without the lock the head would start there unlocked, so it cannot be skipped.
        /// A malformed program cannot be skipped either.
        /// </summary>
        public static bool CanSkipLockedLeg(Program program)
        {
            if (program?.Codes == null)
                return false;
            try
            {
                var mask = LockedMask(program.Codes);
                for (var i = 0; i < mask.Length; i++)
                    if (mask[i] && program.Codes[i] is RapidMove)
                        return false;
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Refuses a nest a post cannot write, before any output is created: a cut-off's lock markers
        /// must be well formed. With lock codes the post writes them. Without, it leaves the locked
        /// overcut out (the cut stops at the nominal far edge; pre-post verification warns), which a
        /// segment started at the far edge does not allow. A post that cuts such a segment the other way
        /// (<see cref="IPostVerificationSupport.ReversesFarEdgeStarts"/>) passes
        /// <paramref name="reversesFarEdgeStarts"/>, and only what it cannot reverse is refused.
        /// </summary>
        public static void EnsurePostable(Nest nest, bool hasCodes, string postName,
            bool reversesFarEdgeStarts = false) =>
            PostMarkers.EnsurePostable(nest, true, IsMarked,
                program =>
                {
                    var mask = LockedMask(program.Codes);
                    if (hasCodes || reversesFarEdgeStarts && CutOffs.CutOff.CanCutTowardFarEdge(program))
                        return;
                    for (var i = 0; i < mask.Length; i++)
                        if (mask[i] && program.Codes[i] is RapidMove)
                            throw new ArgumentException(
                                "it starts its cut at the far sheet edge with the head height locked, but the "
                                + $"{postName} post has no head-height lock and unlock codes. Enter them in "
                                + $"\"Head height lock\" and \"Head height unlock\" in the {postName} post "
                                + "settings, or plan the cut-off again so it is cut toward the far edge.");
                },
                name => name);
    }
}
