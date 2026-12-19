using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CNC.Reading;

/// <summary>
/// Rebuilds a nest from a posted program, whichever reader read it. Each placed part gets a
/// drawing of its clean cut paths (shared with every copy of the same shape) and, as its saved
/// cutting program, the program's own pierces, lead-ins, cuts and lead-outs, so posting the
/// nest again makes the same cuts in the same order. Plan Cutting's stamp is never set: the
/// plates are not planned by OpenNest.
///
/// A cut made on the beam centerline with no compensation (<see cref="PostedCutKind.Open"/>:
/// a cut-off, a shared common-line cut, a slit) is kept on the <see cref="LayerType.CommonLine"/>
/// layer, which posts it uncompensated. In a part it stays in that part's program, out of its
/// drawing. Cuts that belong to no part (<see cref="PostedPart.IsSheetCuts"/>) become their own
/// part, of their own drawing, with that program locked: they are the program's own sheet cuts,
/// not OpenNest cut-offs, so nothing regenerates or moves them.
/// </summary>
public static class PostedNestBuilder
{
    /// <summary>
    /// Builds the nest. Never throws on odd input: what cannot be built is left out with a
    /// warning in <see cref="PostedNestBuildResult.Warnings"/>.
    /// </summary>
    public static PostedNestBuildResult Build(PostedProgram program, PostedNestBuildOptions options = null)
    {
        options ??= new PostedNestBuildOptions();
        var warnings = new List<PostedProgramWarning>();
        var sources = new Dictionary<Part, PostedPart>(ReferenceEqualityComparer.Instance);
        var sheetCutParts = new HashSet<Part>(ReferenceEqualityComparer.Instance);

        if (program == null)
        {
            warnings.Add(new PostedProgramWarning(0, "There is no program to build a nest from."));
            return new PostedNestBuildResult(new Nest(), warnings, sources, sheetCutParts);
        }

        var nest = new Nest(NestName(program))
        {
            Units = program.Units,
            Thickness = double.IsFinite(program.Thickness) && program.Thickness > 0 ? program.Thickness : 0,
            Material = new Material(MaterialName(program)),
            AssistGas = program.AssistGas?.Trim() ?? "",
        };

        var tolerance = options.ToleranceFor(program.Units);
        var library = new DrawingLibrary(program, tolerance);
        var uncompensatedWarned = false;

        for (var s = 0; s < program.Sheets.Count; s++)
        {
            var sheet = program.Sheets[s];
            if (sheet == null)
                continue;

            var sheetNumber = s + 1;
            // Quantity first: parts added later count it as their nested quantity.
            var plate = new Plate(Finite(sheet.Width), Finite(sheet.Length)) { Quantity = System.Math.Max(1, sheet.Quantity) };
            nest.Plates.Add(plate);
            if (!(plate.Size.Width > 0 && plate.Size.Length > 0))
                warnings.Add(new PostedProgramWarning(sheet.FirstLine,
                    $"Sheet {sheetNumber}: the program gives no sheet size; the plate is {plate.Size.Length} x {plate.Size.Width}."));

            var groups = GroupParts(sheet, sheetNumber, warnings, out var locked);
            if (locked > 0)
                warnings.Add(new PostedProgramWarning(sheet.FirstLine,
                    $"Sheet {sheetNumber}: left out {locked} cut(s) made with the head height locked (a cut-off's "
                    + "overcut past the far sheet edge): the rebuilt nest cannot lock the head height, and would "
                    + "cut them unlocked."));

            foreach (var group in groups)
            {
                if (group.Cuts.Count == 0)
                    continue; // every cut was left out above

                // A part of nothing but open cuts has no shape to draw: its cuts are sheet cuts.
                if (group.Source.IsSheetCuts || group.OnlyOpenCuts)
                {
                    if (library.PlaceSheetCuts(group.Source, group.Cuts, options.MarkHeadRaises, sheetNumber) is { } sheetCut)
                    {
                        plate.Parts.Add(sheetCut);
                        sources[sheetCut] = group.Source;
                        sheetCutParts.Add(sheetCut);
                        sheetCut.BaseDrawing.Quantity.Required += plate.Quantity;
                    }
                    else
                        warnings.Add(new PostedProgramWarning(group.FirstLine,
                            $"Sheet {sheetNumber}: cuts that belong to no part, from line {group.FirstLine}, have no "
                            + "cut moves; left out."));
                    continue;
                }

                var shape = ShapeOf(group.Cuts, tolerance);
                if (shape.Contours.Count == 0)
                {
                    if (!group.OnlyOpenCuts)
                        warnings.Add(new PostedProgramWarning(group.FirstLine,
                            $"Sheet {sheetNumber}, {Describe(group.Source)}: has no cut or etch moves; left out."));
                    continue;
                }

                if (!uncompensatedWarned
                    && shape.Contours.FirstOrDefault(contour => !contour.IsMark && contour.Closed
                        && contour.Cut.Compensation == PostedCompensation.None) is { } uncompensated)
                {
                    uncompensatedWarned = true;
                    warnings.Add(new PostedProgramWarning(uncompensated.Cut.FirstLine,
                        "Some closed cuts are made without kerf compensation, so their paths may already be "
                        + "offset for the kerf: the drawings may be a kerf's width off the true part size."));
                }

                var (drawing, quarterTurns, location) = library.Place(group.Source.Name, shape);
                var part = new Part(drawing);
                if (quarterTurns != 0)
                    part.Rotate(quarterTurns * Angle.HalfPI);
                part.Offset(location);

                if (!part.RestoreLeadInProgram(PartProgram(group.Cuts, location, options.MarkHeadRaises), locked: false))
                {
                    warnings.Add(new PostedProgramWarning(group.FirstLine,
                        $"Sheet {sheetNumber}, {Describe(group.Source)}: its cuts could not be installed; left out."));
                    continue;
                }

                plate.Parts.Add(part);
                sources[part] = group.Source;
                drawing.Quantity.Required += plate.Quantity;
            }
        }

        foreach (var drawing in library.Drawings)
            nest.Drawings.Add(drawing);

        return new PostedNestBuildResult(nest, warnings, sources, sheetCutParts);
    }

