using System.Drawing;
using OpenNest.Controls;
using OpenNest.Geometry;

namespace OpenNest.Actions
{
    public abstract class Action
    {
        protected PlateView plateView;

        protected Action(PlateView plateView)
        {
            this.plateView = plateView;
        }

        protected RectangleF GetRectangle(Vector worldPt1, Vector worldPt2)
        {
            var pt1 = plateView.PointWorldToGraph(worldPt1);
            var pt2 = plateView.PointWorldToGraph(worldPt2);

            var x = pt1.X < pt2.X ? pt1.X : pt2.X;
            var y = pt1.Y < pt2.Y ? pt1.Y : pt2.Y;
            var w = System.Math.Abs(pt2.X - pt1.X);
            var h = System.Math.Abs(pt2.Y - pt1.Y);

            return new RectangleF(x, y, w, h);
        }

        public virtual bool SurvivesPlateChange => false;

        /// <summary>
        /// Whether Escape from Select may bring this action back after it ends.
        /// </summary>
        public virtual bool ResumeOnEscape => true;

        /// <summary>
        /// Whether switching to this action keeps the parts and cut-offs already selected,
        /// for tools that only change the view (Zoom Window).
        /// </summary>
        public virtual bool KeepsSelection => false;

        /// <summary>Status bar guidance shown after the action's name, or null for the name alone.</summary>
        public virtual string Hint => null;

        public virtual void OnPlateChanged() { }

        public virtual void ConnectEvents() { }

        public abstract void DisconnectEvents();

        public abstract void CancelAction();

        public abstract bool IsBusy();

        /// <summary>Whether Undo and Redo must wait: by default, while the action is busy.</summary>
        public virtual bool BlocksUndo => IsBusy();

        /// <summary>
        /// Steps back within the action, for Ctrl+Z before the whole-nest Undo; false when the
        /// action has nothing of its own to step back.
        /// </summary>
        public virtual bool TryUndoStep() => false;
    }
}
