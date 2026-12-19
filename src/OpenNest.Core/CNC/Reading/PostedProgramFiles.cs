using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenNest.CNC.Reading;

/// <summary>Finds the post that reads a program file among the loaded posts, and reads it.</summary>
public static class PostedProgramFiles
{
    /// <summary>How much of a file <see cref="IPostedProgramReader.Recognize"/> sees.</summary>
    public const int HeadLength = 8192;

    /// <summary>
    /// True when one of <paramref name="posts"/> reads files with <paramref name="path"/>'s
    /// extension.
    /// </summary>
    public static bool IsReadable(IEnumerable<IPostProcessor> posts, string path)
    {
        var extension = Path.GetExtension(path ?? "");
        return extension.Length > 0 && posts.OfType<IPostedProgramReader>().Any(reader =>
            reader.ReadableExtensions.Any(ext => ext.Equals(extension, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>
    /// The post that reads <paramref name="path"/>: the one named <paramref name="postName"/>, or,
    /// with no name, the reader most sure of the file's dialect. Null with the reason in
    /// <paramref name="error"/> when none can.
    /// </summary>
    public static IPostProcessor FindReader(IReadOnlyCollection<IPostProcessor> posts, string path, string postName,
        out string error)
    {
        error = null;
        var readers = posts.Where(post => post is IPostedProgramReader).ToList();
        if (readers.Count == 0)
        {
            error = "no loaded post reads programs back.";
            return null;
        }

        if (!string.IsNullOrWhiteSpace(postName))
        {
            var named = posts.FirstOrDefault(post => post.Name.Equals(postName.Trim(), StringComparison.OrdinalIgnoreCase));
            if (named == null)
                error = $"post '{postName}' not found. Posts that read programs: {string.Join(", ", readers.Select(r => r.Name))}.";
            else if (named is not IPostedProgramReader)
            {
                error = $"post '{named.Name}' does not read programs back. Posts that do: {string.Join(", ", readers.Select(r => r.Name))}.";
                named = null;
            }
            return named;
        }

        var head = ReadHead(path);
        var best = readers
            .Select(post => (Post: post, Score: ((IPostedProgramReader)post).Recognize(head)))
            .OrderByDescending(entry => entry.Score)
            .First();
        if (best.Score <= 0)
        {
            error = $"no loaded post recognizes '{Path.GetFileName(path)}' as its program. Name the post that wrote it. Posts that read programs: {string.Join(", ", readers.Select(r => r.Name))}.";
            return null;
        }
        return best.Post;
    }

    /// <summary>
    /// Reads <paramref name="path"/> with <paramref name="reader"/>. The file is read once, and
    /// <see cref="PostedProgram.Sha256"/> is the hash of exactly the bytes parsed.
    /// </summary>
    /// <exception cref="PostedProgramReadException">The file is not a program the reader can read.</exception>
    public static PostedProgram Read(IPostProcessor reader, string path)
    {
        var bytes = File.ReadAllBytes(path);
        using var text = new StreamReader(new MemoryStream(bytes, writable: false), detectEncodingFromByteOrderMarks: true);
        var program = ((IPostedProgramReader)reader).Read(text, Path.GetFileName(path));
        program.Sha256 = Hash(bytes);
        return program;
    }

    /// <summary>The SHA-256 of <paramref name="path"/>'s contents now, as lowercase hex; blank when it cannot be read.</summary>
    public static string Hash(string path)
    {
        try
        {
            return Hash(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    /// <summary>
    /// True when <paramref name="path"/> no longer holds the bytes <paramref name="program"/> was
    /// read from: changed, gone or unreadable. False for a program not read from a file.
    /// </summary>
    public static bool ChangedSince(PostedProgram program, string path) =>
        !string.IsNullOrEmpty(program?.Sha256) && !string.Equals(Hash(path), program.Sha256, StringComparison.Ordinal);

    /// <summary>
    /// A line saying <paramref name="path"/> changed after <paramref name="program"/> was read from it, or
    /// null when it did not.
    /// </summary>
    public static string ChangeWarning(PostedProgram program, string path)
    {
        if (!ChangedSince(program, path))
            return null;
        var now = Hash(path);
        return $"WARNING: '{path}' changed after it was read (SHA-256 {Short(program.Sha256)} when read, "
            + $"{(now.Length > 0 ? Short(now) : "unreadable")} now). The comparison uses the copy that was read.";
    }

    /// <summary>The first 12 hex digits of a hash, enough to tell versions of one file apart.</summary>
    public static string Short(string sha256) => string.IsNullOrEmpty(sha256) ? "" : sha256[..System.Math.Min(12, sha256.Length)];

    private static string Hash(byte[] bytes) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();

    /// <summary>
    /// One program holding the sheets of <paramref name="programs"/> in turn, such as the files of
    /// a nest posted one program per sheet. Header values come from the first.
    /// </summary>
    public static PostedProgram Merge(IReadOnlyList<PostedProgram> programs)
    {
        ArgumentNullException.ThrowIfNull(programs);
        if (programs.Count == 1)
            return programs[0];
        if (programs.Count == 0)
            return new PostedProgram();

        var first = programs[0];
        var merged = new PostedProgram
        {
            SourceName = string.Join(", ", programs.Select(program => program.SourceName)),
            Name = first.Name,
            Units = first.Units,
            MaterialName = first.MaterialName,
            MaterialCode = first.MaterialCode,
            AssistGas = first.AssistGas,
            Thickness = first.Thickness,
        };
        foreach (var program in programs)
        {
            merged.Sheets.AddRange(program.Sheets);
            merged.Warnings.AddRange(program.Warnings.Select(warning =>
                warning with { Message = $"{program.SourceName}: {warning.Message}" }));
            foreach (var note in program.Notes)
                merged.Note(note.Line, note.Message);
        }
        return merged;
    }

    private static string ReadHead(string path)
    {
        using var text = new StreamReader(path, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[HeadLength];
        var read = text.ReadBlock(buffer, 0, buffer.Length);
        return new string(buffer, 0, read);
    }
}