    private static double Finite(double value) => double.IsFinite(value) && value > 0 ? value : 0;

    private static string NestName(PostedProgram program)
    {
        if (!string.IsNullOrWhiteSpace(program.Name))
            return program.Name.Trim();
        try
        {
            return Path.GetFileNameWithoutExtension(program.SourceName ?? "") ?? "";
        }
        catch (ArgumentException)
        {
            return program.SourceName ?? "";
        }
    }

    private static string MaterialName(PostedProgram program) =>
        !string.IsNullOrWhiteSpace(program.MaterialName) ? program.MaterialName.Trim()
            : program.MaterialCode?.Trim() ?? "";

    private static string Describe(PostedPart part)
    {
        var number = part.Number > 0 ? $"part {part.Number}" : "a part";
        return string.IsNullOrWhiteSpace(part.Name) ? number : $"{number} ('{part.Name.Trim()}')";
    }

    /// <summary>One placed part's cuts: a posted part, with any later run of the same part's cuts.</summary>
    private sealed class PartGroup
    {
        public PartGroup(PostedPart source) => Source = source;

        public PostedPart Source { get; }

        public List<PostedCut> Cuts { get; } = new();

        public bool OnlyOpenCuts { get; set; } = true;

        public bool Split { get; set; }

        public int FirstLine => Cuts.Count > 0 ? Cuts[0].FirstLine : 0;
    }

