using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Fill;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>
/// Fills the rest of a pocket after the fill of the largest box in it. The box is a rectangle,
/// so the pocket beside it (past a rounded inside corner, beyond the box's short side) stays
/// empty, and the fill's grid sits where the box put it. Here every part drops down, then left,
/// against the plate's parts and the others, which opens room where the box's corner was cut
/// short; then copies go one at a time into the free boxes beside them
/// (<see cref="FreeAreaFinder"/>), at each rotation the drawing allows, each dropped the same
/// way. Which gap takes the next copy decides what still fits, so a bounded depth-first search
/// keeps the layout holding the most. Nothing leaves the pocket's reach: the fill's box grown
/// by the part's longer side and the spacing. The fill's own layout is returned unchanged
/// unless the search places more parts, all certified as the fill's are.
/// </summary>
internal static class PocketFill
{
    /// <summary>Layouts the search visits; the first is the greedy lowest-first layout.</summary>
    private const int MaxLayouts = 64;

    /// <summary>Points the free boxes are read around, spread evenly over the reach.</summary>
    private const int MaxSeeds = 1000;

    /// <summary>
    /// Fills of more parts than this are left as they are: a pocket holds a few, and dropping
    /// each part of a large fill one at a time costs more than the corners it could gain.
    /// </summary>
    private const int MaxFilledParts = 64;

    /// <summary>Rounds of dropping the fill's parts before the drop is taken as settled.</summary>
    private const int MaxDropRounds = 10;

    private const double Settled = 1e-4;

    /// <summary>
    /// <paramref name="filled"/>, the fill of <paramref name="box"/> with
    /// <paramref name="drawing"/>, with the pocket around it filled as well when that places
    /// more parts; otherwise <paramref name="filled"/> itself. Only a plate holding parts near
    /// the box has a pocket. Neither the plate nor <paramref name="filled"/> is changed.
    /// </summary>
    public static List<Part> Extend(Plate plate, Drawing drawing, List<Part> filled, Box box,
        CancellationToken token)
    {
        if (box == null || filled.Count > MaxFilledParts || token.IsCancellationRequested)
            return filled;
        var reach = Reach(plate, drawing, box);
        var occupants = plate.Parts
            .Where(part => !part.BaseDrawing.IsCutOff
                && part.BoundingBox.Intersects(reach.Offset(plate.PartSpacing)))
            .ToList();
        if (occupants.Count == 0)
            return filled;

        var search = new Search(plate, drawing, reach, occupants, token);
        var dropped = filled.Select(part => part.CloneAtOffset(Vector.Zero)).ToList();
        search.DropAll(dropped);
        if (PocketCertified(plate, reach, dropped).Count < dropped.Count)
            dropped = filled.Select(part => part.CloneAtOffset(Vector.Zero)).ToList();

        var best = search.Fill(dropped);
        if (best.Count <= filled.Count || PocketCertified(plate, reach, best).Count < best.Count)
            return filled;
        return best;
    }

    /// <summary>The box grown by the part's longer side and the spacing, in the sheet.</summary>
    private static Box Reach(Plate plate, Drawing drawing, Box box)
    {
        var size = drawing.Program.BoundingBox();
        var grown = box.Offset(System.Math.Max(size.Length, size.Width) + plate.PartSpacing);
        return grown.Intersects(plate.WorkArea(), out var reach) ? reach : box;
    }

    private static List<Part> PocketCertified(Plate plate, Box reach, List<Part> parts) =>
        PlateFillService.CertifyClear(plate, reach, parts, null, null);

