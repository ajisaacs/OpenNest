using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CNC.CuttingStrategy
{
    public class LineLineLeadIn : LeadIn
    {
        public double Length1 { get; set; }
        public double ApproachAngle1 { get; set; } = 90.0;
        public double Length2 { get; set; }
        public double ApproachAngle2 { get; set; } = 90.0;

        public override List<ICode> Generate(
            Vector contourStartPoint,
            double contourNormalAngle,
            RotationType winding = RotationType.CW
        )
        {
            var piercePoint = GetPiercePoint(contourStartPoint, contourNormalAngle);

            var secondAngle = contourNormalAngle - Angle.HalfPI + Angle.ToRadians(ApproachAngle1);
            var midPoint = new Vector(
                contourStartPoint.X + Length2 * PortableMath.Cos(secondAngle),
                contourStartPoint.Y + Length2 * PortableMath.Sin(secondAngle)
            );

            return LeadFeed.Stamp(new List<ICode>
            {
                new RapidMove(piercePoint),
                new LinearMove(midPoint) { Layer = LayerType.Leadin },
                new LinearMove(contourStartPoint) { Layer = LayerType.Leadin },
            }, FeedPercent);
        }

        public override Vector GetPiercePoint(Vector contourStartPoint, double contourNormalAngle,
            RotationType winding = RotationType.CW)
        {
            var secondAngle = contourNormalAngle - Angle.HalfPI + Angle.ToRadians(ApproachAngle1);
            var midX = contourStartPoint.X + Length2 * PortableMath.Cos(secondAngle);
            var midY = contourStartPoint.Y + Length2 * PortableMath.Sin(secondAngle);

            var firstAngle = secondAngle + Angle.ToRadians(ApproachAngle2);
            return new Vector(
                midX + Length1 * PortableMath.Cos(firstAngle),
                midY + Length1 * PortableMath.Sin(firstAngle)
            );
        }

        public override LeadIn Scale(double factor) =>
            new LineLineLeadIn
            {
                Length1 = Length1 * factor,
                ApproachAngle1 = ApproachAngle1,
                Length2 = Length2 * factor,
                ApproachAngle2 = ApproachAngle2,
                FeedPercent = FeedPercent,
            };
    }
}