    /// <summary>
    /// The sheet's parts in cut order, sheet cuts each in their own group where they come. A part
    /// numbered again later (its cuts not together) is placed where it first appears, with all
    /// its cuts, and warned of.
    /// </summary>
    private static List<PartGroup> GroupParts(PostedSheet sheet, int sheetNumber, List<PostedProgramWarning> warnings,
        out int locked)
    {
        locked = 0;
        var groups = new List<PartGroup>();
        var numbered = new Dictionary<(int, string), PartGroup>();
        foreach (var posted in sheet.Parts)
        {
            if (posted == null)
                continue;
            var cuts = posted.Cuts.Where(cut => cut != null).ToList();
            locked += cuts.RemoveAll(cut => cut.HeadHeightLocked);
            if (posted.IsSheetCuts)
            {
                var sheetCuts = new PartGroup(posted) { OnlyOpenCuts = false };
                sheetCuts.Cuts.AddRange(cuts);
                if (sheetCuts.Cuts.Count > 0)
                    groups.Add(sheetCuts);
                continue;
            }

            var key = (posted.Number, (posted.Name ?? "").Trim().ToUpperInvariant());
            if (posted.Number <= 0 || !numbered.TryGetValue(key, out var group))
            {
                group = new PartGroup(posted);
                groups.Add(group);
                if (posted.Number > 0)
                    numbered[key] = group;
            }
            else if (!group.Split)
            {
                group.Split = true;
                warnings.Add(new PostedProgramWarning(cuts.FirstOrDefault()?.FirstLine ?? 0,
                    $"Sheet {sheetNumber}, {Describe(posted)}: its cuts are not together in the program. It is "
                    + "placed where it first appears, so its later cuts move up in the cut order."));
            }

            foreach (var cut in cuts)
            {
                // An open centerline cut stays in the part's program but not in its drawing.
                group.OnlyOpenCuts &= cut.Kind == PostedCutKind.Open;
                group.Cuts.Add(cut);
            }
        }
        return groups;
    }

    /// <summary>The clean paths of <paramref name="cuts"/> in sheet coordinates: cut moves, or etch moves for marks.</summary>
    private static PostedShape ShapeOf(List<PostedCut> cuts, double tolerance)
    {
        var contours = new List<PostedPath>();
        foreach (var cut in cuts.Where(cut => cut.Kind != PostedCutKind.Open))
        {
            var isMark = cut.Kind == PostedCutKind.Mark;
            var layer = isMark ? LayerType.Scribe : LayerType.Cut;
            var segments = new List<PostedSegment>();
            var previous = cut.Pierce;
            foreach (var move in cut.Moves)
            {
                if (move is not (LinearMove or ArcMove))
                    continue;
                var start = previous;
                previous = move.EndPoint;
                if (PostedCut.LayerOf(move) != layer)
                    continue;
                if (move is ArcMove arc)
                    segments.Add(new PostedSegment(start, arc.EndPoint, arc.CenterPoint, arc.Rotation == RotationType.CW));
                else if (start.DistanceTo(move.EndPoint) > 0)
                    segments.Add(new PostedSegment(start, move.EndPoint));
            }

            if (segments.Count > 0)
                contours.Add(new PostedPath(segments, isMark, tolerance) { Cut = cut });
        }
        return new PostedShape(contours);
    }

    /// <summary>
    /// The part's saved cutting program, relative to <paramref name="location"/>: per cut a rapid
    /// to its pierce, then its moves as posted, layers and all, except that an open centerline
    /// cut's cut moves go on the <see cref="LayerType.CommonLine"/> layer, which posts uncompensated.
    /// </summary>
    private static Program PartProgram(List<PostedCut> cuts, Vector location, bool markHeadRaises)
    {
        var program = new Program(Mode.Absolute);
        foreach (var cut in cuts)
        {
            var moves = cut.Moves.Where(move => move is LinearMove or ArcMove).ToList();
            if (moves.Count == 0)
                continue;
            if (markHeadRaises && cut.RaisedBefore)
                program.Codes.Add(new Comment(HeadRaise.Marker));
            program.Codes.Add(new RapidMove(cut.Pierce - location));
            // A post writes an open cut's lead-in as one straight move; any other is cut as part of the line.
            var curvedLead = cut.Kind == PostedCutKind.Open
                && !(cut.MovesOn(LayerType.Leadin).Count() is 0 or 1 && cut.MovesOn(LayerType.Leadin).All(move => move is LinearMove));
            foreach (var move in moves)
            {
                var copy = (Motion)move.Clone();
                copy.Offset(-location);
                if (cut.Kind == PostedCutKind.Open)
                    Centerline(copy, curvedLead);
                program.Codes.Add(copy);
            }
        }
        return program;
    }

