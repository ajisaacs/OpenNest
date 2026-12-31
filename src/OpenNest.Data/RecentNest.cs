using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>
/// A nest opened or saved lately: a .nest file, or a nest on a nest server. Make one with
/// <see cref="ForFile"/> or <see cref="ForServer"/>.
/// </summary>
public sealed record RecentNest
{
    /// <summary>The .nest file's full path; blank for a nest on a server.</summary>
    public string FilePath { get; init; } = "";

    /// <summary>The nest server's address; blank for a file.</summary>
    public string ServerUrl { get; init; } = "";

    /// <summary>The nest's id on the server; empty for a file.</summary>
    public Guid ServerId { get; init; }

    public string Name { get; init; } = "";

    /// <summary>When it was last opened or saved, in UTC.</summary>
    public DateTime UsedAt { get; init; }

    public static RecentNest ForFile(string path, DateTime usedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var fullPath = Path.GetFullPath(path);
        return new RecentNest
        {
            FilePath = fullPath,
            Name = Path.GetFileNameWithoutExtension(fullPath),
            UsedAt = usedAt,
        };
    }

    public static RecentNest ForServer(Guid id, string serverUrl, string name, DateTime usedAt)
    {
        if (id == Guid.Empty)
            throw new ArgumentException("A nest on a server needs a non-empty id.", nameof(id));
        ArgumentException.ThrowIfNullOrWhiteSpace(serverUrl);
        return new RecentNest
        {
            ServerId = id,
            ServerUrl = Data.ServerUrl.Key(serverUrl),
            Name = name,
            UsedAt = usedAt,
        };
    }

    [JsonIgnore]
    public bool IsOnServer => ServerId != Guid.Empty;

    /// <summary>False for an entry of a damaged list that names no nest.</summary>
    internal bool IsValid =>
        IsOnServer ? !string.IsNullOrWhiteSpace(ServerUrl) : !string.IsNullOrWhiteSpace(FilePath);

    /// <summary>True when both name the same file or the same nest on the same server.</summary>
    public bool IsSameNest(RecentNest? other) =>
        other != null && string.Equals(Identity, other.Identity, StringComparison.Ordinal);

    /// <summary>
    /// Whether it opens under <paramref name="storage"/>. A file always does; a server's nest
    /// only while that server is in use, since a save would otherwise go to another one.
    /// </summary>
    public bool OpensWith(NestStorageSettings storage)
    {
        ArgumentNullException.ThrowIfNull(storage);
        return !IsOnServer || (storage.IsDatabaseMode && string.Equals(
            ServerUrl, Data.ServerUrl.Key(storage.ServerUrl), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>A file name for the nest's picture, always the same for the same nest.</summary>
    internal string PictureFileName =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Identity)))[..32] + ".png";

    // Windows paths and server addresses that differ only by case are the same.
    private string Identity =>
        IsOnServer ? $"{ServerUrl.ToUpperInvariant()}|{ServerId:N}"
        : OperatingSystem.IsWindows() ? FilePath.ToUpperInvariant()
        : FilePath;
}
