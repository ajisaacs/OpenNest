using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Data;

namespace OpenNest.Forms
{
    public partial class MainForm
    {
        private const Keys RecentNestsKey = Keys.R;

        private readonly RecentNests recentNests = new(RecentNests.DefaultDirectory);
        private readonly ToolStripMenuItem recentNestsMenu = new("Recent Nests...")
        {
            Name = "mnuFileRecentNests",
            ShortcutKeyDisplayString = "R",
        };

        private void InitializeRecentNestsMenu()
        {
            recentNestsMenu.Click += RecentNests_Click;
            mnuFile.DropDownItems.Insert(mnuFile.DropDownItems.IndexOf(mnuFileOpen) + 1, recentNestsMenu);
        }

        /// <summary>
        /// Handles R, which opens Recent Nests. A control that takes typed letters keeps it, and so
        /// does an open menu, where a letter picks a command.
        /// </summary>
        private bool ProcessRecentNestsKey(Message msg, Keys keyData)
        {
            if (keyData != RecentNestsKey || Control.FromChildHandle(msg.HWnd) is ToolStrip
                || TakesLetters(FocusedControl()))
                return false;
            _ = ShowRecentNestsAsync();
            return true;
        }

        /// <summary>
        /// True for controls where a letter is typed or picks an entry: those that keep their own
        /// undo, every drop-down list and a grid that starts editing at a keystroke.
        /// </summary>
        internal static bool TakesLetters(Control focused) =>
            KeepsOwnUndo(focused) || focused is ComboBox or DataGridView { ReadOnly: false };

        private async void RecentNests_Click(object sender, EventArgs e) => await ShowRecentNestsAsync();

        internal async Task ShowRecentNestsAsync()
        {
            if (storage.IsOpening)
                return;
            using var dialog = new RecentNestsForm(recentNests, NestStorage.Settings);
            var result = ShowRecentNestsDialog(dialog);
            if (result == DialogResult.Retry)
                Open_Click(this, EventArgs.Empty);
            else if (result == DialogResult.OK)
                await OpenRecentAsync(dialog.ChosenNest);
        }

        /// <summary>Opens <paramref name="recent"/>, or shows its tab when it is open already.</summary>
        internal async Task OpenRecentAsync(RecentNest recent)
        {
            var open = MdiChildren.OfType<EditNestForm>().FirstOrDefault(form => recent.IsSameNest(form.RecentNest));
            if (open != null)
                open.Activate();
            else if (recent.IsOnServer)
                await storage.OpenAsync(recent.ServerId, LoadServerNest);
            else if (File.Exists(recent.FilePath))
                OpenRecentFile(recent.FilePath);
            else if (ConfirmRemoveMissing(recent))
                recentNests.Remove(recent);
        }

        private void OpenRecentFile(string path)
        {
            try
            {
                OpenNestFile(path);
            }
            catch (Exception ex)
            {
                storage.ShowError("open", ex);
            }
        }

        private void RememberFile(EditNestForm form, string path) =>
            Remember(form, RecentNest.ForFile(path, DateTime.UtcNow));

        // Without a server address there is nowhere to open the nest from again.
        private void RememberServerNest(EditNestForm form, string serverUrl)
        {
            if (!string.IsNullOrWhiteSpace(serverUrl))
                Remember(form, RecentNest.ForServer(form.Document.RemoteId, serverUrl, form.Nest.Name, DateTime.UtcNow));
        }

        /// <summary>Puts the nest in <paramref name="form"/> first in Recent Nests, pictured as it is now.</summary>
        private void Remember(EditNestForm form, RecentNest recent)
        {
            form.RecentNest = recent;
            recentNests.Add(recent, NestPicture.Render(form.Nest));
        }

        /// <summary>Shows the window; internal so tests drive it without a modal loop.</summary>
        internal virtual DialogResult ShowRecentNestsDialog(RecentNestsForm dialog) => dialog.ShowDialog(this);

        /// <summary>Asks about a file that is gone; internal so tests answer without a dialog.</summary>
        internal virtual bool ConfirmRemoveMissing(RecentNest recent) =>
            MessageBox.Show(this,
                $"This nest can't be found. It may have been moved, renamed or deleted, or its drive "
                + $"may not be connected.\n\n{recent.FilePath}\n\nRemove it from Recent Nests?",
                "Recent Nests", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
    }
}