    /// <summary>
    /// An open centerline cut's cut move on the common-line layer; lead moves stay as they are,
    /// unless <paramref name="leadsToo"/> (a lead-in a post cannot write as one).
    /// </summary>
    private static void Centerline(Motion move, bool leadsToo = false)
    {
        switch (move)
        {
            case LinearMove line when line.Layer == LayerType.Cut || leadsToo && line.Layer == LayerType.Leadin:
                line.Layer = LayerType.CommonLine;
                break;
            case ArcMove arc when arc.Layer == LayerType.Cut || leadsToo && arc.Layer == LayerType.Leadin:
                arc.Layer = LayerType.CommonLine;
                break;
        }
    }

    /// <summary>
    /// The drawings made so far, by part name. A part shares a drawing with an earlier part of
    /// the same name whose paths match after a turn and a move; otherwise it gets a new one.
    /// </summary>
    private sealed class DrawingLibrary
    {
        private readonly double tolerance;
        private readonly Dictionary<string, List<(Drawing Drawing, PostedShape Shape)>> byName =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase);

        public DrawingLibrary(PostedProgram program, double tolerance)
        {
            this.tolerance = tolerance;
            // Names made up for split or unnamed parts must not take a name the program uses.
            foreach (var sheet in program.Sheets.Where(sheet => sheet != null))
                foreach (var part in sheet.Parts.Where(part => part != null && !string.IsNullOrWhiteSpace(part.Name)))
                    taken.Add(part.Name.Trim());
        }

        public List<Drawing> Drawings { get; } = new();

        /// <summary>The drawing for a part of <paramref name="name"/> placed as <paramref name="placed"/>, and its pose.</summary>
        public (Drawing Drawing, int QuarterTurns, Vector Location) Place(string name, PostedShape placed)
        {
            var key = (name ?? "").Trim();
            if (!byName.TryGetValue(key, out var entries))
                byName[key] = entries = new List<(Drawing, PostedShape)>();

            foreach (var (drawing, shape) in entries)
                if (shape.TryMatch(placed, tolerance, out var quarterTurns, out var offset))
                    return (drawing, quarterTurns, offset);

            var drawingName = NewName(key, entries.Count == 0);
            var (program, frame, origin) = DrawingProgram(placed);
            var created = new Drawing(drawingName, program) { Color = Drawing.GetNextColor() };
            entries.Add((created, frame));
            Drawings.Add(created);
            return (created, 0, origin);
        }

