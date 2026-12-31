using System.Runtime.CompilerServices;

namespace OpenNest.Desktop.Rendering;

/// <summary>
/// The plate view's tread side label (<see cref="TreadPlate.LabelFor(Nest, Plate, System.Func{Drawing, bool})"/>).
/// Looking for a line of symmetry can take a quarter second on a dense outline, too long for every
/// repaint, so each drawing's answer is kept until its program changes.
/// </summary>
public sealed class TreadSideLabel
{
    private sealed record Answer(CNC.Program Program, int CodeCount, bool IsFormed, Units Units, bool SideMatters);

    private readonly ConditionalWeakTable<Drawing, Answer> answers = new();

    /// <summary>The label for <paramref name="plate"/> of <paramref name="nest"/>, or null for none.</summary>
    public string For(Nest nest, Plate plate) =>
        nest == null || plate == null
            ? null
            : TreadPlate.LabelFor(nest, plate, drawing => SideMatters(drawing, nest.Units));

    private bool SideMatters(Drawing drawing, Units units)
    {
        var codeCount = drawing.Program?.Codes.Count ?? 0;
        if (answers.TryGetValue(drawing, out var known)
            && ReferenceEquals(known.Program, drawing.Program)
            && known.CodeCount == codeCount
            && known.IsFormed == drawing.IsFormed
            && known.Units == units)
            return known.SideMatters;

        var answer = new Answer(drawing.Program, codeCount, drawing.IsFormed, units,
            TreadPlate.SideMatters(drawing, units));
        answers.AddOrUpdate(drawing, answer);
        return answer.SideMatters;
    }
}
