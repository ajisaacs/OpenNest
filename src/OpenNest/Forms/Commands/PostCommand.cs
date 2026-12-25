using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace OpenNest.Forms.Commands
{
    /// <summary>
    /// Posts a nest: prepares and configures the post, runs pre-post verification, asks for
    /// the output path and confirms multi-file overwrites before writing. The caller keeps the
    /// nest stable (busy and cutting-inspection guards) for the command's whole lifetime.
    /// </summary>
    internal sealed class PostCommand
    {
        private readonly IWin32Window owner;
        private readonly Nest nest;
        private readonly IPostProcessor postProcessor;
        private readonly PostSource source;

        public PostCommand(IWin32Window owner, Nest nest, IPostProcessor postProcessor, PostSource source)
        {
            this.owner = owner;
            this.nest = nest;
            this.postProcessor = postProcessor;
            this.source = source;
        }

        /// <summary>
        /// Posts the nest and stamps its plates as posted; true when the files were written and
        /// a stamp changed, so the nest needs saving.
        /// </summary>
        public bool Run() => Write() && Desktop.NestWorkflow.MarkPosted(nest);

        private bool Write()
        {
            // Every workstation posts with the same shared settings, re-read for each post.
            if (!SharedSettings.LoadPostSettings(owner, postProcessor))
                return false;

            if (postProcessor is IPostProcessorNestAware nestAware)
                nestAware.PrepareForNest(nest);

            // The assist gas and density the nest's machine holds, which a post cannot look up.
            var machineValues = MachineSettings.Source.PostValuesFor(nest);
            if (postProcessor is IPostProcessorMachineAware machineAware)
                machineAware.UseMachineValues(nest, machineValues);

            if (postProcessor is IPostProcessorSourceAware sourceAware)
                sourceAware.UseSource(nest, source);

            if (postProcessor is IConfigurablePostProcessor configurable)
            {
                using var configForm = new PostProcessorConfigForm(configurable);
                if (configForm.ShowDialog(owner) != DialogResult.OK)
                    return false;
            }

            // A common line cut once needs a post that writes it; none falls back to cutting it twice.
            try
            {
                CNC.CommonLineCuts.EnsurePostable(nest, postProcessor);
            }
            catch (InvalidOperationException ex)
            {
                MessageBox.Show(owner, ex.Message, postProcessor.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            // Verification runs fresh on every attempt; its consent never outlives this call.
            using (var verification = new PostVerificationForm(nest, postProcessor, machineValues))
            {
                if (verification.ShowDialog(owner) != DialogResult.OK)
                    return false;
            }

            using var dialog = new SaveFileDialog();
            dialog.Filter = "CNC File (*.cnc) | *.cnc";
            dialog.FileName = nest.Name;

            if (dialog.ShowDialog(owner) != DialogResult.OK)
                return false;

            var path = dialog.FileName;
            if (postProcessor is IMultiFilePostProcessor multiFile)
                return PostMultiFile(multiFile, path);

            try
            {
                postProcessor.Post(nest, path);
            }
            catch (Exception ex)
                when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(owner, ex.Message, postProcessor.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            return true;
        }

        private bool PostMultiFile(IMultiFilePostProcessor multiFile, string path)
        {
            var files = multiFile.GetOutputFiles(nest, path);
            if (!ConfirmOverwrite(files, path))
                return false;

            try
            {
                postProcessor.Post(nest, path);
            }
            catch (Exception ex)
                when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(
                    owner,
                    ex.Message,
                    postProcessor.Name,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning
                );
                return false;
            }

            if (files.Count > 1)
                MessageBox.Show(
                    owner,
                    $"Saved {files.Count} programs, one per sheet:\n\n"
                        + string.Join("\n", files.Select(Path.GetFileName))
                        + $"\n\nin {Path.GetDirectoryName(path)}",
                    postProcessor.Name,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            return true;
        }

        /// <summary>
        /// The save dialog only checks the chosen name; ask before replacing any
        /// other existing file a multi-file post will write.
        /// </summary>
        private bool ConfirmOverwrite(IReadOnlyList<string> files, string chosenPath)
        {
            var existing = files
                .Where(f => File.Exists(f) && !string.Equals(f, chosenPath, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (existing.Count == 0)
                return true;

            var answer = MessageBox.Show(
                owner,
                "These files already exist and will be replaced:\n\n"
                    + string.Join("\n", existing.Select(Path.GetFileName))
                    + "\n\nReplace them?",
                "Confirm Save",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning
            );
            return answer == DialogResult.Yes;
        }
    }
}
