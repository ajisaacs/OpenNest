using OpenNest.Geometry;

namespace OpenNest.Engine.BestFit
{
    public class PairCandidate
    {
        public Drawing Drawing { get; set; }
        public double Part1Rotation { get; set; }
        public double Part2Rotation { get; set; }
        public Vector Part2Offset { get; set; }
        public int StrategyIndex { get; set; }
        public int TestNumber { get; set; }
        public double Spacing { get; set; }

        /// <summary>
        /// Whether the position came from the no-fit polygon's contact loop rather than the
        /// axis pushes. Such a candidate is kept only where it is tighter than the pushes
        /// (see <see cref="BestFitFinder"/>); it is not persisted.
        /// </summary>
        internal bool FromContactLoop { get; set; }
    }
}
