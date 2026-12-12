using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Desktop;
using OpenNest.Properties;

namespace OpenNest.Forms
{
    /// <summary>
    /// File &gt; Export All Plates: one name, file type and folder for every plate that has parts,
    /// then the export itself with its progress. Cancel stops after the plate being written.
    /// </summary>
    public partial class ExportPlatesForm : Form
    {
        private readonly Nest nest;
        private readonly Action<PlateExportFile, string, int> write;
        private bool exporting;
        private bool stopRequested;

        /// <param name="write">Writes one plate to a path as a 1-based <see cref="PlateExport.DialogChoices"/> index.</param>
        public ExportPlatesForm(Nest nest, string folder, Action<PlateExportFile, string, int> write)
        {
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            this.write = write ?? throw new ArgumentNullException(nameof(write));
            InitializeComponent();

            typeBox.Items.AddRange(PlateExport.DialogChoices.Select(c => (object)c.Label).ToArray());
            typeBox.SelectedIndex = SaveFileTypes.IndexOf(PlateExport.DialogFilter,
                Settings.Default.PlateExportFileType, PlateExport.DefaultFilterIndex) - 1;
            nameBox.Text = nest.Name;
            folderBox.Text = folder ?? "";
            UpdateFiles();
        }

        private ExportPlatesForm()
        {
            InitializeComponent();
        }

        /// <summary>What was exported and where, or null when nothing was.</summary>
        public string Summary { get; private set; }

        /// <summary>Asks before replacing files; replaceable for tests.</summary>
        internal Func<string, bool> Confirm { get; set; }

        /// <summary>Shows why the export stopped; replaceable for tests.</summary>
        internal Action<string> ShowFailure { get; set; }

        private IReadOnlyList<PlateExportFile> Files() =>
            PlateExport.AllFiles(nest, nameBox.Text, PlateExport.FromFilterIndex(typeBox.SelectedIndex + 1));

        private void UpdateFiles()
        {
            // Still filling in the boxes.
            if (nest == null || typeBox.SelectedIndex < 0)
                return;
            var files = Files();
            var folderFound = Directory.Exists(folderBox.Text.Trim());
            filesLabel.Text = files.Count > 0 && !folderFound
                ? "Choose a folder to save in."
                : PlateExport.DescribeFiles(files);
            exportButton.Enabled = files.Count > 0 && folderFound;
        }

        private void Option_Changed(object sender, EventArgs e) => UpdateFiles();

        private void browseButton_Click(object sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = folderBox.Text.Trim(), UseDescriptionForTitle = true, Description = "Save the plates in" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                folderBox.Text = dialog.SelectedPath;
        }

        private async void exportButton_Click(object sender, EventArgs e) => await ExportAsync();

        internal async Task ExportAsync()
        {
            UpdateFiles();
            if (exporting || !exportButton.Enabled)
                return;
            var files = Files();
            var filterIndex = typeBox.SelectedIndex + 1;
            var folder = Path.GetFullPath(folderBox.Text.Trim());
            if (PlateExport.ReplaceQuestion(folder, files) is { } question && !(Confirm ?? AskToReplace)(question))
                return;

            Settings.Default.PlateExportFileType = (string)typeBox.SelectedItem;
            Settings.Default.PlateExportFolder = folder;
            Settings.Default.Save();

            SetExporting(true);
            progressBar.Maximum = files.Count;
            string failure = null;
            var exported = await PlateExport.ExportAllAsync(files.Count, async i =>
            {
                progressBar.Value = i;
                filesLabel.Text = $"Exporting {i + 1} of {files.Count}: {files[i].FileName}";
                // Plates are written on this thread, which owns them and draws the image; the pause
                // lets the progress show and Cancel be clicked between plates.
                await Task.Delay(1);
                if (stopRequested)
                    return false;
                var path = Path.Combine(folder, files[i].FileName);
                try
                {
                    write(files[i], path, filterIndex);
                    return true;
                }
                catch (Exception ex)
                {
                    failure = $"Could not export plate {files[i].Index + 1} to '{path}': {ex.Message}";
                    return false;
                }
            });
            SetExporting(false);

            if (exported > 0)
                Summary = PlateExport.Summarize(exported, files.Count, folder);
            if (failure != null)
            {
                (ShowFailure ?? TellFailure)(failure + Environment.NewLine + Environment.NewLine
                    + $"{exported} of {files.Count} plates were exported.");
                return;
            }
            DialogResult = exported == files.Count ? DialogResult.OK : DialogResult.Cancel;
        }

        private void SetExporting(bool value)
        {
            exporting = value;
            stopRequested = false;
            nameBox.Enabled = typeBox.Enabled = folderBox.Enabled = browseButton.Enabled = !value;
            progressBar.Value = 0;
            progressBar.Visible = value;
            cancelButton.Enabled = true;
            exportButton.Enabled = !value;
            if (!value)
                UpdateFiles();
        }

        // Cancel, Esc and the close box stop a running export; the window closes once it has stopped.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (exporting)
            {
                e.Cancel = true;
                stopRequested = true;
                cancelButton.Enabled = false;
            }
            base.OnFormClosing(e);
        }

        private bool AskToReplace(string question) =>
            MessageBox.Show(this, question, Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

        private void TellFailure(string message) =>
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }
}