    /// <summary>One pocket's search: its reach, the occupants near it, the rotations.</summary>
    private sealed class Search(Plate plate, Drawing drawing, Box reach, List<Part> occupants,
        CancellationToken token)
    {
        private readonly IReadOnlyList<double> angles = Angles(drawing);
        private readonly List<Part> clamps = InteractiveClamps.ObstacleParts(plate);
        private int layouts;

        /// <summary>
        /// The layout holding the most parts the search finds from <paramref name="parts"/>.
        /// </summary>
        public List<Part> Fill(List<Part> parts)
        {
            layouts++;
            var best = parts;
            foreach (var candidate in Candidates(parts))
            {
                if (layouts >= MaxLayouts || token.IsCancellationRequested)
                    break;
                var layout = Fill(new List<Part>(parts) { candidate });
                if (layout.Count > best.Count)
                    best = layout;
            }
            return best;
        }

        /// <summary>
        /// Drops each part in turn, lowest first, until a round moves none: a part held up by
        /// the one below it follows that part down.
        /// </summary>
        public void DropAll(List<Part> parts)
        {
            for (var round = 0; round < MaxDropRounds; round++)
            {
                var moved = 0.0;
                foreach (var part in parts.OrderBy(p => p.BoundingBox.Bottom)
                    .ThenBy(p => p.BoundingBox.Left).ToList())
                    moved += Drop(part, parts.Where(other => other != part));
                if (moved < Settled)
                    return;
            }
        }

        /// <summary>Pushes <paramref name="part"/> down, then left, to the first contact.</summary>
        private double Drop(Part part, IEnumerable<Part> others)
        {
            var moving = new List<Part> { part };
            var parts = new Compactor.ObstacleSet(occupants.Concat(others).ToList(),
                plate.PartSpacing);
            var zones = new Compactor.ObstacleSet(clamps, 0);
            var moved = 0.0;
            foreach (var direction in new[] { PushDirection.Down, PushDirection.Left })
                moved += Compactor.Push(moving, reach,
                    SpatialQuery.DirectionToOffset(direction, 1.0), parts, zones);
            return moved;
        }

        /// <summary>
        /// One copy in each free box beside <paramref name="parts"/> at each allowed rotation,
        /// placed at the box's lower-left corner, dropped and certified; lowest first.
        /// </summary>
        private List<Part> Candidates(List<Part> parts)
        {
            var candidates = new List<Part>();
            foreach (var gap in Gaps(parts))
            {
                foreach (var angle in angles)
                {
                    if (token.IsCancellationRequested)
                        return candidates;
                    var copy = CopyAt(angle, gap);
                    if (copy == null)
                        continue;
                    Drop(copy, parts);
                    if (!candidates.Any(other => SamePose(other, copy))
                        && PlateFillService.CertifyClear(plate, reach, new List<Part> { copy },
                            parts, null).Count == 1)
                        candidates.Add(copy);
                }
            }
            return candidates.OrderBy(part => part.BoundingBox.Bottom)
                .ThenBy(part => part.BoundingBox.Left).ToList();
        }

        /// <summary>
        /// A copy turned by <paramref name="angle"/> in <paramref name="gap"/>'s lower-left
        /// corner, or null when it does not fit.
        /// </summary>
        private Part CopyAt(double angle, Box gap)
        {
            var copy = new Part(drawing);
            if (angle != 0)
                copy.Rotate(angle);
            var bounds = copy.BoundingBox;
            if (bounds.Length > gap.Length + Tolerance.Epsilon
                || bounds.Width > gap.Width + Tolerance.Epsilon)
                return null;
            copy.Offset(gap.Location - bounds.Location);
            return copy;
        }

        /// <summary>
        /// The distinct free boxes around points spread over the reach, each cut to the reach
        /// and large enough for the part at some rotation.
        /// </summary>
        private List<Box> Gaps(List<Part> parts)
        {
            var finder = new FreeAreaFinder(plate, occupants.Concat(parts));
            var size = drawing.Program.BoundingBox();
            var shorter = System.Math.Min(size.Length, size.Width);
            var step = System.Math.Max(shorter / 2, System.Math.Sqrt(reach.Area() / MaxSeeds));
            var gaps = new List<Box>();
            for (var x = reach.Left + step / 2; x < reach.Right; x += step)
            {
                for (var y = reach.Bottom + step / 2; y < reach.Top; y += step)
                {
                    foreach (var sidewaysFirst in new[] { false, true })
                    {
                        var box = finder.LargestBox(new Vector(x, y), sidewaysFirst);
                        if (box == Box.Empty || !box.Intersects(reach, out var gap)
                            || System.Math.Min(gap.Length, gap.Width) < shorter - Tolerance.Epsilon
                            || gaps.Any(other => SameBox(other, gap)))
                            continue;
                        gaps.Add(gap);
                    }
                }
            }
            return gaps;
        }

        private static IReadOnlyList<double> Angles(Drawing drawing)
        {
            var constraints = drawing.Constraints;
            var policy = constraints == null
                ? RotationPolicy.Automatic
                : RotationPolicy.FromLegacy(constraints.StepAngle, constraints.StartAngle,
                    constraints.EndAngle, constraints.Allow180Equivalent);
            return policy.EnumerateAngles();
        }

        private static bool SameBox(Box a, Box b) =>
            a.Location.DistanceTo(b.Location) < Tolerance.Epsilon
            && System.Math.Abs(a.Length - b.Length) < Tolerance.Epsilon
            && System.Math.Abs(a.Width - b.Width) < Tolerance.Epsilon;

        private static bool SamePose(Part a, Part b) =>
            a.Location.DistanceTo(b.Location) < Tolerance.Epsilon
            && System.Math.Abs(a.Rotation - b.Rotation) < Tolerance.Epsilon;
    }
}
