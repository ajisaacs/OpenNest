using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC
{
    public abstract class Motion : ICode
    {
        protected const int DefaultDecimalPlaces = 4;

        public Vector EndPoint { get; set; }

        public bool UseExactStop { get; set; }

        public int Feedrate { get; set; }

        /// <summary>
        /// The share of the contour's cut feed, in percent, run on this move: the
        /// <see cref="CuttingStrategy.LeadIn.FeedPercent"/> or
        /// <see cref="CuttingStrategy.LeadOut.FeedPercent"/> of the lead that emitted it. Only
        /// lead-in and lead-out moves hold anything but
        /// <see cref="CuttingStrategy.LeadFeed.Full"/>;
        /// a saved nest writes it only when it is not 100, so older programs read as 100.
        /// </summary>
        public double FeedPercent { get; set; } = CuttingStrategy.LeadFeed.Full;

        public bool Suppressed { get; set; }

        public Dictionary<string, string> VariableRefs { get; set; }

        protected Motion()
        {
            Feedrate = CNC.Feedrate.UseDefault;
        }

        public virtual void Rotate(double angle)
        {
            EndPoint = EndPoint.Rotate(angle);
            VariableRefs = null;
        }

        public virtual void Rotate(double angle, Vector origin)
        {
            EndPoint = EndPoint.Rotate(angle, origin);
            VariableRefs = null;
        }

        public virtual void Offset(double x, double y)
        {
            EndPoint = new Vector(EndPoint.X + x, EndPoint.Y + y);
            VariableRefs = null;
        }

        public virtual void Offset(Vector voffset)
        {
            EndPoint += voffset;
            VariableRefs = null;
        }

        public abstract CodeType Type { get; }

        public abstract ICode Clone();

        public abstract string ToString(int decimalPlaces);
    }
}
