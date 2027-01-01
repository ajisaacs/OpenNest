using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// What it takes to cut a corner drawn both rounded and sharp one way or the other. Import
    /// keeps both where nothing in the file says which is the part's, and a person then chooses.
    /// </summary>
    public sealed class CornerChange
    {
        // Looser than lines are joined with: people pick what import could not match.
        private const double OnLine = 0.001;

        private readonly Dictionary<Line, Line> moved = new(ReferenceEqualityComparer.Instance);
        private readonly HashSet<Line> needless = new(ReferenceEqualityComparer.Instance);

        private CornerChange() { }

        /// <summary>The edges to replace, each with a copy that ends where it should.</summary>
        public IReadOnlyDictionary<Line, Line> Moved => moved;

        /// <summary>The lines not to cut: those that lie between the arc and the corner.</summary>
        public IReadOnlyCollection<Line> Needless => needless;

        /// <summary>
        /// Ends the edges at <paramref name="arc"/>, which rounds the corner. Null when it rounds
        /// none of the <paramref name="lines"/> that are cut, or they end at it already.
        /// </summary>
        public static CornerChange ToRounded(Arc arc, IReadOnlyCollection<Line> lines)
        {
            if (SidesOf(arc) is not { } sides)
                return null;

            var change = new CornerChange();
            foreach (var side in sides)
            {
                var along = side.LinesAlong(lines);
                if (!along.Exists(span => span.From < -OnLine && span.To > -OnLine))
                    return null;

                // An edge that stops before the corner ends at another arc, and one that runs on
                // past it ends somewhere else.
                var reach = along.Max(span => span.To);
                if (reach > OnLine && !reach.IsEqualTo(side.Length, OnLine))
                    return null;
                foreach (var span in along.Where(span => span.To > OnLine))
                {
                    if (span.From < -OnLine)
                        change.MoveEnd(span, side.ArcEnd);
                    else
                        change.needless.Add(span.Line);
                }
            }
            return change.moved.Count + change.needless.Count > 0 ? change : null;
        }

        /// <summary>
        /// Carries the two edges that end at <paramref name="arc"/> on to the corner it rounds.
        /// Null when it does not join two of the <paramref name="lines"/> that are cut.
        /// </summary>
        public static CornerChange ToSharp(Arc arc, IReadOnlyCollection<Line> lines)
        {
            if (SidesOf(arc) is not { } sides)
                return null;

            var change = new CornerChange();
            foreach (var side in sides)
            {
                var along = side.LinesAlong(lines);
                if (along is not [var edge] || edge.To > OnLine)
                    return null;
                change.MoveEnd(edge, side.Sharp);
            }
            return change;
        }

        // From each end of the arc to the corner its tangents meet in.
        private static Side[] SidesOf(Arc arc)
        {
            var half = arc.SweepAngle() / 2;
            if (half >= System.Math.PI / 2 - Tolerance.Epsilon)
                return null;

            var reach = 1 / PortableMath.Cos(half);
            var sharp = arc.Center + (arc.MidPoint() - arc.Center) * reach;
            var start = new Side(arc.StartPoint(), sharp);
            return start.Length > OnLine ? [start, new Side(arc.EndPoint(), sharp)] : null;
        }

        // A short edge between two corners has both of its ends moved.
        private void MoveEnd(Span span, Vector to)
        {
            if (!moved.TryGetValue(span.Line, out var copy))
                moved[span.Line] = copy = (Line)span.Line.Clone();
            copy.Id = span.Line.Id;
            if (span.EndsForward)
                copy.EndPoint = to;
            else
                copy.StartPoint = to;
        }

        /// <summary>
        /// A line along a side of the corner, in distances from the arc's end toward the corner.
        /// </summary>
        private readonly record struct Span(Line Line, double From, double To, bool EndsForward);

        private readonly record struct Side(Vector ArcEnd, Vector Sharp)
        {
            public double Length => ArcEnd.DistanceTo(Sharp);

            // Those that reach the arc's end from either way, or lie between it and the corner.
            public List<Span> LinesAlong(IEnumerable<Line> lines)
            {
                var (start, length) = (ArcEnd, Length);
                var way = (Sharp - ArcEnd) * (1 / length);
                return lines
                    .Where(line => IsAlong(line.StartPoint) && IsAlong(line.EndPoint))
                    .Select(ToSpan)
                    .Where(span => span.To >= -OnLine && span.From < length - OnLine)
                    .ToList();

                Span ToSpan(Line line)
                {
                    var (a, b) = (Along(line.StartPoint), Along(line.EndPoint));
                    return b > a ? new Span(line, a, b, true) : new Span(line, b, a, false);
                }

                double Along(Vector point) =>
                    (point.X - start.X) * way.X + (point.Y - start.Y) * way.Y;

                bool IsAlong(Vector point) =>
                    System.Math.Abs(
                        (point.X - start.X) * way.Y - (point.Y - start.Y) * way.X) <= OnLine;
            }
        }
    }
}
