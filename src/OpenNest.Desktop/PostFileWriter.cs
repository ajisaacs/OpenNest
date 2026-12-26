using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenNest.Desktop;

/// <summary>
/// Posts a nest so that its folder only ever holds whole programs. A program watching that folder
/// may send a file to a machine the moment it appears, so the post writes to a temporary folder
/// first and each program is then copied under a temporary name and renamed.
/// </summary>
public static class PostFileWriter
{
    /// <summary>
    /// The files posting <paramref name="nest"/> to <paramref name="path"/> writes.
    /// </summary>
    public static IReadOnlyList<string> OutputFiles(IPostProcessor post, Nest nest, string path) =>
        post is IMultiFilePostProcessor multiFile ? multiFile.GetOutputFiles(nest, path) : [path];

    /// <summary>
    /// Writes the programs and returns their paths. Only the files in <paramref name="replaceable"/>,
    /// which the user agreed to replace, are overwritten; any other existing one stops the post.
    /// A refused post writes nothing.
    /// </summary>
    public static IReadOnlyList<string> Write(
        IPostProcessor post, Nest nest, string path, IReadOnlyCollection<string> replaceable)
    {
        ArgumentNullException.ThrowIfNull(post);
        ArgumentNullException.ThrowIfNull(replaceable);
        var targets = OutputFiles(post, nest, path);
        var staging = Directory.CreateTempSubdirectory("OpenNest-post-").FullName;
        try
        {
            var stagedPath = Path.Combine(staging, Path.GetFileName(path));
            var staged = OutputFiles(post, nest, stagedPath);
            post.Post(nest, stagedPath);
            Publish(staged, targets, replaceable);
            return targets;
        }
        finally
        {
            TryDelete(() => Directory.Delete(staging, recursive: true));
        }
    }

    private static void Publish(
        IReadOnlyList<string> staged,
        IReadOnlyList<string> targets,
        IReadOnlyCollection<string> replaceable)
    {
        var unexpected = targets.FirstOrDefault(file => File.Exists(file) && !replaceable.Contains(file));
        if (unexpected != null)
            throw new IOException(
                $"{Path.GetFileName(unexpected)} appeared in the folder while posting. Post again.");

        var suffix = $".{Guid.NewGuid():N}.tmp";
        var written = 0;
        try
        {
            for (var i = 0; i < targets.Count; i++)
                File.Copy(staged[i], targets[i] + suffix);
            for (; written < targets.Count; written++)
                Rename(targets[written] + suffix, targets[written], replaceable);
        }
        catch (Exception ex)
            when (written > 0 && (ex is IOException or UnauthorizedAccessException))
        {
            throw new IOException(PartlyWritten(targets, written) + ex.Message, ex);
        }
        finally
        {
            foreach (var target in targets.Skip(written))
                TryDelete(() => File.Delete(target + suffix));
        }
    }

    private static void Rename(string from, string to, IReadOnlyCollection<string> replaceable) =>
        File.Move(from, to, overwrite: replaceable.Contains(to));

    private static string PartlyWritten(IReadOnlyList<string> targets, int written) =>
        $"Only {written} of {targets.Count} programs were written: "
            + $"{string.Join(", ", targets.Take(written).Select(Path.GetFileName))}.\n\n";

    // Leftovers are harmless, and a failed cleanup must not hide the result of the post.
    private static void TryDelete(Action delete)
    {
        try
        {
            delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
