namespace OpenNest;

/// <summary>
/// Optional post contract for nest-level rapid verification. Opt in only when the
/// post preserves Plate.Parts order and each placed Program's contour order and
/// pierce positions. This does not certify retract height, parking or controller macros.
/// Unknown/reordering posts still get nest diagnostics, but require acknowledgment
/// that their final rapid sequence has not been verified.
/// </summary>
public interface IPostVerificationSupport
{
    /// <summary>True when the post preserves the placed order for every nest.</summary>
    bool PreservesPlacedProgramOrder { get; }

    /// <summary>
    /// Why posting <paramref name="nest"/> with the current settings would not move in the
    /// placed order, or null when it would. A post whose order depends on the nest or its
    /// settings overrides this; it must return null only when the posted motion sequence
    /// provably equals the placed one, less the etch marks when <see cref="LeavesOutMarks"/>.
    /// </summary>
    string PlacedProgramOrderChange(Nest nest) =>
        PreservesPlacedProgramOrder ? null : "does not declare that it preserves placed part/contour order and pierce positions";

    /// <summary>
    /// True when the post, as set, writes no etch marks, so the head travels straight from the contour
    /// before one to the contour after it. Pre-post verification then checks those joined rapids. The
    /// post must raise the head for one when any rapid it replaces is marked for it
    /// (<see cref="CNC.HeadRaise"/>).
    /// </summary>
    bool LeavesOutMarks => false;

    /// <summary>
    /// True when the post, as set, etches the drops' grain marks before anything is cut
    /// (<see cref="Labels.GrainMarks.PostPart"/>, docs/grain-marks.md). Pre-post verification then
    /// starts each plate's route with them.
    /// </summary>
    bool WritesGrainMarks => false;

    /// <summary>
    /// False when the post has no head-height lock and unlock codes, so it leaves a cut-off's locked
    /// overcut out and the cut stops at the nominal far edge. Pre-post verification then warns.
    /// </summary>
    bool WritesHeadHeightLock => true;

    /// <summary>
    /// True when the post, having no lock codes, cuts a cut-off segment planned from the far sheet edge
    /// the other way, toward that edge, instead of refusing it. Only for a machine that lifts the head
    /// after every cut, since the rapids to and from the segment are then not the planned ones.
    /// </summary>
    bool ReversesFarEdgeStarts => false;
}
