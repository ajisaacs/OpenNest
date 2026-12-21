using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.LogicalTree;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// Holds a nest view-only while it is inspected (the Cut Simulator or Plan Cutting), as the
    /// WinForms inspection scope: every control of the window is disabled except the ones kept
    /// live (the plate view, its header's plate and zoom buttons and the side panel), the plate
    /// takes no edits and nothing can be dropped on the window. Disposing puts each back as it was.
    /// </summary>
    internal sealed class InspectionLock : IDisposable
    {
        private readonly List<(Control Control, bool Enabled)> disabled = new();
        private readonly List<(Control Control, bool AllowDrop)> drops = new();
        private readonly Controls.PlateCanvas canvas;
        private readonly bool wasLocked;
        private bool disposed;

        public InspectionLock(Window root, Controls.PlateCanvas canvas, IReadOnlyCollection<Control> keepLive)
        {
            this.canvas = canvas;
            wasLocked = canvas.EditsLocked;
            canvas.EditsLocked = true;
            var live = keepLive.Prepend(canvas).Where(control => control != null).ToList();
            Disable(root, live);
            foreach (var control in new Control[] { root, canvas })
            {
                drops.Add((control, DragDrop.GetAllowDrop(control)));
                DragDrop.SetAllowDrop(control, false);
            }
        }

        private void Disable(ILogical parent, List<Control> live)
        {
            foreach (var child in parent.LogicalChildren.OfType<Control>().ToList())
            {
                if (live.Contains(child))
                    continue;
                if (live.Any(control => control.GetLogicalAncestors().Contains(child)))
                    Disable(child, live);
                else
                {
                    disabled.Add((child, child.IsEnabled));
                    child.IsEnabled = false;
                }
            }
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            foreach (var (control, enabled) in disabled)
                control.IsEnabled = enabled;
            foreach (var (control, allowDrop) in drops)
                DragDrop.SetAllowDrop(control, allowDrop);
            canvas.EditsLocked = wasLocked;
        }
    }
}
