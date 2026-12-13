using System.Text.Json;

namespace OpenNest.Data;

/// <summary>
/// The exported packages this PC keeps, one JSON file each under
/// %APPDATA%\OpenNest\ExportedPackages: every one exported in File mode, and those a nest server
/// has yet to take. One file per package lets the desktop and the MCP server write at once.
/// </summary>
public sealed class ExportedPackageFiles
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _directory;

    public ExportedPackageFiles(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    /// <summary>%APPDATA%\OpenNest\ExportedPackages.</summary>
    public static string DefaultDirectory => AppDataDirectory.Combine("ExportedPackages");

    /// <summary>One kept package; <paramref name="PendingServer"/> is the server it waits for, or null when it stays here.</summary>
    public sealed record Entry(ExportedPackage Package, string? PendingServer);

    /// <summary>Keeps <paramref name="package"/>, throwing when the file cannot be written.</summary>
    public void Save(ExportedPackage package, string? pendingServer)
    {
        ArgumentNullException.ThrowIfNull(package);
        SettingsFile.Write(PathOf(package.Id), JsonSerializer.Serialize(new Entry(package, pendingServer), JsonOptions));
    }

    /// <summary>Every readable package kept here, newest first; a damaged file is skipped and left alone.</summary>
    public IReadOnlyList<Entry> List()
    {
        string[] files;
        try
        {
            files = Directory.Exists(_directory) ? Directory.GetFiles(_directory, "*.json") : Array.Empty<string>();
        }
        catch (Exception ex) when (SettingsFile.IsUnreadableFile(ex))
        {
            return Array.Empty<Entry>();
        }
        return files.Select(file => SettingsFile.Read<Entry>(file, JsonOptions))
            // Not the server's rules: one it refuses must still be found here.
            .Where(entry => entry?.Package is { Name: not null, Parts: not null } package && !package.Parts.Contains(null!))
            .Select(entry => entry!)
            .OrderByDescending(entry => entry.Package.ExportedAt)
            .ToList();
    }

    /// <summary>Drops the copy of a package its server now holds. One that cannot be deleted is only sent again.</summary>
    public void Remove(Guid id)
    {
        try
        {
            File.Delete(PathOf(id));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string PathOf(Guid id) => Path.Combine(_directory, id.ToString("N") + ".json");
}
