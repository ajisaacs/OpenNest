using Avalonia.Interactivity;

namespace OpenNest.Avalonia
{
    /// <summary>The nest header's zoom buttons, as the WinForms nest window's.</summary>
    public partial class NestView
    {
        private void OnZoomOut(object sender, RoutedEventArgs e) => Canvas.ZoomOut();

        private void OnZoomIn(object sender, RoutedEventArgs e) => Canvas.ZoomIn();

        private void OnZoomToFit(object sender, RoutedEventArgs e) => Canvas.ZoomToFit();

        // The view takes the keyboard so Escape reaches the tool; a drawing picked up in the
        // list would otherwise be placed by that focus.
        private void OnZoomToArea(object sender, RoutedEventArgs e)
        {
            Canvas.StartZoomWindow();
            CancelPickup();
            Canvas.Focus();
        }
    }
}
