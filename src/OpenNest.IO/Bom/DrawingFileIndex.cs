using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenNest.IO.Bom;

/// <summary>
/// The .dxf and .dwg files of one folder, looked up by the name a BOM uses. A .dxf wins over
/// a .dwg with the same name. A folder with no drawings of its own gives those of its
/// subfolders instead, and of the subfolders of one named Parts, as an unzipped nest package
/// has them (<c>Parts/&lt;material&gt;/</c>); a name that several of them hold is never guessed.
/// </summary>
internal sealed class DrawingFileIndex
{
    // A package's part list sits beside the Parts folder its drawings are in, by material.
    private const string PackageParts = "Parts";

    private readonly Dictionary<string, string> files = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> several = new(StringComparer.OrdinalIgnoreCase);

    private DrawingFileIndex(string folder)
    {
        FolderExists = Directory.Exists(folder);
        if (!FolderExists)
            return;

        foreach (var (name, path) in DrawingsIn(folder))
            files[name] = path;
        if (files.Count > 0)
            return;

        foreach (var subfolder in DrawingSubfolders(folder))
        {
            foreach (var (name, path) in DrawingsIn(subfolder))
            {
                if (!files.TryAdd(name, path))
                    several.Add(name);
            }
        }

        FromSubfolders = files.Count > 0;
    }

    public bool FolderExists { get; }

    /// <summary>True when the folder held no drawings itself and these are its subfolders'.</summary>
    public bool FromSubfolders { get; }

    public static DrawingFileIndex Load(string folder) => new(folder);

    /// <summary>
    /// The drawing file for a BOM file name, ignoring case and a .dxf or
    /// .dwg extension; null when there is none or <see cref="HasSeveral"/>.
    /// </summary>
    public string Find(string bomFileName)
    {
        var name = FileName(bomFileName);
        return name != null && !several.Contains(name) ? files[name] : null;
    }

    /// <summary>True when more than one subfolder holds a drawing of this name.</summary>
    public bool HasSeveral(string bomFileName) =>
        FileName(bomFileName) is { } name && several.Contains(name);

    // The name as the files have it: as the BOM spells it, or as a nest package names the
    // file of a part whose name a file name cannot hold ("1001/A01" is 1001-A01.dxf).
    private string FileName(string bomFileName)
    {
        var name = LookupName(bomFileName);
        if (files.ContainsKey(name))
            return name;

        var safe = FileSafe(DropExtension(bomFileName ?? ""));
        return files.ContainsKey(safe) ? safe : null;
    }

    // The same rule as the package's file names (NestPackagePlan.FileSafe).
    private static string FileSafe(string name) =>
        new string(name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');

    private static string DropExtension(string name) =>
        name.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)
            ? name[..^4]
            : name;

    /// <summary>The BOM file name without a .dxf or .dwg extension.</summary>
    public static string LookupName(string fileName)
    {
        fileName ??= "";
        if (
            fileName.EndsWith(".dxf", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase)
        )
            return Path.GetFileNameWithoutExtension(fileName);
        return fileName;
    }

    // One folder's drawings by name, the .dxf of a name before its .dwg.
    private static IEnumerable<(string Name, string Path)> DrawingsIn(string folder)
    {
        var found = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var file in Directory.GetFiles(folder, "*.dxf"))
                found[Path.GetFileNameWithoutExtension(file)] = file;
            foreach (var file in Directory.GetFiles(folder, "*.dwg"))
                found.TryAdd(Path.GetFileNameWithoutExtension(file), file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A folder that cannot be read has no drawings to offer.
        }
        return found.Select(f => (f.Key, f.Value));
    }

    // The folder's subfolders, and those of one named Parts. No deeper: a BOM saved at the top
    // of a drive of jobs must not go looking through all of them.
    private static IEnumerable<string> DrawingSubfolders(string folder)
    {
        foreach (var subfolder in Subfolders(folder))
        {
            yield return subfolder;
            if (!Path.GetFileName(subfolder).Equals(PackageParts, StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var material in Subfolders(subfolder))
                yield return material;
        }
    }

    private static string[] Subfolders(string folder)
    {
        try
        {
            return Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<string>();
        }
    }
}
