using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CommonLines
{
    /// <summary>
    /// The stretch of one member's perimeter that bounds a pocket: from <see cref="From"/> to
    /// <see cref="To"/> (plate coordinates) in the member program's own travel direction. The
    /// pocket's cut cuts it, so the member never does.
    /// </summary>
    public sealed record CommonLinePocketEdge(Part Member, Vector From, Vector To);

    /// <summary>
    /// Scrap enclosed between two joined parts (docs/common-line-cutting.md#pockets): facing notches
    /// whose shared spans stop either side of them, closed off by the kerf at each span's end. It is
    /// cut as a hole of <see cref="Owner"/>, the member cut first, before either outside.
    /// <see cref="Contour"/> is its closed nominal boundary (plate coordinates, absolute moves)
    /// from <see cref="Start"/>: each member's stretch and the kerf-wide joins between them.
    /// </summary>
    public sealed record CommonLinePocket(Part Owner, Part Partner, Vector Start, IReadOnlyList<Motion> Contour,
        IReadOnlyList<CommonLinePocketEdge> Edges)
    {
        /// <summary>The contour as a closed absolute program in <paramref name="location"/>'s frame.</summary>
        public Program ToProgram(Vector location)
        {
            var program = new Program(Mode.Absolute);
            program.Codes.Add(new RapidMove(Start - location));
            foreach (var motion in Contour)
                program.Codes.Add(motion switch
                {
                    ArcMove arc => new ArcMove(arc.EndPoint - location, arc.CenterPoint - location, arc.Rotation),
                    _ => new LinearMove(motion.EndPoint - location),
                });
            return program;
        }
    }

    /// <summary>
    /// Finds the pockets of a common-line group and marks the stretches they cut on its members.
    /// A pocket is a face between two members bounded by the stretch of each that runs from one
    /// shared path to the next: walking each perimeter with its material on the left, a face that
    /// turns clockwise encloses scrap. Only pockets between two members, entered and left on
    /// straight edges, holding no other part, are found.
    /// </summary>
    public static class CommonLinePockets
    {
        // Pocket ends and perimeter points are measured on the same perimeters, so the inch gap
        // tolerance holds in either units; a pocket that does not match is cut without pockets.
        private static readonly double Tolerance = CommonLineTolerances.Inches.Gap;

        /// <summary>
        /// The pockets of <paramref name="order"/>'s group. <paramref name="clean"/> gives each
        /// member's clean program, rotated as placed, in part coordinates (placed at the part's
        /// location); <paramref name="parts"/> are the plate's parts, none of which a pocket may
        /// reach. Nothing when the members' perimeters cannot be read.
        /// </summary>
        public static IReadOnlyList<CommonLinePocket> Find(CommonLineCutOrder order, Func<Part, Program> clean,
            IReadOnlyList<Part> parts)
        {
            ArgumentNullException.ThrowIfNull(order);
            ArgumentNullException.ThrowIfNull(clean);
            var pockets = new List<CommonLinePocket>();
            var kerf = order.Group.Kerf;
            var perimeters = new Dictionary<Part, Perimeter>(ReferenceEqualityComparer.Instance);
            var members = order.Members;
            for (var i = 0; i < members.Count; i++)
                for (var j = i + 1; j < members.Count; j++)
                {
                    var (owner, partner) = (members[i], members[j]);
                    var paths = order.Cuts.Where(cut => ReferenceEquals(cut.Owner, owner) && ReferenceEquals(cut.Partner, partner))
                        .Select(cut => cut.Path).ToArray();
                    if (paths.Length < 2)
                        continue;
                    var a = PerimeterOf(owner);
                    var b = PerimeterOf(partner);
                    if (a == null || b == null)
                        continue;
                    foreach (var pocket in Pair(owner, a, partner, b, paths, kerf))
                        if (!Reaches(pocket, parts, owner, partner))
                            pockets.Add(pocket);
                }
            return pockets;

            Perimeter PerimeterOf(Part part)
            {
                if (!perimeters.TryGetValue(part, out var perimeter))
                    perimeters[part] = perimeter = Perimeter.Read(clean(part), part.Location);
                return perimeter;
            }
        }

        /// <summary>
        /// A copy of <paramref name="program"/> (absolute or not, in part coordinates, placed at
        /// <paramref name="location"/>) whose perimeter is split at each edge's ends and whose
        /// stretch from each edge's start to its end is on the <see cref="LayerType.Tab"/> layer:
        /// material the member never cuts, because its pocket is cut. The result is absolute.
        /// </summary>
        /// <exception cref="ArgumentException">An edge does not run along the program's perimeter.</exception>
        public static Program MarkEdges(Program program, Vector location, IEnumerable<CommonLinePocketEdge> edges)
        {
            ArgumentNullException.ThrowIfNull(program);
            ArgumentNullException.ThrowIfNull(edges);
            var copy = (Program)program.Clone();
            copy.Mode = Mode.Absolute;
            var stretches = edges.Select(edge => (From: edge.From - location, To: edge.To - location)).ToArray();
            if (stretches.Length == 0)
                return copy;
            // Split straight moves where a stretch starts or ends inside them.
            var points = stretches.SelectMany(s => new[] { s.From, s.To }).ToArray();
            var codes = new List<ICode>();
            Vector? position = null;
            foreach (var code in copy.Codes)
            {
                if (code is LinearMove line && position is { } from && line.Layer is LayerType.Cut or LayerType.Display or LayerType.Tab)
                {
                    var length = from.DistanceTo(line.EndPoint);
                    var direction = length > Math.Tolerance.Epsilon ? (line.EndPoint - from) * (1 / length) : Vector.Zero;
                    var cuts = points
                        .Where(p => length > Math.Tolerance.Epsilon && System.Math.Abs(Cross(direction, p - from)) <= Tolerance)
                        .Select(p => Dot(p - from, direction))
                        .Where(t => t > Math.Tolerance.Epsilon && t < length - Math.Tolerance.Epsilon)
                        .Distinct()
                        .Order()
                        .ToArray();
                    foreach (var t in cuts)
                        codes.Add(new LinearMove(from + direction * t) { Layer = line.Layer });
                    codes.Add(line);
                    position = line.EndPoint;
                    continue;
                }
                codes.Add(code);
                position = code switch
                {
                    Motion motion => motion.EndPoint,
                    SubProgramCall => null,
                    _ => position,
                };
            }
            copy.Codes.Clear();
            copy.Codes.AddRange(codes);
            // The perimeter's moves, each with its start, then each stretch marked along it.
            var moves = new List<(int Index, Vector Start)>();
            var chains = new List<List<(int Index, Vector Start)>>();
            position = null;
            for (var i = 0; i < copy.Codes.Count; i++)
            {
                var code = copy.Codes[i];
                if (code is Motion motion and (LinearMove or ArcMove) && position is { } start && Layer(motion) is LayerType.Cut
                    or LayerType.Display or LayerType.Tab)
                {
                    if (moves.Count == 0)
                        chains.Add(moves);
                    moves.Add((i, start));
                }
                else if (moves.Count > 0)
                    moves = new List<(int, Vector)>();
                position = code switch
                {
                    Motion m => m.EndPoint,
                    SubProgramCall => null,
                    _ => position,
                };
            }
            foreach (var (from, to) in stretches)
            {
                var chain = chains.FirstOrDefault(c => c.Exists(move => move.Start.DistanceTo(from) <= Tolerance));
                if (chain == null || !chain.Exists(move => move.Start.DistanceTo(to) <= Tolerance))
                    throw new ArgumentException(FormattableString.Invariant(
                        $"The pocket edge from ({from.X + location.X:0.####}, {from.Y + location.Y:0.####}) does not run along the part's perimeter."));
                var k = chain.FindIndex(move => move.Start.DistanceTo(from) <= Tolerance);
                for (var guard = 0; guard < chain.Count && chain[k].Start.DistanceTo(to) > Tolerance; guard++)
                {
                    switch (copy.Codes[chain[k].Index])
                    {
                        case LinearMove line:
                            line.Layer = LayerType.Tab;
                            break;
                        case ArcMove arc:
                            arc.Layer = LayerType.Tab;
                            break;
                    }
                    k = (k + 1) % chain.Count;
                }
            }
            return copy;

            static LayerType Layer(Motion motion) => motion switch
            {
                LinearMove line => line.Layer,
                ArcMove arc => arc.Layer,
                _ => LayerType.Display,
            };
        }

        // The pockets between one pair: the clockwise two-stretch faces of their shared paths.
        private static IEnumerable<CommonLinePocket> Pair(Part owner, Perimeter a, Part partner, Perimeter b,
            IReadOnlyList<CommonLinePath> paths, double kerf)
        {
            // Where each member enters and leaves each path along its own (counterclockwise) walk.
            var ends = new (double In, double Out, int InEnd)[2][];
            var perimeters = new[] { a, b };
            for (var m = 0; m < 2; m++)
            {
                ends[m] = new (double, double, int)[paths.Count];
                for (var p = 0; p < paths.Count; p++)
                {
                    var start = perimeters[m].Locate(paths[p].Start, kerf);
                    var end = perimeters[m].Locate(paths[p].End, kerf);
                    if (start == null || end == null)
                        yield break;
                    ends[m][p] = perimeters[m].Forward(start.Value, end.Value) <= perimeters[m].Forward(end.Value, start.Value)
                        ? (start.Value, end.Value, 0)
                        : (end.Value, start.Value, 1);
                }
            }
            var seen = new HashSet<(int, int)>();
            for (var m0 = 0; m0 < 2; m0++)
                for (var p0 = 0; p0 < paths.Count; p0++)
                {
                    if (seen.Contains((m0, p0)))
                        continue;
                    // Walk the face: along a member from the path it leaves to the next it enters,
                    // then across that path's end to the other member, which leaves it there.
                    var stretches = new List<(int Member, double From, double To)>();
                    var (m, p) = (m0, p0);
                    var consistent = true;
                    for (var guard = 0; guard <= 2 * paths.Count; guard++)
                    {
                        seen.Add((m, p));
                        var perimeter = perimeters[m];
                        var from = ends[m][p].Out;
                        var next = Enumerable.Range(0, paths.Count).Where(q => q != p)
                            .MinBy(q => perimeter.Forward(from, ends[m][q].In));
                        stretches.Add((m, from, ends[m][next].In));
                        var other = 1 - m;
                        // The other member leaves the next path at the end this one entered it.
                        if (ends[other][next].InEnd == ends[m][next].InEnd)
                            consistent = false;
                        (m, p) = (other, next);
                        if ((m, p) == (m0, p0))
                            break;
                    }
                    if (!consistent || stretches.Count != 2 || (m, p) != (m0, p0))
                        continue;
                    if (Build(owner, a, partner, b, stretches) is { } pocket)
                        yield return pocket;
                }
        }

        private static CommonLinePocket Build(Part owner, Perimeter a, Part partner, Perimeter b,
            IReadOnlyList<(int Member, double From, double To)> stretches)
        {
            var perimeters = new[] { a, b };
            var parts = new[] { owner, partner };
            var contour = new List<Motion>();
            var edges = new List<CommonLinePocketEdge>();
            var polygon = new List<Vector>();
            Vector? start = null;
            foreach (var (member, from, to) in stretches)
            {
                var perimeter = perimeters[member];
                if (perimeter.Forward(from, to) <= Tolerance)
                    return null;
                var segments = perimeter.Between(from, to);
                if (segments == null)
                    return null;
                var first = perimeter.PointAt(from);
                if (start == null)
                    start = first;
                else if (polygon[^1].DistanceTo(first) > Math.Tolerance.Epsilon)
                {
                    contour.Add(new LinearMove(first));
                    polygon.Add(first);
                }
                polygon.Add(first);
                foreach (var segment in segments)
                {
                    contour.Add(segment.ToMotion());
                    polygon.AddRange(segment.Samples());
                }
                var last = perimeter.PointAt(to);
                edges.Add(perimeter.Reversed
                    ? new CommonLinePocketEdge(parts[member], last, first)
                    : new CommonLinePocketEdge(parts[member], first, last));
            }
            if (polygon[^1].DistanceTo(start.Value) > Math.Tolerance.Epsilon)
                contour.Add(new LinearMove(start.Value));
            // Walked with each member's material on the left, scrap between them turns clockwise.
            if (SignedArea(polygon) >= 0)
                return null;
            return new CommonLinePocket(owner, partner, start.Value, contour, edges);
        }

        // Whether the pocket's box meets any other part's box: it may hold or touch that part.
        private static bool Reaches(CommonLinePocket pocket, IReadOnlyList<Part> parts, Part owner, Part partner)
        {
            if (parts == null)
                return false;
            var points = pocket.Contour.Select(m => m.EndPoint).Append(pocket.Start).ToArray();
            var left = points.Min(p => p.X);
            var right = points.Max(p => p.X);
            var bottom = points.Min(p => p.Y);
            var top = points.Max(p => p.Y);
            return parts.Any(part => part != null && !ReferenceEquals(part, owner) && !ReferenceEquals(part, partner)
                && part.BoundingBox is { } box
                && box.Left <= right && box.Right >= left && box.Bottom <= top && box.Top >= bottom);
        }

        private static double SignedArea(IReadOnlyList<Vector> ring)
        {
            var area = 0.0;
            for (var i = 0; i < ring.Count; i++)
            {
                var p = ring[i];
                var q = ring[(i + 1) % ring.Count];
                area += p.X * q.Y - q.X * p.Y;
            }
            return area / 2;
        }

        private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

        private static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;

        // One move of a perimeter walked counterclockwise, in plate coordinates.
        private readonly record struct Segment(Vector Start, Vector End, Vector? Center, RotationType Rotation)
        {
            public double Length => Center is { } center
                ? center.DistanceTo(Start) * Sweep(center)
                : Start.DistanceTo(End);

            private double Sweep(Vector center)
            {
                var a0 = PortableMath.Atan2(Start.Y - center.Y, Start.X - center.X);
                var a1 = PortableMath.Atan2(End.Y - center.Y, End.X - center.X);
                var sweep = Rotation == RotationType.CCW ? a1 - a0 : a0 - a1;
                while (sweep <= 0)
                    sweep += 2 * System.Math.PI;
                return sweep;
            }

            public Segment Reverse() => new(End, Start, Center,
                Rotation == RotationType.CCW ? RotationType.CW : RotationType.CCW);

            public Vector At(double t)
            {
                if (Center is not { } center)
                {
                    var length = Length;
                    return length <= 0 ? Start : Start + (End - Start) * (t / length);
                }
                var radius = center.DistanceTo(Start);
                var a0 = PortableMath.Atan2(Start.Y - center.Y, Start.X - center.X);
                var angle = a0 + (Rotation == RotationType.CCW ? 1 : -1) * t / radius;
                return new Vector(center.X + radius * PortableMath.Cos(angle), center.Y + radius * PortableMath.Sin(angle));
            }

            public IEnumerable<Vector> Samples()
            {
                if (Center == null)
                {
                    yield return End;
                    yield break;
                }
                const int steps = 8;
                for (var k = 1; k <= steps; k++)
                    yield return k == steps ? End : At(Length * k / steps);
            }

            public Motion ToMotion() => Center is { } center
                ? new ArcMove(End, center, Rotation)
                : new LinearMove(End);
        }

        // A member's perimeter walked counterclockwise (material on the left), by arc length.
        private sealed class Perimeter
        {
            private readonly Segment[] segments;
            private readonly double[] offsets;

            private Perimeter(Segment[] segments, bool reversed)
            {
                this.segments = segments;
                Reversed = reversed;
                offsets = new double[segments.Length + 1];
                for (var i = 0; i < segments.Length; i++)
                    offsets[i + 1] = offsets[i] + segments[i].Length;
            }

            /// <summary>Whether the program travels it clockwise, against this walk.</summary>
            public bool Reversed { get; }

            private double Length => offsets[^1];

            // The program's largest closed chain of cut moves, or null.
            public static Perimeter Read(Program program, Vector location)
            {
                if (program == null)
                    return null;
                var copy = (Program)program.Clone();
                copy.Mode = Mode.Absolute;
                var chains = new List<List<Segment>>();
                List<Segment> chain = null;
                Vector? position = null;
                foreach (var code in copy.Codes)
                {
                    if (position is { } from && code is LinearMove { Layer: LayerType.Cut or LayerType.Display } line)
                        (chain ??= Open()).Add(new Segment(from + location, line.EndPoint + location, null, RotationType.CCW));
                    else if (position is { } at && code is ArcMove { Layer: LayerType.Cut or LayerType.Display } arc)
                        (chain ??= Open()).Add(new Segment(at + location, arc.EndPoint + location, arc.CenterPoint + location, arc.Rotation));
                    else if (code is Motion)
                        chain = null;
                    position = code switch
                    {
                        Motion motion => motion.EndPoint,
                        SubProgramCall => null,
                        _ => position,
                    };
                    if (code is SubProgramCall)
                        chain = null;
                }
                var closed = chains.Where(c => c.Count > 1 && c[0].Start.DistanceTo(c[^1].End) <= Tolerance).ToList();
                if (closed.Count == 0)
                    return null;
                var best = closed.MaxBy(c =>
                {
                    var xs = c.Select(s => s.Start.X).ToArray();
                    var ys = c.Select(s => s.Start.Y).ToArray();
                    return (xs.Max() - xs.Min()) * (ys.Max() - ys.Min());
                });
                var ring = best.SelectMany(s => s.Samples().Prepend(s.Start)).ToList();
                if (SignedArea(ring) >= 0)
                    return new Perimeter(best.ToArray(), reversed: false);
                return new Perimeter(best.AsEnumerable().Reverse().Select(s => s.Reverse()).ToArray(), reversed: true);

                List<Segment> Open()
                {
                    var opened = new List<Segment>();
                    chains.Add(opened);
                    return opened;
                }
            }

            // The arc length from a to b going forward, in [0, length).
            public double Forward(double from, double to)
            {
                var distance = (to - from) % Length;
                if (distance < 0)
                    distance += Length;
                return distance >= Length - Tolerance ? 0 : distance;
            }

            public Vector PointAt(double s)
            {
                s %= Length;
                if (s < 0)
                    s += Length;
                var i = Array.FindLastIndex(offsets, o => o <= s);
                i = System.Math.Min(i, segments.Length - 1);
                return segments[i].At(s - offsets[i]);
            }

            // Where on a straight edge the member's side of the shared centerline point lies: the
            // edge half a kerf from it, the point on that edge's outside.
            public double? Locate(Vector point, double kerf)
            {
                double? best = null;
                var error = double.MaxValue;
                for (var i = 0; i < segments.Length; i++)
                {
                    var segment = segments[i];
                    if (segment.Center != null)
                        continue;
                    var length = segment.Length;
                    if (length <= Math.Tolerance.Epsilon)
                        continue;
                    var along = (segment.End - segment.Start) * (1 / length);
                    var t = Dot(point - segment.Start, along);
                    if (t < -Tolerance || t > length + Tolerance)
                        continue;
                    // Outside lies right of a counterclockwise walk.
                    var outward = new Vector(along.Y, -along.X);
                    var offset = Dot(point - segment.Start, outward);
                    var miss = System.Math.Abs(offset - kerf / 2);
                    if (offset <= 0 || miss > 2 * Tolerance || miss >= error)
                        continue;
                    error = miss;
                    best = offsets[i] + System.Math.Clamp(t, 0, length);
                }
                return best;
            }

            // The moves from arc length a forward to b, straight ends split there; null when an
            // end falls inside an arc.
            public List<Segment> Between(double from, double to)
            {
                var result = new List<Segment>();
                var remaining = Forward(from, to);
                var s = from % Length;
                if (s < 0)
                    s += Length;
                var i = System.Math.Min(Array.FindLastIndex(offsets, o => o <= s + Math.Tolerance.Epsilon), segments.Length - 1);
                var t = s - offsets[i];
                for (var guard = 0; guard <= segments.Length && remaining > Math.Tolerance.Epsilon; guard++)
                {
                    var segment = segments[i];
                    var left = segment.Length - t;
                    if (left <= Math.Tolerance.Epsilon)
                    {
                        i = (i + 1) % segments.Length;
                        t = 0;
                        continue;
                    }
                    var take = System.Math.Min(left, remaining);
                    var partial = t > Math.Tolerance.Epsilon || take < left - Math.Tolerance.Epsilon;
                    if (partial && segment.Center != null)
                        return null;
                    result.Add(partial ? new Segment(segment.At(t), segment.At(t + take), null, RotationType.CCW) : segment);
                    remaining -= take;
                    i = (i + 1) % segments.Length;
                    t = 0;
                }
                return result;
            }
        }
    }
}
