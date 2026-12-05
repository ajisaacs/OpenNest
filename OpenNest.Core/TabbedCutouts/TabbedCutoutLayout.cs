using System.Collections.Generic;
using System.Linq;
using OpenNest.Breakoffs;
using OpenNest.Geometry;

namespace OpenNest.TabbedCutouts
{
    /// <summary>
    /// A <see cref="TabbedCutout"/> resolved against a drawing's entities. When <see cref="Error"/>
    /// is set nothing else is meaningful and the cutout is not applied.
    /// </summary>
    public sealed class TabbedCutoutLayout
    {
        internal TabbedCutoutLayout(string error) => Error = error;

        internal TabbedCutoutLayout() { }

        public string Error { get; }

        public bool IsValid => Error == null;

        /// <summary>
        /// The hole's contour, counterclockwise from its lowest-left vertex with its joints made
        /// exact. It is also the slug's boundary.
        /// </summary>
        public IReadOnlyList<Entity> Loop { get; internal set; }

        public double Length { get; internal set; }

        /// <summary>
        /// One open cut per span of the contour between tabs, in contour order, traveling
        /// counterclockwise (the slug on the left).
        /// </summary>
        public IReadOnlyList<IReadOnlyList<Entity>> Pieces { get; internal set; }

        /// <summary>The uncut tabs on the tab layer, each following the piece before it.</summary>
        public IReadOnlyList<IReadOnlyList<Entity>> Tabs { get; internal set; }

        /// <summary>Tab centers used, as distances along <see cref="Loop"/>.</summary>
        public IReadOnlyList<double> TabCenters { get; internal set; }

        public double TabWidth { get; internal set; }

        /// <summary>Where each piece is entered (its start) and the unit direction into the slug there.</summary>
        public IReadOnlyList<(Vector Entry, Vector SlugDirection)> Entries => Pieces
            .Select(piece =>
            {
                var tangent = BreakoffPath.TangentAt(piece, 0);
                return (BreakoffPath.Start(piece[0]), new Vector(-tangent.Y, tangent.X));
            })
            .ToList();

        /// <summary>Entities the pieces and tabs replace: the hole's original contour.</summary>
        internal IReadOnlyList<Entity> ReplacedEntities { get; set; }

        /// <summary>
        /// Where <paramref name="count"/> new tabs of <paramref name="tabWidth"/> go: on straight
        /// sides, mirrored and balanced (see <see cref="DefaultTabPlacement"/>), or evenly spaced
        /// when no such placement exists.
        /// </summary>
        public List<double> DefaultTabCenters(int count, double tabWidth) =>
            DefaultTabPlacement.Find(this, System.Math.Max(count, TabbedCutout.MinTabCount), tabWidth)
                ?? EvenTabCenters(count);

        /// <summary>
        /// <paramref name="count"/> evenly spaced tab centers, as the builder places them for a
        /// cutout that stores none.
        /// </summary>
        public List<double> EvenTabCenters(int count) =>
            TabbedCutoutBuilder.EvenTabCenters(Length, count, Loop[0].Length / 2);

        /// <summary>The point at <paramref name="distance"/> along the contour, wrapping around it.</summary>
        public Vector PointAt(double distance) => BreakoffPath.PointAt(Loop, Wrap(distance));

        /// <summary>The distance along the contour closest to <paramref name="point"/>.</summary>
        public double DistanceOf(Vector point) => BreakoffPath.DistanceOf(Loop, point);

        /// <summary>
        /// <paramref name="center"/> for tab <paramref name="index"/> limited so the tab keeps a
        /// gap from its neighbors around the contour. The contour's start is not a limit, so the
        /// result may reorder the tabs; apply it with <see cref="MoveTab"/>.
        /// </summary>
        public double ClampTabCenter(int index, double center)
        {
            var count = TabCenters.Count;
            if (count == 1)
                return Wrap(center);
            var spacing = TabWidth + MinGap;
            var previous = TabCenters[(index + count - 1) % count];
            var next = TabCenters[(index + 1) % count];
            // Two tabs share one neighbor, which leaves the whole way around it.
            var room = (count == 2 ? Length : Wrap(next - previous)) - 2 * spacing;
            if (room < 0)
                return TabCenters[index];
            var min = previous + spacing;
            var along = Wrap(center - min);
            if (along > room)
                along = along - room < Length - along ? room : 0;
            return Wrap(min + along);
        }

        /// <summary>
        /// The tab centers, ascending, with tab <paramref name="index"/> moved to
        /// <paramref name="center"/>, and that tab's index among them.
        /// </summary>
        public (List<double> Centers, int Index) MoveTab(int index, double center)
        {
            var centers = TabCenters.Where((_, i) => i != index).ToList();
            var moved = Wrap(center);
            var at = centers.Count(c => c < moved);
            centers.Insert(at, moved);
            return (centers, at);
        }

        internal double Wrap(double distance)
        {
            if (!(Length > 0))
                return 0;
            var wrapped = distance % Length;
            return wrapped < 0 ? wrapped + Length : wrapped;
        }

        // Wider than the builder's overlap tolerance, so a clamped drag always resolves.
        internal double MinGap => System.Math.Max(TabWidth / 2, 2 * TabbedCutoutBuilder.JoinTolerance);
    }
}
