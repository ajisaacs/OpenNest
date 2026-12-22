using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.CuttingStrategy
{
    public abstract class LeadOut
    {
        /// <summary>
        /// The share of the contour's cut feed, in percent (10-100, see
        /// <see cref="LeadFeed.IsValid"/>), run on this lead. Its moves carry it.
        /// </summary>
        public double FeedPercent { get; set; } = LeadFeed.Full;

        public abstract List<ICode> Generate(
            Vector contourEndPoint,
            double contourNormalAngle,
            RotationType winding = RotationType.CW
        );
    }
}
