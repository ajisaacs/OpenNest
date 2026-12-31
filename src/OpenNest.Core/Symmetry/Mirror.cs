using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Symmetry
{
    /// <summary>Mirrors points across the line through a point at an angle.</summary>
    internal readonly struct Mirror
    {
        private readonly Vector center;

        public Mirror(Vector center, double angle)
        {
            this.center = center;
            Direction = new Vector(PortableMath.Cos(angle), PortableMath.Sin(angle));
        }

        public Vector Direction { get; }

        /// <summary>How far along the line the point is, from the center.</summary>
        public double Along(Vector point) => (point - center).DotProduct(Direction);

        public Vector PointAlong(double distance) => center + Direction * distance;

        public Vector Map(Vector point) => PointAlong(Along(point)) * 2 - point;
    }
}
