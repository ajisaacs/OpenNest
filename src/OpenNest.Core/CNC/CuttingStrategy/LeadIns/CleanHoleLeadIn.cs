using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.CuttingStrategy
{
    public class CleanHoleLeadIn : LeadIn
    {
        private const double ApproachAngle = 135.0;

        public double LineLength { get; set; }
        public double ArcRadius { get; set; }
        public double Kerf { get; set; }

        public override List<ICode> Generate(
            Vector contourStartPoint,
            double contourNormalAngle,
            RotationType winding = RotationType.CW
        ) => LeadFeed.Stamp(
            Approach(contourStartPoint, contourNormalAngle, winding)
                .ToCodes(contourStartPoint, winding),
            FeedPercent);

        public override Vector GetPiercePoint(Vector contourStartPoint, double contourNormalAngle,
            RotationType winding = RotationType.CW) =>
            Approach(contourStartPoint, contourNormalAngle, winding).PiercePoint;

        public override LeadIn Scale(double factor) =>
            new CleanHoleLeadIn
            {
                LineLength = LineLength * factor,
                ArcRadius = ArcRadius * factor,
                Kerf = Kerf,
                FeedPercent = FeedPercent,
            };

        private LineArcApproach Approach(Vector contourStartPoint, double contourNormalAngle, RotationType winding) =>
            LineArcApproach.Create(contourStartPoint, contourNormalAngle, ArcRadius, ApproachAngle, LineLength, winding);
    }
}