        /// <summary>
        /// Cuts that belong to no part as one part of their own drawing, its program locked, at
        /// the sheet position the drawing's frame puts them; null when they have no cut moves.
        /// The drawing holds the cuts' own paths, never shared, named for the program's part
        /// name or "Sheet cuts n".
        /// </summary>
        public Part PlaceSheetCuts(PostedPart source, List<PostedCut> cuts, bool markHeadRaises, int sheetNumber)
        {
            var paths = new List<List<Motion>>();
            foreach (var cut in cuts)
            {
                var path = new List<Motion>();
                var previous = cut.Pierce;
                foreach (var move in cut.Moves.Where(move => move is LinearMove or ArcMove))
                {
                    var layer = PostedCut.LayerOf(move);
                    if (layer is LayerType.Cut or LayerType.Scribe)
                    {
                        if (path.Count == 0)
                            path.Add(new RapidMove(previous));
                        var copy = (Motion)move.Clone();
                        if (cut.Kind == PostedCutKind.Open)
                            Centerline(copy);
                        path.Add(copy);
                    }
                    previous = move.EndPoint;
                }
                if (path.Count > 1)
                    paths.Add(path);
            }
            if (paths.Count == 0)
                return null;

            var origin = paths[0][0].EndPoint;
            var program = new Program(Mode.Absolute);
            foreach (var move in paths.SelectMany(path => path))
            {
                var copy = (Motion)move.Clone();
                copy.Offset(-origin);
                program.Codes.Add(copy);
            }
            program.Mode = Mode.Incremental;

            var key = (source.Name ?? "").Trim();
            // The program's own name, unless a drawing already has it (taken holds every name the program uses).
            var name = key.Length > 0 && !byName.ContainsKey(key)
                && !Drawings.Any(drawing => string.Equals(drawing.Name, key, StringComparison.OrdinalIgnoreCase))
                    ? key
                    : SheetCutsName(key, sheetNumber);
            taken.Add(name);
            var drawing = new Drawing(name, program) { Color = Drawing.GetNextColor() };
            Drawings.Add(drawing);

            var part = new Part(drawing);
            part.Offset(origin);
            return part.RestoreLeadInProgram(PartProgram(cuts, origin, markHeadRaises), locked: true) ? part : null;
        }

        private string SheetCutsName(string key, int sheetNumber)
        {
            for (var n = key.Length > 0 ? 2 : 1; ; n++)
            {
                var candidate = key.Length > 0 ? $"{key}-{n}" : $"Sheet {sheetNumber} cuts {n}";
                if (taken.Add(candidate))
                    return candidate;
            }
        }

        private string NewName(string key, bool first)
        {
            if (key.Length > 0 && first && !Drawings.Any(drawing => string.Equals(drawing.Name, key, StringComparison.OrdinalIgnoreCase)))
            {
                taken.Add(key);
                return key;
            }

            for (var n = key.Length > 0 ? 2 : 1; ; n++)
            {
                var candidate = key.Length > 0 ? $"{key}-{n}" : $"Part {n}";
                if (taken.Add(candidate))
                    return candidate;
            }
        }

        /// <summary>
        /// The drawing's program in its own frame, as a DXF import builds one: perimeter wound
        /// clockwise and holes counterclockwise (open paths and marks as cut), every path but
        /// the perimeter first, the perimeter last, a rapid to each, the first rapid at the
        /// origin, incremental. Returns the frame's shape for matching later parts and where the
        /// frame's origin lies on the sheet.
        /// </summary>
        private static (Program Program, PostedShape Frame, Vector Origin) DrawingProgram(PostedShape placed)
        {
            var ordered = new List<PostedPath>();
            PostedPath perimeter = null;
            for (var i = 0; i < placed.Contours.Count; i++)
            {
                var contour = placed.Contours[i];
                if (contour.Closed && !contour.IsMark)
                {
                    contour = contour.Snapped();
                    var isPerimeter = i == placed.PerimeterIndex;
                    var clockwise = contour.SignedArea() < 0;
                    if (clockwise != isPerimeter)
                        contour = contour.Reversed();
                    if (isPerimeter)
                    {
                        perimeter = contour;
                        continue;
                    }
                }
                ordered.Add(contour);
            }
            if (perimeter != null)
                ordered.Add(perimeter);

            var origin = ordered[0].Segments[0].Start;
            var frame = ordered.Select(contour => contour.Moved(0, -origin)).ToList();

            var program = new Program(Mode.Absolute);
            foreach (var contour in frame)
            {
                var layer = contour.IsMark ? LayerType.Scribe : LayerType.Cut;
                Vector? at = null;
                foreach (var segment in contour.Segments)
                {
                    if (at is not { } position || position.DistanceTo(segment.Start) > Tolerance.Epsilon)
                        program.Codes.Add(new RapidMove(segment.Start));
                    program.Codes.Add(segment.ToMotion(layer));
                    at = segment.End;
                }
            }
            program.Mode = Mode.Incremental;

            return (program, new PostedShape(frame), origin);
        }
    }
}
