using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// File &gt; Export All Plates, as the WinForms dialog: one name, file type and folder for every
    /// plate that has parts, then the export itself with its progress. Cancel stops after the plate
    /// being written. The type and folder are remembered under the WinForms setting names.
    /// </summary>
    internal sealed class ExportPlatesDialog : Window
    {
        private const string FileTypeName = "PlateExportFileType";
        private const string FolderName = "PlateExportFolder";

        private readonly Nest nest;
        private readonly Action<PlateExportFile, string, PlateExportChoice> write;
        private readonly TextBox name = new() { Name = "FileName" };
        private readonly ComboBox type = new() { Name = "FileType", HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly TextBox folder = new() { Name = "Folder" };
        private readonly Button browse = new() { Name = "Browse", Content = "_Browse..." };
        private readonly TextBlock files = new() { TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly ProgressBar progress = new() { IsVisible = false, Height = 14 };
        private readonly Button export = new() { Name = "Export", Content = "_Export", IsDefault = true, MinWidth = 90 };
        private readonly Button cancel = new() { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        private bool exporting;
        private bool stopRequested;
        private string summary;

        private ExportPlatesDialog(Nest nest, string nestFolder, Action<PlateExportFile, string, PlateExportChoice> write)
        {
            this.nest = nest;
            this.write = write;
            Title = "Export All Plates";
            Width = 560;
            SizeToContent = SizeToContent.Height;
            CanResize = false;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;

            var saved = UserSettingsFile.Read(UserSettingsFile.DefaultPath);
            saved.TryGetValue(FileTypeName, out var savedType);
            saved.TryGetValue(FolderName, out var savedFolder);
            type.ItemsSource = PlateExport.DialogChoices.Select(c => c.Label).ToList();
            var remembered = PlateExport.DialogChoices.ToList().FindIndex(c => c.Label == savedType);
            type.SelectedIndex = remembered >= 0 ? remembered : PlateExport.DefaultFilterIndex - 1;
            name.Text = nest.Name;
            folder.Text = new[] { savedFolder, nestFolder }.FirstOrDefault(Directory.Exists)
                ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            name.TextChanged += (_, _) => UpdateFiles();
            folder.TextChanged += (_, _) => UpdateFiles();
            type.SelectionChanged += (_, _) => UpdateFiles();
            browse.Click += async (_, _) => await BrowseAsync();
            export.Click += async (_, _) => await ExportAsync();
            cancel.Click += (_, _) => Close();
            // Cancel, Esc and the close box stop a running export; the window closes once it has stopped.
            Closing += (_, e) =>
            {
                if (!exporting)
                    return;
                e.Cancel = true;
                stopRequested = true;
                cancel.IsEnabled = false;
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
                RowDefinitions = new RowDefinitions("Auto,Auto,Auto"),
                ColumnSpacing = 8,
                RowSpacing = 6,
            };
            AddRow(grid, 0, "File name:", name, 2);
            AddRow(grid, 1, "File type:", type, 2);
            AddRow(grid, 2, "Save in:", folder, 1);
            Grid.SetRow(browse, 2);
            Grid.SetColumn(browse, 2);
            grid.Children.Add(browse);

            Content = new StackPanel
            {
                Margin = new Thickness(18),
                Spacing = 12,
                Children =
                {
                    grid,
                    files,
                    progress,
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { export, cancel },
                    },
                },
            };
            UpdateFiles();
        }

        /// <summary>
        /// Shows the dialog over <paramref name="owner"/>, writing each plate through
        /// <paramref name="write"/>. Returns what was exported and where, or null when nothing was.
        /// </summary>
        public static async Task<string> ShowAsync(Window owner, Nest nest, string nestFolder,
            Action<PlateExportFile, string, PlateExportChoice> write)
        {
            var dialog = new ExportPlatesDialog(nest, nestFolder, write);
            await dialog.ShowDialog(owner);
            return dialog.summary;
        }

        private static void AddRow(Grid grid, int row, string caption, Control box, int span)
        {
            var label = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(label, row);
            grid.Children.Add(label);
            Grid.SetRow(box, row);
            Grid.SetColumn(box, 1);
            Grid.SetColumnSpan(box, span);
            grid.Children.Add(box);
        }

        private PlateExportChoice Choice => PlateExport.DialogChoices[System.Math.Max(0, type.SelectedIndex)];

        private string FolderText => (folder.Text ?? "").Trim();

        private void UpdateFiles()
        {
            if (exporting)
                return;
            var planned = PlateExport.AllFiles(nest, name.Text, Choice);
            var folderFound = Directory.Exists(FolderText);
            files.Text = planned.Count > 0 && !folderFound
                ? "Choose a folder to save in."
                : PlateExport.DescribeFiles(planned);
            export.IsEnabled = planned.Count > 0 && folderFound;
        }

        private async Task BrowseAsync()
        {
            var picked = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = "Save the plates in",
                SuggestedStartLocation = Directory.Exists(FolderText)
                    ? await StorageProvider.TryGetFolderFromPathAsync(FolderText)
                    : null,
            });
            if (picked.Count > 0 && picked[0].TryGetLocalPath() is { } path)
                folder.Text = path;
        }

        private async Task ExportAsync()
        {
            UpdateFiles();
            if (exporting || !export.IsEnabled)
                return;
            var choice = Choice;
            var planned = PlateExport.AllFiles(nest, name.Text, choice);
            var destination = Path.GetFullPath(FolderText);
            if (PlateExport.ReplaceQuestion(destination, planned) is { } question
                && !await ConfirmDialog.AskAsync(this, Title, question, "Replace"))
                return;

            UserSettingsFile.Update(UserSettingsFile.DefaultPath, settings =>
            {
                settings[FileTypeName] = choice.Label;
                settings[FolderName] = destination;
            });

            SetExporting(true);
            progress.Maximum = planned.Count;
            string failure = null;
            var exported = await PlateExport.ExportAllAsync(planned.Count, async i =>
            {
                progress.Value = i;
                files.Text = $"Exporting {i + 1} of {planned.Count}: {planned[i].FileName}";
                // Plates are written on this thread, which owns them and draws the image; the pause
                // lets the progress show and Cancel be clicked between plates.
                await Task.Delay(1);
                if (stopRequested)
                    return false;
                var path = Path.Combine(destination, planned[i].FileName);
                try
                {
                    write(planned[i], path, choice);
                    return true;
                }
                catch (Exception ex)
                {
                    failure = $"Could not export plate {planned[i].Index + 1} to '{path}': {ex.Message}";
                    return false;
                }
            });
            SetExporting(false);

            if (exported > 0)
                summary = PlateExport.Summarize(exported, planned.Count, destination);
            if (failure != null)
            {
                await ConfirmDialog.ShowAsync(this, Title, failure + Environment.NewLine + Environment.NewLine
                    + $"{exported} of {planned.Count} plates were exported.");
                return;
            }
            Close();
        }

        private void SetExporting(bool value)
        {
            exporting = value;
            stopRequested = false;
            name.IsEnabled = type.IsEnabled = folder.IsEnabled = browse.IsEnabled = !value;
            progress.Value = 0;
            progress.IsVisible = value;
            cancel.IsEnabled = true;
            export.IsEnabled = !value;
            UpdateFiles();
        }
    }
}
