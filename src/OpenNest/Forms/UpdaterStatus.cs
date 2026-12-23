using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace OpenNest.Forms
{
    /// <summary>
    /// Background and on-demand (Help > Check for Updates) update checks (GitHub Releases,
    /// or the per-machine feed URL from the Options dialog), the status-bar version label
    /// and the green arrow beside it that announces a downloaded update, its tooltip naming
    /// the versions. Never restarts on its own: it restarts only when the user clicks the
    /// arrow and confirms. A download left unapplied installs at the next startup
    /// (Velopack's default auto-apply in <see cref="MainApp"/>).
    /// </summary>
    internal sealed class UpdaterStatus : IDisposable
    {
        private readonly Form owner;
        private readonly UpdaterService updater = new();
        private const string ReleasesUrl = "https://github.com/ajisaacs/OpenNest/releases";

        // Drawn at twice the strip's 16-pixel image size and scaled down to it, which smooths its edges.
        private const int ArrowSize = 32;

        private readonly ToolStripStatusLabel label;
        private readonly Bitmap arrow;
        private bool checking;

        public UpdaterStatus(Form owner, StatusStrip statusStrip)
        {
            this.owner = owner;
            arrow = DrawArrow(ArrowSize);
            label = new ToolStripStatusLabel
            {
                Name = "updateStatusLabel",
                Visible = false,
                Image = arrow,
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                ImageScaling = ToolStripItemImageScaling.SizeToFit,
                Padding = new Padding(2, 0, 2, 0),
            };
            label.Click += Label_Click;
            // A hand over the arrow says it can be clicked.
            label.MouseEnter += (_, _) => statusStrip.Cursor = Cursors.Hand;
            // Reset rather than set Default, so the strip follows the form's wait cursor again.
            label.MouseLeave += (_, _) => statusStrip.ResetCursor();
            statusStrip.Items.Add(label);

            statusStrip.Items.Add(new ToolStripStatusLabel
            {
                Text = MainStatusText.Version(CurrentVersion),
                ToolTipText = MainStatusText.VersionToolTip,
                ForeColor = SystemColors.GrayText,
            });

            updater.UpdateReady += version =>
            {
                if (owner.IsHandleCreated)
                    owner.BeginInvoke(new Action(() => ShowUpdateReady(version)));
            };
        }

        public string CurrentVersion => updater.CurrentVersion;

        public void Start() => updater.Start();

        /// <summary>Checks for an update now and reports the outcome; offers a restart when one is ready.</summary>
        public async void CheckForUpdates()
        {
            if (checking)
                return;

            checking = true;
            var previousCursor = owner.Cursor;
            owner.Cursor = Cursors.WaitCursor;
            UpdaterService.CheckResult result;
            try
            {
                result = await updater.CheckNowAsync();
            }
            finally
            {
                owner.Cursor = previousCursor;
                checking = false;
            }

            switch (result)
            {
                case UpdaterService.CheckResult.UpdateReady:
                    ShowUpdateReady(updater.PendingVersion);
                    PromptRestart($"OpenNest {updater.PendingVersion} has been downloaded. Restart now to apply it? Any unsaved nest will be lost.");
                    break;

                case UpdaterService.CheckResult.UpToDate:
                    MessageBox.Show(owner, $"OpenNest {CurrentVersion} is the latest version.",
                        "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    break;

                case UpdaterService.CheckResult.Failed:
                    MessageBox.Show(owner, "Could not reach the update source. Check the network connection and try again.",
                        "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    break;

                case UpdaterService.CheckResult.NotInstalled:
                    var open = MessageBox.Show(owner,
                        $"This copy of OpenNest ({CurrentVersion}) was not installed with the OpenNest installer, so it cannot update itself.\n\nOpen the releases page to download the latest version?",
                        "Check for Updates", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                    if (open == DialogResult.Yes)
                        OpenReleasesPage();
                    break;
            }
        }

        public void ShowAbout()
        {
            MessageBox.Show(owner, $"OpenNest {CurrentVersion}\n\n{ReleasesUrl}",
                "About OpenNest", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        public void Dispose()
        {
            updater.Dispose();
            // The strip outlives this object while the main form tears down (closing a running
            // simulator pumps messages then), so take the arrow off the label before freeing it.
            label.Image = null;
            arrow.Dispose();
        }

        private void Label_Click(object sender, EventArgs e)
        {
            if (!updater.HasPendingUpdate)
                return;

            PromptRestart("An OpenNest update has been downloaded. Restart now to apply it? Any unsaved nest will be lost.");
        }

        private void PromptRestart(string message)
        {
            var result = MessageBox.Show(owner, message, "Update ready", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (result == DialogResult.Yes)
                updater.ApplyAndRestart();
        }

        private void OpenReleasesPage()
        {
            try
            {
                Process.Start(new ProcessStartInfo(ReleasesUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show(owner, $"Could not open {ReleasesUrl}: {ex.Message}",
                    "Check for Updates", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void ShowUpdateReady(string version)
        {
            // The text is not drawn; screen readers and UI automation read it.
            label.Text = ReadyText(version);
            label.AccessibleName = label.Text;
            label.ToolTipText = ReadyToolTip(version, CurrentVersion);
            label.Visible = true;
        }

        /// <summary>The arrow's name for screen readers, e.g. "Update 0.9.1 ready".</summary>
        internal static string ReadyText(string version) => $"Update {version} ready";

        /// <summary>
        /// The arrow's tooltip: the version waiting, the one running, and that it installs at
        /// the next start if the user does not restart for it now.
        /// </summary>
        internal static string ReadyToolTip(string version, string currentVersion) =>
            $"OpenNest {version} is ready to install (you have {currentVersion})." + Environment.NewLine
            + "Click to restart and install it now; save your work first." + Environment.NewLine
            + "Otherwise it installs the next time OpenNest starts.";

        /// <summary>A green up arrow, <paramref name="size"/> pixels square, on a clear background.</summary>
        internal static Bitmap DrawArrow(int size)
        {
            var bitmap = new Bitmap(size, size);
            using var g = Graphics.FromImage(bitmap);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // A triangular head over a square-ended shaft, in fractions of the size.
            PointF At(float x, float y) => new(x * size, y * size);
            var outline = new[]
            {
                At(0.50f, 0.06f), // tip
                At(0.92f, 0.50f),
                At(0.66f, 0.50f),
                At(0.66f, 0.94f),
                At(0.34f, 0.94f),
                At(0.34f, 0.50f),
                At(0.08f, 0.50f),
            };
            using var fill = new SolidBrush(Color.FromArgb(0x2E, 0xA0, 0x43));
            using var edge = new Pen(Color.FromArgb(0x1A, 0x6E, 0x2B), size / 16f) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
            g.FillPolygon(fill, outline);
            g.DrawPolygon(edge, outline);
            return bitmap;
        }
    }
}
