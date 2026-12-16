using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using OpenNest.Forms.Commands;

namespace OpenNest.Forms
{
    /// <summary>
    /// File-mode Import BOM with Nest after creating ticked: once the dialog has closed, Auto
    /// Nest runs on each nest it made, in its own tab and in the dialog's order, as Make Nests
    /// does for a release (<see cref="NestInTabAsync"/>). Stop in the progress window, or
    /// switching tabs, leaves that nest and the ones after it as created, for the operator to
    /// nest. Nothing is saved: the nests are new, unsaved tabs either way.
    /// </summary>
    public partial class MainForm
    {
        private const string ImportBomCaption = "Import BOM";

        /// <summary>
        /// Says what the operator needs to know about the imported nests' Auto Nest (parts left to
        /// place, clamps removed, or that it did not run); replaced by tests, which cannot wait
        /// on a message box.
        /// </summary>
        internal Action<string> ShowImportNestingNotes { get; set; }

        /// <summary>
        /// The Import BOM dialog's run in this window: the nests it creates open as tabs here
        /// and, with Nest after creating ticked, are nested once <paramref name="show"/> returns
        /// (the dialog has closed).
        /// </summary>
        internal async Task RunImportBomAsync(BomImportForm form, Action<BomImportForm> show)
        {
            ArgumentNullException.ThrowIfNull(form);
            ArgumentNullException.ThrowIfNull(show);
            form.ShowNest = OpenNewNest;
            show(form);
            if (form.NestAfterCreate && form.CreatedNests.Count > 0)
                await NestImportedAsync(form.CreatedNests);
        }

        /// <summary>Opens a nest just made (Import BOM) in a tab of its own, like the nests beside it.</summary>
        internal void OpenNewNest(Nest nest)
        {
            ArgumentNullException.ThrowIfNull(nest);
            LoadNest(nest, ActiveMdiChild?.WindowState ?? FormWindowState.Maximized);
        }

        /// <summary>
        /// Runs Auto Nest on each of <paramref name="nests"/> that is open in a tab, one at a
        /// time, and then says which of them still have parts to place.
        /// </summary>
        internal async Task NestImportedAsync(IReadOnlyList<Nest> nests)
        {
            ArgumentNullException.ThrowIfNull(nests);
            var notes = new List<string>();
            // A fill's progress window leaves the File menu within reach.
            if (IsJobRunning)
            {
                Notify(new[] { "Auto Nest did not run on the new nests: another nesting job is running. "
                    + "Run Auto Nest on each nest once it has finished." });
                return;
            }

            var stopped = false;
            // As for Make Nests: the nests are not edited while Auto Nest goes through them.
            SetNestingLockout(true);
            try
            {
                foreach (var nest in nests)
                {
                    var tab = TabOf(nest);
                    if (tab == null)
                        continue;
                    tab.Activate();
                    try
                    {
                        var renested = await NestInTabAsync(tab, null, CancellationToken.None);
                        if (!renested.Nested || nest.Drawings.Any(d => !d.IsCutOff && d.Quantity.Remaining > 0))
                            notes.Add($"{nest.Name}: {renested.Note}");
                        // As Auto Nest says once a layout is kept.
                        if (AutoNestCommand.ClampRemovalNotice(nest, nest.Plates) is { } removed)
                            notes.Add($"{nest.Name}: {removed}");
                    }
                    catch (OperationCanceledException)
                    {
                        stopped = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        notes.Add($"{nest.Name}: nesting error: {ex.Message}");
                    }
                }
            }
            finally
            {
                SetNestingLockout(false);
            }

            // A stopped run leaves the operator on the nest they stopped.
            if (!stopped && nests.Count > 0)
                TabOf(nests[0])?.Activate();
            Notify(notes);
        }

        private void Notify(IReadOnlyCollection<string> notes)
        {
            if (notes.Count > 0)
                (ShowImportNestingNotes ?? ShowImportNestingNotesBox)(string.Join("\n\n", notes));
        }

        private EditNestForm TabOf(Nest nest) =>
            MdiChildren.OfType<EditNestForm>().FirstOrDefault(f => !f.IsDisposed && ReferenceEquals(f.Nest, nest));

        private void ShowImportNestingNotesBox(string notes) =>
            MessageBox.Show(this, notes, ImportBomCaption, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
