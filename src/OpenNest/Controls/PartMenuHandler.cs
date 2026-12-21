using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Actions;
using OpenNest.Desktop.Interaction;

namespace OpenNest.Controls
{
    /// <summary>
    /// Right-click on a part in a <see cref="PlateView"/>: makes the selected parts display only
    /// (shown and kept clear of, never cut, counted or moved; see docs/display-only-parts.md),
    /// joins them on a common line or removes their groups (see docs/common-line-cutting.md).
    /// Display Only is offered in a nest window (the view records undo steps); the common-line
    /// commands are the Plate &gt; Arrange ones, supplied by the host through
    /// <see cref="PlateView.JoinCommonLineCommand"/> and <see cref="PlateView.RemoveCommonLineCommand"/>.
    /// Only in plate select mode, never while inspecting or previewing a proposal.
    /// </summary>
    internal sealed class PartMenuHandler : IDisposable
    {
        private readonly PlateView view;
        private ContextMenuStrip menu;

        public PartMenuHandler(PlateView view)
        {
            this.view = view;
        }

        /// <summary>Shows the menu when <paramref name="location"/> is on a selected part.</summary>
        public bool TryShow(Point location)
        {
            if (BuildMenu(location) == null)
                return false;
            menu.Show(view, location);
            return true;
        }

        /// <summary>
        /// The menu for the selected part at <paramref name="location"/> (control coordinates),
        /// or null when there is none, the view offers no commands or parts cannot be edited.
        /// </summary>
        internal ContextMenuStrip BuildMenu(Point location)
        {
            var plate = view.Plate;
            if (
                plate == null
                || view.InspectionOnly
                || view.IsFillInProgress
                || !view.AllowSelect
                || view.HasProposalDisplay
                || view.Actions.CurrentAction is not ActionSelect
                || (view.BeginChangeHandler == null && view.JoinCommonLineCommand == null
                    && view.RemoveCommonLineCommand == null)
            )
                return null;

            var part = view.GetPartAtControlPoint(location);
            if (part == null || !view.SelectedParts.Contains(part))
                return null;

            var selected = view.SelectedParts.Select(p => p.BasePart).ToList();
            var (canJoin, canRemove) = PlateArrange.CommonLineCommands(plate, selected);
            var displayOnly = PlateArrange.DisplayOnlyCommand(plate, selected);

            menu ??= new ContextMenuStrip();
            while (menu.Items.Count > 0)
                menu.Items[0].Dispose();
            if (view.BeginChangeHandler != null)
            {
                menu.Items.Add(new ToolStripMenuItem("Display Only", null,
                    (_, _) => view.SetSelectedDisplayOnly(!displayOnly.Checked))
                {
                    Checked = displayOnly.Checked,
                    Enabled = displayOnly.Enabled && !view.IsReadOnly,
                    ToolTipText = "Show the part and keep other parts off it, but never cut, count or move it.",
                });
                if (view.JoinCommonLineCommand != null || view.RemoveCommonLineCommand != null)
                    menu.Items.Add(new ToolStripSeparator());
            }
            if (view.JoinCommonLineCommand is { } join)
                menu.Items.Add("Join Common Line", null, (_, _) => join()).Enabled = canJoin;
            if (view.RemoveCommonLineCommand is { } remove)
                menu.Items.Add("Remove Common Line", null, (_, _) => remove()).Enabled = canRemove;
            return menu;
        }

        public void Dispose() => menu?.Dispose();
    }
}
