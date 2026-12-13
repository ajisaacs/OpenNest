using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;
using OpenNest.Properties;

namespace OpenNest.Forms
{
    /// <summary>
    /// File &gt; Export Package: the options for one nest's package (part files, a part list with
    /// quantities and the nest report in a zip), with the names each part will have and what to
    /// check before sending it. See docs/nest-packages.md.
    /// </summary>
    public partial class ExportPackageForm : Form
    {
        private readonly Nest nest;
        private readonly IReadOnlyList<MachineConfig> machines;
        // What the dialog itself last filled in: typing over either keeps the user's choice.
        private string suggestedName;
        private bool marksChosen;
        private bool updating;
        private IReadOnlyList<ExportedPackageName> usedNames = Array.Empty<ExportedPackageName>();

        public ExportPackageForm(Nest nest, IReadOnlyList<MachineConfig> machines, string folder)
        {
            this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
            this.machines = machines ?? Array.Empty<MachineConfig>();
            InitializeComponent();

            updating = true;
            suggestedName = NestPackagePlan.FileSafe(nest.Name);
            nameBox.Text = suggestedName;
            folderBox.Text = folder ?? "";
            foreach (var part in NestPackagePlan.Build(new[] { nest }, new NestPackageOptions { Name = suggestedName }, this.machines).Parts)
                partsGrid.Rows[partsGrid.Rows.Add(true, part.OriginalName, part.Name, part.Quantity, part.SmallHoles)].Tag = part.Drawing;
            updating = false;
            UpdatePlan();
        }

        private ExportPackageForm()
        {
            InitializeComponent();
        }

        /// <summary>The package written when the dialog closed with OK.</summary>
        public NestPackageResult Result { get; private set; }

        /// <summary>Reads the names of past packages, to warn when one is used again; null skips it.</summary>
        internal Func<Task<IReadOnlyList<ExportedPackageName>>> LoadUsedNames { get; set; }

        /// <summary>Asks before replacing files; replaceable for tests.</summary>
        internal Func<string, bool> Confirm { get; set; }

        /// <summary>Shows why the export failed; replaceable for tests.</summary>
        internal Action<string> ShowFailure { get; set; }

        /// <summary>The options as chosen.</summary>
        internal NestPackageOptions Options => new()
        {
            Name = nameBox.Text.Trim(),
            GenericPartNames = genericBox.Checked,
            ReplacementCustomer = customerCheck.Checked ? customerBox.Text.Trim() : null,
            IncludeReports = reportsBox.Checked,
            IncludeNotes = reportsBox.Checked && notesBox.Checked,
            IncludeMarks = marksBox.Checked,
            Exclude = partsGrid.Rows.Cast<DataGridViewRow>()
                .Where(row => row.Cells[includeColumn.Index].Value is false)
                .Select(row => (string)row.Cells[partColumn.Index].Value)
                .ToList(),
        };

        /// <summary>Why Export is disabled; blank when the package can be written.</summary>
        internal string Problem => problemLabel.Text;

        // The server may take seconds to answer, so the dialog is usable meanwhile.
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (LoadUsedNames == null)
                return;
            var names = await LoadUsedNames();
            if (IsDisposed)
                return;
            usedNames = names;
            UpdatePlan();
        }

        // Names, problems and warnings as the package would have them now.
        private void UpdatePlan()
        {
            if (updating)
                return;
            updating = true;
            var options = Options;
            notesBox.Enabled = reportsBox.Checked;
            customerBox.Enabled = customerCheck.Checked;

            var plan = NestPackagePlan.Build(new[] { nest }, options, machines);
            foreach (DataGridViewRow row in partsGrid.Rows)
                row.Cells[packageNameColumn.Index].Value =
                    plan.PartOf((Drawing)row.Tag)?.Name ?? "";
            var usedName = options.GenericPartNames ? ExportedPackageLog.UsedNameWarning(usedNames, options.Name) : null;
            warningsBox.Lines = plan.Warnings.Prepend(usedName).Where(w => w != null).ToArray();

            problemLabel.Text = NestPackage.Problem(options, plan)
                ?? (Directory.Exists(folderBox.Text.Trim()) ? "" : "Choose a folder to save in.");
            exportButton.Enabled = problemLabel.Text.Length == 0;
            updating = false;
        }

        private void Option_Changed(object sender, EventArgs e) => UpdatePlan();

        private void nameBox_TextChanged(object sender, EventArgs e) => UpdatePlan();

        private void Hide_Changed(object sender, EventArgs e)
        {
            if (updating)
                return;
            var options = Options;
            updating = true;
            // The nest's own name would give it away, so a name nobody typed follows the choice.
            if (nameBox.Text == suggestedName)
            {
                suggestedName = options.IsAnonymous
                    ? NestPackageOptions.NeutralName(DateTime.Now)
                    : NestPackagePlan.FileSafe(nest.Name);
                nameBox.Text = suggestedName;
            }
            if (!marksChosen)
                marksBox.Checked = !options.GenericPartNames;
            updating = false;
            UpdatePlan();
        }

        private void marksBox_CheckedChanged(object sender, EventArgs e)
        {
            if (updating)
                return;
            marksChosen = true;
            UpdatePlan();
        }

        private void partsGrid_CurrentCellDirtyStateChanged(object sender, EventArgs e)
        {
            // A check box reports its change only when its cell is left; take it as it is clicked.
            if (partsGrid.IsCurrentCellDirty)
                partsGrid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        }

        private void partsGrid_CellValueChanged(object sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && e.ColumnIndex == includeColumn.Index)
                UpdatePlan();
        }

        private void browseButton_Click(object sender, EventArgs e)
        {
            using var dialog = new FolderBrowserDialog { SelectedPath = folderBox.Text.Trim(), UseDescriptionForTitle = true, Description = "Save the package in" };
            if (dialog.ShowDialog(this) == DialogResult.OK)
                folderBox.Text = dialog.SelectedPath;
        }

        private void exportButton_Click(object sender, EventArgs e) => Export();

        internal void Export()
        {
            UpdatePlan();
            if (!exportButton.Enabled)
                return;
            var options = Options;
            var path = Path.Combine(Path.GetFullPath(folderBox.Text.Trim()), options.Name + ".zip");
            var existing = NestPackage.ExistingFiles(path, options);
            if (existing.Count > 0 && !(Confirm ?? AskToReplace)(
                "Replace what is there already?" + Environment.NewLine + Environment.NewLine
                    + string.Join(Environment.NewLine, existing)))
                return;

            UseWaitCursor = true;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                Result = NestPackage.Write(new[] { nest }, options, machines, DateTimeOffset.Now, path);
            }
            catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or InvalidDataException
                or IOException or UnauthorizedAccessException or ArgumentException)
            {
                UseWaitCursor = false;
                (ShowFailure ?? TellFailure)(ex.Message);
                return;
            }
            UseWaitCursor = false;
            Settings.Default.PackageFolder = Path.GetDirectoryName(path);
            Settings.Default.Save();
            DialogResult = DialogResult.OK;
        }

        private bool AskToReplace(string question) =>
            MessageBox.Show(this, question, "Export Package", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

        private void TellFailure(string message) =>
            MessageBox.Show(this, message, "Export Package", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }
}
