using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;

namespace OpenNest.Avalonia
{
    public partial class NestView
    {
        /// <summary>
        /// What stays live while the nest is inspected, as the WinForms nest window's plate
        /// buttons and zoom buttons: the plate view and the header above it.
        /// </summary>
        internal IReadOnlyCollection<Control> InspectionControls =>
            new Control[] { Canvas, (Canvas.Parent as DockPanel)?.Children.OfType<Border>().FirstOrDefault() }
                .Where(control => control != null)
                .ToList();
    }
}
