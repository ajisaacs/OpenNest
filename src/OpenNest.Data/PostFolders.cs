using System.Text.Json;

namespace OpenNest.Data;

/// <summary>
/// The folder each machine's programs are posted to from this PC, by machine id. Kept apart from
/// the machine's own settings, which every workstation shares: a path that is right on one PC may
/// not exist on another.
/// </summary>
public sealed class PostFolders
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly string path;

    /// <param name="path">The file holding the folders, normally <see cref="DefaultPath"/>.</param>
    public PostFolders(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        this.path = path;
    }

    /// <summary>%APPDATA%\OpenNest\post-folders.json.</summary>
    public static string DefaultPath => AppDataDirectory.Combine("post-folders.json");

    /// <summary>
    /// The machine's folder, or null when none is remembered or the file cannot be read.
    /// </summary>
    public string? Find(Guid machineId) =>
        Read().GetValueOrDefault(machineId) is { } folder && !string.IsNullOrWhiteSpace(folder)
            ? folder
            : null;

    /// <summary>
    /// Remembers <paramref name="folder"/> for the machine, keeping the other machines' folders.
    /// False when the file could not be written; the previous one is then unchanged.
    /// </summary>
    public bool Remember(Guid machineId, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var folders = Read();
        folders[machineId] = folder;
        try
        {
            SettingsFile.Write(path, JsonSerializer.Serialize(folders, JsonOptions));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private Dictionary<Guid, string?> Read() =>
        SettingsFile.Read<Dictionary<Guid, string?>>(path, JsonOptions) ?? [];
}
