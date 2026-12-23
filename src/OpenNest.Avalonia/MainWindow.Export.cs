using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using OpenNest.Avalonia.Rendering;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Reporting;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// File &gt; Export Plate, Export All Plates and Nest Report, and Plate &gt; View in CAD, as
    /// the WinForms app has them: the same suggested file names and writers
    /// (<see cref="PlateExport"/>, <see cref="NestReportExport"/>). A viewed report opens in the
    /// system's PDF viewer, which saves and prints it; View in CAD opens the plate's DXF in the
    /// program the system associates with .dxf.
    /// </summary>
    public partial class MainWindow
    {
        private static readonly FilePickerFileType DxfFiles =
            new("DXF file") { Patterns = new[] { "*.dxf" } };

        private static readonly FilePickerFileType ImageFiles =
            new("Image as displayed") { Patterns = new[] { "*.png", "*.jpg", "*.jpeg" } };

        private static readonly FilePickerFileType PlacementFiles =
            new("Locations and rotations") { Patterns = new[] { "*.txt" } };

        private static readonly FilePickerFileType SvgFiles =
            new("SVG file") { Patterns = new[] { "*.svg" } };

        private void UpdateExportCommands(bool hasNest)
        {
            ExportPlateMenuItem.IsEnabled = hasNest;
            ExportAllPlatesMenuItem.IsEnabled = hasNest;
            ViewNestReportMenuItem.IsEnabled = hasNest;
            ViewPartLabelsMenuItem.IsEnabled = hasNest;
            ViewInCadMenuItem.IsEnabled = hasNest;
        }

        private async void OnExportPlate(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || !CanExport())
                return;
            writingFile = true;
            try
            {
                await ExportPlateAsync(view, view.PlateIndex);
            }
            finally
            {
                writingFile = false;
            }
        }

        /// <summary>
        /// As WinForms: one dialog asks for the name, type and folder, then writes every plate that
        /// has parts; canceling or a failure stops the rest.
        /// </summary>
        private async void OnExportAllPlates(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            if (view == null || !CanExport())
                return;
            writingFile = true;
            try
            {
                var nest = view.Tab.Document.Nest;
                var shown = view.PlateIndex;
                var nestFolder = view.Tab.Path != null ? Path.GetDirectoryName(view.Tab.Path) : null;
                var summary = await ExportPlatesDialog.ShowAsync(this, nest, nestFolder, (file, path, choice) =>
                {
                    // The image is of the plate view, so the plate has to be in it.
                    if (choice.Format == PlateExportFormat.Image)
                        view.ShowPlate(file.Index);
                    PlateExport.Write(file.Plate, nest.Units, path, choice.Format,
                        destination => ViewImage.Save(view.PlateView, destination), choice.DxfVersion);
                });
                if (view.PlateIndex != shown)
                    view.ShowPlate(shown);
                if (summary != null)
                    ShowNotice(summary);
            }
            finally
            {
                writingFile = false;
            }
        }

        // One export at a time; nesting does not block it, as its result is kept on this thread.
        private bool CanExport()
        {
            if (!writingFile)
                return true;
            ShowNotice("A nest is already being saved or exported. Finish that before exporting.");
            return false;
        }

        /// <summary>
        /// Shows plate <paramref name="index"/>, asks for its file and writes it in the format the
        /// file's extension names. True when it was written.
        /// </summary>
        private async Task<bool> ExportPlateAsync(NestView view, int index)
        {
            if (index < 0 || index >= view.PlateCount)
                return false;
            view.ShowPlate(index);
            var plate = view.PlateView.Plate;
            if (plate == null)
                return false;
            var nest = view.Tab.Document.Nest;
            var number = index + 1;
            var target = await PickPlateExportFileAsync(view.Tab, PlateExport.SuggestedFileName(nest.Name, number));
            if (target == null)
                return false;

            var (path, format) = target.Value;
            try
            {
                // The image is of the plate as shown, so show it again if another was picked meanwhile.
                if (format == PlateExportFormat.Image && !ReferenceEquals(view.PlateView.Plate, plate))
                    view.ShowPlate(nest.Plates.IndexOf(plate));
                PlateExport.Write(plate, nest.Units, path, format, file => ViewImage.Save(view.PlateView, file));
            }
            catch (Exception ex)
            {
                await ConfirmDialog.ShowAsync(this, "Export Plate",
                    $"Could not export plate to '{path}': {ex.Message}");
                return false;
            }
            ShowNotice($"Exported plate {number} of {view.Tab.Name} to {path}");
            return true;
        }

        // The file to export a plate to and its format, or null when cancelled or refused.
        private async Task<(string Path, PlateExportFormat Format)?> PickPlateExportFileAsync(
            NestTab tab, string suggestedFileName)
        {
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = "Export Plate",
                SuggestedFileName = suggestedFileName,
                DefaultExtension = "dxf",
                ShowOverwritePrompt = true,
                FileTypeChoices = new[] { DxfFiles, ImageFiles, PlacementFiles, SvgFiles },
                SuggestedStartLocation = await NestFolderAsync(tab),
            });
            if (file == null)
                return null;
            var path = file.TryGetLocalPath();
            if (path == null)
            {
                ShowNotice("Plates can only be exported to a folder on this computer.");
                return null;
            }

            // A name typed without an extension is the dialog's default type, DXF.
            if (Path.GetExtension(path).Length == 0)
            {
                path += ".dxf";
                if (File.Exists(path) && !await ConfirmDialog.AskAsync(this, "Export Plate",
                        $"{Path.GetFileName(path)} already exists. Replace it?", "Replace"))
                    return null;
            }
            if (PlateExport.FromPath(path) is not { } format)
            {
                await ConfirmDialog.ShowAsync(this, "Export Plate",
                    $"A plate cannot be exported as '{Path.GetFileName(path)}'. Choose a file name "
                    + "ending in .dxf, .png, .jpg, .txt or .svg.");
                return null;
            }
            return (path, format);
        }

        /// <summary>Writes the shown plate as a DXF in the temp folder and opens it in the system's CAD program.</summary>
        private async void OnViewInCad(object sender, RoutedEventArgs e)
        {
            var view = ActiveView;
            var plate = view?.PlateView.Plate;
            if (plate == null)
                return;
            var nest = view.Tab.Document.Nest;
            var path = PlateExport.ExternalCadPath(nest.Name, view.PlateIndex + 1);
            Task<string> opened;
            try
            {
                PlateExport.Write(plate, nest.Units, path, PlateExportFormat.Dxf, null);
                opened = ExternalFileLauncher.OpenAsync(path);
            }
            catch (Exception ex)
            {
                await ConfirmDialog.ShowAsync(this, "View in CAD", $"Could not open '{path}' in CAD: {ex.Message}");
                return;
            }
            ShowNotice($"Opening {path}");
            await ReportOpenFailureAsync(opened, "View in CAD", $"Could not open '{path}' in CAD");
        }

        /// <summary>
        /// Writes the nest report to a private temporary folder and opens it in the system's PDF
        /// viewer, which saves and prints it. Viewed reports older than a day are removed.
        /// </summary>
        private async void OnViewNestReport(object sender, RoutedEventArgs e)
        {
            var tab = tabs.Active;
            if (tab == null || !TryReportFileName(tab, out var fileName))
                return;
            if (!CanWrite(tab, "creating the report"))
                return;
            writingFile = true;
            string path = null;
            try
            {
                await MachinesLoaded;
                // Auto Nest may have started on it while the machines were read.
                if (IsNesting(tab, "creating the report"))
                    return;
                path = NestReportExport.CreateViewPath(fileName);
                await WriteReportAsync(tab, path);
                await Task.Run(() => NestReportExport.DeleteViewedReportsBefore(
                    DateTime.UtcNow - NestReportExport.ViewedReportLifetime));
            }
            catch (Exception ex) when (IsReportFailure(ex))
            {
                if (path != null)
                    NestReportExport.DeleteReportFolder(path);
                await ReportFailureAsync(tab, ex);
                return;
            }
            finally
            {
                writingFile = false;
            }

            Task<string> opened;
            try
            {
                opened = ExternalFileLauncher.OpenAsync(path);
            }
            catch (Exception ex)
            {
                await ConfirmDialog.ShowAsync(this, "Nest Report",
                    $"The nest report was written to '{path}', but it could not be opened: {ex.Message}");
                return;
            }
            ShowNotice($"Opening the nest report for {tab.Name}");
            await ReportOpenFailureAsync(opened, "Nest Report",
                $"The nest report was written to '{path}', but it could not be opened");
        }

        /// <summary>
        /// File &gt; Part Labels: asks what to print, then writes stick-on labels for the nest's
        /// parts to a private temporary folder and opens them in the system's PDF viewer to print.
        /// </summary>
        private async void OnViewPartLabels(object sender, RoutedEventArgs e)
        {
            var tab = tabs.Active;
            if (tab == null)
                return;
            string fileName;
            try
            {
                fileName = PartLabelExport.LabelFileName(tab.Document.Nest);
            }
            catch (InvalidOperationException ex)
            {
                await ConfirmDialog.ShowAsync(this, "Part Labels", $"Could not create the part labels: {ex.Message}");
                return;
            }
            if (!CanWrite(tab, "creating the labels"))
                return;
            // The machines weigh the parts the dialog counts per box.
            await MachinesLoaded;
            if (!CanWrite(tab, "creating the labels"))
                return;
            var options = await PartLabelsDialog.ShowAsync(this, tab.Document.Nest,
                PartLabelDensity(tab.Document.Nest), ViewLabelAlignmentAsync);
            if (options == null || !CanWrite(tab, "creating the labels"))
                return;

            writingFile = true;
            string path = null;
            PartLabelSnapshot snapshot;
            try
            {
                await MachinesLoaded;
                // Captured here, so the nest is read as it stands; written off this thread.
                snapshot = PartLabelExport.Capture(tab.Document.Nest, DateTimeOffset.Now, DesktopSettings.MachineConfigs, options);
                path = NestReportExport.CreateViewPath(fileName);
                await Task.Run(() => PartLabelExport.Write(snapshot, path));
            }
            catch (Exception ex) when (IsReportFailure(ex))
            {
                if (path != null)
                    NestReportExport.DeleteReportFolder(path);
                await ConfirmDialog.ShowAsync(this, "Part Labels", $"Could not create the part labels for '{tab.Name}': {ex.Message}");
                return;
            }
            finally
            {
                writingFile = false;
            }
            if (!snapshot.BarcodeProblems.IsDefaultOrEmpty)
                await ConfirmDialog.ShowAsync(this, "Part Labels",
                    "These labels have no barcode:\n" + string.Join("\n", snapshot.BarcodeProblems));
            await OpenViewedPdfAsync(path, "Part Labels", $"Opening the part labels for {tab.Name}");
        }

        // The machine catalog's density for the nest material, as the nest report weighs parts.
        private static double PartLabelDensity(Nest nest)
        {
            var machines = DesktopSettings.MachineConfigs.Where(m => m != null).ToList();
            var machine = nest.Machine == null ? null : machines.FirstOrDefault(m => m.Id == nest.Machine.Id);
            return PartLabelExport.CatalogDensity(nest, machine, machines.SelectMany(m => m.Materials ?? new List<MaterialConfig>()));
        }

        // The layout's alignment test page, opened in the system's PDF viewer.
        private async Task ViewLabelAlignmentAsync(LabelSheetLayout layout, double offsetX, double offsetY)
        {
            string path = null;
            try
            {
                path = NestReportExport.CreateViewPath(PartLabelExport.AlignmentFileName(layout));
                await Task.Run(() => PartLabelExport.WriteAlignmentPage(layout, path, offsetX, offsetY));
            }
            catch (Exception ex) when (IsReportFailure(ex))
            {
                if (path != null)
                    NestReportExport.DeleteReportFolder(path);
                await ConfirmDialog.ShowAsync(this, "Part Labels", $"Could not create the alignment page: {ex.Message}");
                return;
            }
            await OpenViewedPdfAsync(path, "Part Labels", "Opening the label alignment page");
        }

        private async Task OpenViewedPdfAsync(string path, string title, string notice)
        {
            Task<string> opened;
            try
            {
                opened = ExternalFileLauncher.OpenAsync(path);
            }
            catch (Exception ex)
            {
                await ConfirmDialog.ShowAsync(this, title, $"'{path}' was written, but it could not be opened: {ex.Message}");
                return;
            }
            ShowNotice(notice);
            await ReportOpenFailureAsync(opened, title, $"'{path}' was written, but it could not be opened");
        }

        // The report's file name, or false (after saying why) when the nest's name cannot be one.
        private bool TryReportFileName(NestTab tab, out string fileName)
        {
            try
            {
                fileName = NestReportExport.ReportFileName(tab.Document.Nest);
                return true;
            }
            catch (InvalidOperationException ex)
            {
                fileName = null;
                _ = ConfirmDialog.ShowAsync(this, "Nest Report", $"Could not create the nest report: {ex.Message}");
                return false;
            }
        }

        /// <summary>
        /// Captures the report on this thread, so the nest is read as it stands and is left
        /// unchanged, then writes the detached snapshot off it.
        /// </summary>
        private static Task WriteReportAsync(NestTab tab, string path)
        {
            var snapshot = NestReportExport.Capture(
                tab.Document.Nest,
                DateTimeOffset.Now,
                DesktopSettings.Machines.LinkedMachines(DesktopSettings.MachineConfigs, tab.Document.Nest),
                UserSettingsFile.Read(UserSettingsFile.DefaultPath));
            return Task.Run(() => NestReportExport.Write(snapshot, path));
        }

        private static bool IsReportFailure(Exception ex) =>
            ex is InvalidOperationException
                or NotSupportedException
                or InvalidDataException
                or IOException
                or UnauthorizedAccessException
                or ArgumentException;

        private Task ReportFailureAsync(NestTab tab, Exception error) =>
            ConfirmDialog.ShowAsync(this, "Nest Report",
                $"Could not create the nest report for '{tab.Name}': {error.Message}");

        // Says why the system could not open a file, once its opener has reported back.
        private async Task ReportOpenFailureAsync(Task<string> opened, string title, string what)
        {
            string failure;
            try
            {
                failure = await opened;
            }
            catch (Exception ex)
            {
                failure = ex.Message;
            }
            if (failure != null)
                await ConfirmDialog.ShowAsync(this, title, $"{what}: {failure}");
        }

        private async Task<IStorageFolder> NestFolderAsync(NestTab tab)
        {
            var folder = tab.Path != null ? Path.GetDirectoryName(tab.Path) : null;
            return folder != null ? await StorageProvider.TryGetFolderFromPathAsync(folder) : null;
        }
    }
}
