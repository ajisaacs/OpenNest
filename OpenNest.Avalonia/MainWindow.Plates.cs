using System;
using System.IO;
using Avalonia.Input;
using Avalonia.Interactivity;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// The Plate menu's Edit, Set as Default, Rotate and Resize to Fit (Ctrl+P), and Nest &gt;
    /// Remove Empty Plates, on the active nest's shown plate as in the WinForms main window. None
    /// runs while Auto Nest works on the nest.
    /// </summary>
    public partial class MainWindow
    {
        private void InitializePlateCommands() =>
            KeyBindings.Add(new KeyBinding
            {
                Gesture = new KeyGesture(Key.P, KeyModifiers.Control),
                Command = new Command(() => OnResizeToFit(null, null)),
            });

        // The active view, when its plates can be changed now; otherwise says why not.
        private NestView PlateCommandView(string doing)
        {
            var view = ActiveView;
            if (view == null || IsNesting(view.Tab, doing) || !view.CanEditPlates)
                return null;
            return view;
        }

        private async void OnEditPlate(object sender, RoutedEventArgs e)
        {
            if (PlateCommandView("editing a plate") is { } view)
                await view.EditCurrentPlateAsync();
        }

        // As WinForms: the nest's next plates and every new nest start from the shown plate.
        private async void OnSetPlateAsDefault(object sender, RoutedEventArgs e)
        {
            if (PlateCommandView("changing its default plate") is not { } view
                || view.SetPlateAsNestDefault() is not { } plate)
                return;
            var nest = view.Tab.Document.Nest;
            try
            {
                var machines = DesktopSettings.Machines;
                machines.SaveNestDefaults(PlateCommands.NewNestDefaults(nest, plate, machines.LoadSavedNestDefaults(out _)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                await ConfirmDialog.ShowAsync(this, "Nest Defaults",
                    "The nest defaults could not be saved.\n\n" + ex.Message);
            }
        }

        private void OnRotatePlateCw(object sender, RoutedEventArgs e) => RotatePlate(PlateRotation.Clockwise);

        private void OnRotatePlateCcw(object sender, RoutedEventArgs e) => RotatePlate(PlateRotation.CounterClockwise);

        private void OnRotatePlate180(object sender, RoutedEventArgs e) => RotatePlate(PlateRotation.HalfTurn);

        private void RotatePlate(PlateRotation rotation) =>
            PlateCommandView("rotating a plate")?.RotatePlate(rotation);

        // The rounding is Tools > Options' auto-size factor, read at each use as WinForms reads its setting.
        private void OnResizeToFit(object sender, RoutedEventArgs e) =>
            PlateCommandView("resizing a plate")?.ResizePlateToFit(
                DesktopOptions.Read(UserSettingsFile.Read(UserSettingsFile.DefaultPath)).AutoSizePlateFactor);

        private void OnRemoveEmptyPlates(object sender, RoutedEventArgs e) =>
            PlateCommandView("removing its empty plates")?.RemoveEmptyPlates();
    }
}
