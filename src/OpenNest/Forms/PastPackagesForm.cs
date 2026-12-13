using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;

namespace OpenNest.Forms
{
    /// <summary>
    /// File &gt; Past Packages: the packages exported with generic part names and what each part
    /// was really called, found by either name. See docs/nest-packages.md.
    /// </summary>
    internal partial class PastPackagesForm : Form
    {
        private readonly ExportedPackageLog log;
        private int searches;
        private string shownSearch = "";
        private Font boldFont;

        public PastPackagesForm(ExportedPackageLog log)
        {
            InitializeComponent();
            this.log = log ?? throw new ArgumentNullException(nameof(log));
        }

        internal ExportedPackage SelectedPackage =>
            packagesListView.SelectedItems.Count == 1 ? packagesListView.SelectedItems[0].Tag as ExportedPackage : null;

        /// <summary>Where to save the list of names, given a suggested file name; null cancels. Replaceable for tests.</summary>
        internal Func<string, string> ChooseFile { get; set; }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            RefreshPackages();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            searchTimer.Stop();
            base.OnFormClosed(e);
            boldFont?.Dispose();
        }

        /// <summary>Searches with the text in the Find box; a later search replaces an unfinished one.</summary>
        internal async void RefreshPackages()
        {
            searchTimer.Stop();
            var number = ++searches;
            var search = findBox.Text.Trim();
            statusLabel.Text = "Searching...";
            var found = await log.SearchAsync(search);
            if (IsDisposed || number != searches)
                return;
            shownSearch = search;
            ShowPackages(found);
        }

        private void ShowPackages(ExportedPackageSearch found)
        {
            var selected = SelectedPackage?.Id;
            packagesListView.BeginUpdate();
            packagesListView.Items.Clear();
            foreach (var package in found.Packages)
                packagesListView.Items.Add(new ListViewItem(new[]
                {
                    package.ExportedAt.ToLocalTime().ToString("g"),
                    package.Name,
                    package.Parts.Count.ToString(),
                    package.ReplacementCustomer switch { null => "Real customer", "" => "None", var shown => shown },
                    package.ExportedBy,
                })
                {
                    Tag = package,
                });
            packagesListView.EndUpdate();

            var rows = packagesListView.Items.Cast<ListViewItem>().ToList();
            var row = rows.Find(r => ((ExportedPackage)r.Tag).Id == selected) ?? rows.FirstOrDefault();
            if (row != null)
            {
                row.Selected = true;
                row.EnsureVisible();
            }
            ShowParts();

            statusLabel.Text = found.Problem != null ? $"Showing only packages kept on this PC: {found.Problem}"
                : found.Waiting > 0 ? $"{Count(found)} ({found.Waiting} only on this PC: the nest server has not taken them yet)"
                : Count(found);
            toolTip.SetToolTip(statusLabel, statusLabel.Text);
        }

        private string Count(ExportedPackageSearch found)
        {
            var count = found.Packages.Count;
            if (count == 0)
                return shownSearch.Length == 0 ? "No packages with generic part names yet." : "Nothing found.";
            if (count < found.Total)
                return $"The newest {count} of {found.Total} packages. Type in Find to narrow them down.";
            return count == 1 ? "1 package" : $"{count} packages";
        }

        // Parts the search found are bold, and the first is scrolled to: a package may hold hundreds.
        private void ShowParts()
        {
            var package = SelectedPackage;
            ListViewItem first = null;
            partsListView.BeginUpdate();
            partsListView.Items.Clear();
            foreach (var part in package?.Parts ?? new List<ExportedPackagePart>())
            {
                var row = new ListViewItem(new[]
                {
                    part.Name, part.OriginalName, part.Customer, part.Nests, part.Material, part.Thickness, part.Quantity.ToString(),
                });
                if (shownSearch.Length > 0 && part.Matches(shownSearch))
                {
                    row.Font = boldFont ??= new Font(partsListView.Font, FontStyle.Bold);
                    first ??= row;
                }
                partsListView.Items.Add(row);
            }
            partsListView.EndUpdate();
            first?.EnsureVisible();
            saveButton.Enabled = package != null;
        }

        private void FindBox_TextChanged(object sender, EventArgs e)
        {
            // Searches once typing pauses, not at each letter.
            searchTimer.Stop();
            searchTimer.Start();
        }

        private void SearchTimer_Tick(object sender, EventArgs e) => RefreshPackages();

        private void PackagesListView_SelectedIndexChanged(object sender, EventArgs e) => ShowParts();

        private void PartsListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (!e.Control || e.KeyCode != Keys.C || partsListView.SelectedItems.Count == 0)
                return;
            Clipboard.SetText(string.Join(Environment.NewLine, partsListView.SelectedItems.Cast<ListViewItem>()
                .Select(row => string.Join("\t", row.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(cell => cell.Text)))));
            e.Handled = true;
        }

        private void SaveButton_Click(object sender, EventArgs e)
        {
            if (SelectedPackage is not { } package)
                return;
            var path = (ChooseFile ?? AskForFile)(Path.GetFileName(NestPackage.NameListPath(package.Name + ".zip")));
            if (path == null)
                return;
            try
            {
                NestPackage.WriteNameList(path, package);
                statusLabel.Text = $"Saved {path}";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                MessageBox.Show(this, ex.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private string AskForFile(string suggested)
        {
            using var dialog = new SaveFileDialog
            {
                FileName = suggested,
                Filter = "Excel workbook (*.xlsx)|*.xlsx",
                DefaultExt = "xlsx",
            };
            return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        private void CloseButton_Click(object sender, EventArgs e) => Close();
    }
}
