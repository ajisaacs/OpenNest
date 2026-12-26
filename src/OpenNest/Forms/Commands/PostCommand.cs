using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using OpenNest.Data;
using OpenNest.Desktop;

namespace OpenNest.Forms.Commands
{
    /// <summary>
    /// Posts a nest: prepares and configures the post, runs pre-post verification, which also
    /// settles the output path and any program it replaces, then writes. The caller keeps the nest
    /// stable (busy and cutting-inspection guards) for the command's whole lifetime.
    /// </summary>
    internal sealed class PostCommand
    {
        private readonly IWin32Window owner;
        private readonly Nest nest;
        private readonly IPostProcessor postProcessor;
        private readonly PostSource source;
        private readonly bool isMachinesPost;

        /// <param name="isMachinesPost">False when the nest's machine posts with another post.</param>
        public PostCommand(
            IWin32Window owner, Nest nest, IPostProcessor postProcessor, PostSource source, bool isMachinesPost)
        {
            this.isMachinesPost = isMachinesPost;
            this.owner = owner;
            this.nest = nest;
            this.postProcessor = postProcessor;
            this.source = source;
        }

        /// <summary>The programs written; empty until <see cref="Run"/> returns.</summary>
        public IReadOnlyList<string> Posted { get; private set; } = [];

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
            var folders = new PostFolders(PostFolders.DefaultPath);
            var destination = new PostDestination(nest, postProcessor, folders, isMachinesPost);
            using (var verification = new PostVerificationForm(nest, postProcessor, machineValues, destination))
            {
                return verification.ShowDialog(owner) == DialogResult.OK
                    && WriteFiles(verification.OutputPath, verification.Replaceable);
            }
        }

        private bool WriteFiles(string path, IReadOnlyList<string> replaceable)
        {
            try
            {
                Posted = PostFileWriter.Write(postProcessor, nest, path, replaceable);
            }
            catch (Exception ex)
                when (ex is InvalidOperationException or IOException or UnauthorizedAccessException)
            {
                MessageBox.Show(owner, ex.Message, postProcessor.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            if (Posted.Count > 1)
                MessageBox.Show(
                    owner,
                    $"Saved {Posted.Count} programs, one per sheet:\n\n"
                        + string.Join("\n", Posted.Select(Path.GetFileName))
                        + $"\n\nin {Path.GetDirectoryName(path)}",
                    postProcessor.Name,
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information
                );
            return true;
        }
    }
}
