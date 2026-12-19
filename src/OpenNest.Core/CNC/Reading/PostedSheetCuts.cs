using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.CNC.Reading;

/// <summary>
/// The parts a rebuilt nest holds for a program's own sheet cuts (<see cref="PostedNestBuildResult.SheetCuts"/>):
/// cut-offs and other cuts that belong to no part, kept as locked parts with no material.
/// Plan Cutting plans only parts with material, so a front end that plans a rebuilt nest sets them
/// aside first (<see cref="SetAside"/>) and puts them back after (<see cref="PutBack"/>): cut after
/// every part, in the program's order, with a head raise before each of their rapids, because
/// nothing planned the rapids to them.
/// </summary>
public sealed class PostedSheetCuts
{
    private readonly List<(Plate Plate, Part Part)> aside;

    private PostedSheetCuts(List<(Plate Plate, Part Part)> aside, bool moved)
    {
        this.aside = aside;
        Moved = moved;
    }

    /// <summary>How many sheet-cut parts are set aside.</summary>
    public int Count => aside.Count;

    /// <summary>
    /// True when the program cut some sheet cuts before a part, so putting them back after every
    /// part moves them later in the cut order.
    /// </summary>
    public bool Moved { get; }

    /// <summary>Takes the sheet-cut parts of <paramref name="built"/> off <paramref name="plates"/>.</summary>
    public static PostedSheetCuts SetAside(PostedNestBuildResult built, IEnumerable<Plate> plates)
    {
        ArgumentNullException.ThrowIfNull(built);
        ArgumentNullException.ThrowIfNull(plates);
        bool IsSheetCut(Part part) => part != null && built.SheetCuts.Contains(part);

        var aside = new List<(Plate, Part)>();
        var moved = false;
        foreach (var plate in plates.Where(plate => plate != null))
        {
            var parts = plate.Parts.ToList();
            var first = parts.FindIndex(IsSheetCut);
            if (first < 0)
                continue;
            moved |= parts.Skip(first).Any(part => !IsSheetCut(part));
            foreach (var part in parts.Where(IsSheetCut))
            {
                plate.Parts.Remove(part);
                aside.Add((plate, part));
            }
        }
        return new PostedSheetCuts(aside, moved);
    }

    /// <summary>
    /// Puts the parts back after every part on their plates, in the program's order. With
    /// <paramref name="markHeadRaises"/>, every rapid in them is marked to raise the head first
    /// (<see cref="HeadRaise"/>): the parts around them were planned anew, so the program's own
    /// raises no longer say which rapids cross cut parts. Putting back twice does nothing.
    /// </summary>
    public void PutBack(bool markHeadRaises)
    {
        foreach (var (plate, part) in aside)
        {
            if (markHeadRaises)
                MarkHeadRaises(part);
            plate.Parts.Add(part);
        }
        aside.Clear();
    }

    private static void MarkHeadRaises(Part part)
    {
        var program = (Program)part.Program.Clone();
        var codes = program.Codes;
        for (var i = codes.Count - 1; i >= 0; i--)
            if (codes[i] is RapidMove && (i == 0 || !HeadRaise.IsMarker(codes[i - 1])))
                codes.Insert(i, new Comment(HeadRaise.Marker));
        part.RestoreLeadInProgram(program, locked: true);
    }
}
