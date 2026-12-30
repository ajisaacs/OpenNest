using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// Where one post writes its programs: the folder remembered for the nest's machine
/// (<see cref="PostFolders"/>) and a file name taken from the nest. A nest with no machine, or one
/// posted with another machine's post, has no remembered folder, so its programs are never put
/// where a different machine would pick them up.
/// </summary>
public sealed class PostDestination
{
    // Windows' list, also refused elsewhere: programs usually end up on a Windows PC or machine.
    private static readonly char[] InvalidNameCharacters =
        Enumerable.Range(0, 32).Select(code => (char)code).Concat("\"<>|:*?\\/").ToArray();

    private readonly Nest nest;
    private readonly IPostProcessor post;
    private readonly PostFolders folders;

    /// <param name="nest">The nest being posted.</param>
    /// <param name="post">The post writing it, with its settings already loaded.</param>
    /// <param name="folders">The folders remembered on this PC.</param>
    /// <param name="isMachinesPost">False when the nest's machine posts with another post.</param>
    public PostDestination(Nest nest, IPostProcessor post, PostFolders folders, bool isMachinesPost)
    {
        this.nest = nest ?? throw new ArgumentNullException(nameof(nest));
        this.post = post ?? throw new ArgumentNullException(nameof(post));
        this.folders = folders ?? throw new ArgumentNullException(nameof(folders));
        Machine = isMachinesPost ? nest.Machine : null;
        Folder = Machine == null ? null : folders.Find(Machine.Id);
        Extension = PostFileExtension.Of(post);
        FileName = SafeName(nest.Name) + Extension;
    }

    /// <summary>
    /// The machine whose folder is remembered; null when this post remembers none.
    /// </summary>
    public NestMachine Machine { get; }

    /// <summary>The extension the post's programs are saved with, with the dot.</summary>
    public string Extension { get; }

    /// <summary>The machine's remembered folder, or null when it has none yet.</summary>
    public string Folder { get; private set; }

    /// <summary>The program's file name; a post writing one program per sheet numbers it.</summary>
    public string FileName { get; set; }

    /// <summary>
    /// Uses <paramref name="folder"/> from now on. False when it could not be remembered for next
    /// time; this post still uses it.
    /// </summary>
    public bool ChangeFolder(string folder)
    {
        if (Machine == null)
            throw new InvalidOperationException("This post has no machine to remember a folder for.");
        Folder = folder;
        return folders.Remember(Machine.Id, folder);
    }

    /// <summary>
    /// Why nothing can be written to <see cref="Folder"/>, for the user, or null.
    /// </summary>
    public string Problem()
    {
        if (NameProblem(FileName) is { } problem)
            return problem;
        return Directory.Exists(Folder)
            ? null
            : $"The folder {Folder} was not found. "
                + "Check that it is connected, or click Change Folder.";
    }

    /// <summary>The path in <see cref="Folder"/> to post to.</summary>
    public string FilePath => Path.Combine(Folder, WithExtension(FileName));

    /// <summary>
    /// The programs already on disk that posting to <paramref name="path"/> would replace.
    /// </summary>
    public IReadOnlyList<string> ExistingFiles(string path) =>
        PostFileWriter.OutputFiles(post, nest, path).Where(File.Exists).ToList();

    private string NameProblem(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Trim('.').Length == 0
            || string.Equals(name.Trim(), Extension, StringComparison.OrdinalIgnoreCase))
            return "Type a file name for the program.";
        return name.IndexOfAny(InvalidNameCharacters) >= 0
            ? "The file name cannot contain \\ / : * ? \" < > or |."
            : null;
    }

    // Appended rather than replaced: a nest name may hold a dot of its own.
    private string WithExtension(string name)
    {
        var trimmed = name.Trim();
        return trimmed.EndsWith(Extension, StringComparison.OrdinalIgnoreCase)
            ? trimmed
            : trimmed + Extension;
    }

    private static string SafeName(string name) =>
        string.Concat((name ?? "").Trim().Select(c => InvalidNameCharacters.Contains(c) ? '-' : c));
}
