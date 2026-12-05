using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Controls
{
    // Rulers along the left and bottom edges (see ViewRulers) and a grid on their ticks.
    public partial class EntityView
    {
        private ViewRulers rulers;

        private ViewRulers Rulers => rulers ??= new ViewRulers(this);

        public override Padding ViewMargins => new Padding(ViewRulers.Size, 0, 0, ViewRulers.Size);

        private void UpdateRulerCursor(Point? location) => Rulers.UpdateCursor(location);

        private void DrawRulers(Graphics g) => Rulers.Draw(g, origin);

        private readonly Pen gridMinorPen = new Pen(Color.FromArgb(41, 49, 58));
        private readonly Pen gridMajorPen = new Pen(Color.FromArgb(50, 59, 69));

        /// <summary>
        /// Grid lines on the ruler ticks: faint at every division, stronger at each labeled
        /// tick, so the spacing follows the zoom.
        /// </summary>
        private void DrawGrid(Graphics g)
        {
            if (ViewScale <= 0)
                return;

            var step = ViewRulers.Step(ViewScale, out var divisions);
            var minor = step / divisions;
            var drawMinor = minor * ViewScale >= 8f;

            var firstX = (long)System.Math.Floor(-origin.X / ViewScale / minor);
            var lastX = (long)System.Math.Ceiling((Width - origin.X) / ViewScale / minor);
            for (var i = firstX; i <= lastX; i++)
            {
                var isMajor = i % divisions == 0;
                if (!isMajor && !drawMinor)
                    continue;
                var x = origin.X + (float)(i * minor * ViewScale);
                g.DrawLine(isMajor ? gridMajorPen : gridMinorPen, x, 0, x, Height);
            }

            var firstY = (long)System.Math.Floor((origin.Y - Height) / ViewScale / minor);
            var lastY = (long)System.Math.Ceiling(origin.Y / ViewScale / minor);
            for (var i = firstY; i <= lastY; i++)
            {
                var isMajor = i % divisions == 0;
                if (!isMajor && !drawMinor)
                    continue;
                var y = origin.Y - (float)(i * minor * ViewScale);
                g.DrawLine(isMajor ? gridMajorPen : gridMinorPen, 0, y, Width, y);
            }
        }

        private void DisposeRulers()
        {
            gridMinorPen.Dispose();
            gridMajorPen.Dispose();
            rulers?.Dispose();
        }
    }
}
