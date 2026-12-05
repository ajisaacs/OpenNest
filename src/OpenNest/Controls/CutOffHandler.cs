using OpenNest.CutOffs;
using OpenNest.Desktop.Interaction;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    internal class CutOffHandler
    {
        private readonly PlateView view;
        private readonly PlateHitTester hitTester = new();

        // Open from the press on a cut-off to the release: a drag undoes as one move.
        private CutOffDrag drag;

        public CutOffHandler(PlateView view)
        {
            this.view = view;
        }

        public bool IsDragging { get; private set; }

        /// <summary>Whether Sheet Cut-Off draws full-length lines instead of stopping at the first crossing.</summary>
        public bool FullLengthNewLines { get; set; }

        public CutOff TryStartDrag(Vector point, double tolerance)
        {
            var hitCutOff = GetCutOffAtPoint(point, tolerance);
            if (hitCutOff == null)
                return null;

            drag = CutOffDrag.Start(view.Plate, hitCutOff, view.CutOffSettings, label => view.BeginChange(label));
            IsDragging = true;
            return hitCutOff;
        }

        public void UpdateDrag(Vector currentPoint, CutOff cutOff)
        {
            if (!IsDragging || cutOff == null || !ReferenceEquals(cutOff, drag?.CutOff))
                return;

            drag.MoveTo(currentPoint);
            view.Invalidate();
        }

        public void EndDrag()
        {
            if (!IsDragging)
                return;

            IsDragging = false;
            var ending = drag;
            drag = null;
            try
            {
                ending?.End();
            }
            finally
            {
                view.Invalidate();
            }
        }

        /// <summary>
        /// Applies a trim, extend or swap as one undoable change: the new limits, regenerated
        /// cut-offs, and the changed cut-offs' segments placed where the cut-off rules need them.
        /// False, changing nothing, when the edit was refused.
        /// </summary>
        public bool Apply(CutOffEdit edit, string label)
        {
            if (!CutOffEdits.Apply(view.Plate, edit, label, view.CutOffSettings, l => view.BeginChange(l)))
                return false;
            view.Invalidate();
            return true;
        }

        public CutOff GetCutOffAtPoint(Vector point, double tolerance) =>
            hitTester.CutOffAt(view.Plate, point, tolerance);
    }
}
