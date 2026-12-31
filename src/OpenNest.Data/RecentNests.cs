using System.Text.Json;

namespace OpenNest.Data;

/// <summary>
/// The nests this PC opened or saved lately, each with a picture, under
/// %APPDATA%\OpenNest\RecentNests. The list is a convenience: a file that cannot be read or
/// written never throws, so it cannot get in the way of opening or saving a nest.
/// </summary>
public sealed class RecentNests
{
    /// <summary>The oldest nests past this many are dropped.</summary>
    public const int MaxNests = 30;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    private readonly string _directory;

    public RecentNests(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = directory;
    }

    /// <summary>%APPDATA%\OpenNest\RecentNests.</summary>
    public static string DefaultDirectory => AppDataDirectory.Combine("RecentNests");

    private string ListPath => Path.Combine(_directory, "recent.json");

    /// <summary>The recent nests, latest first; empty when the list is missing or damaged.</summary>
    public IReadOnlyList<RecentNest> List() =>
        (SettingsFile.Read<List<RecentNest?>>(ListPath, JsonOptions) ?? [])
            .OfType<RecentNest>()
            .Where(nest => nest.IsValid)
            .OrderByDescending(nest => nest.UsedAt)
            .ToList();

    /// <summary>
    /// Puts <paramref name="nest"/> first, replacing its earlier entry and picture.
    /// </summary>
    /// <param name="picture">The nest's picture as a PNG; null leaves it without one.</param>
    public void Add(RecentNest nest, byte[]? picture)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var nests = List().Where(other => !other.IsSameNest(nest)).Prepend(nest).ToList();
        TryChangeFiles(() =>
        {
            WriteList(nests.Take(MaxNests));
            if (picture == null)
                File.Delete(PicturePath(nest));
            else
                File.WriteAllBytes(PicturePath(nest), picture);
            foreach (var dropped in nests.Skip(MaxNests))
                File.Delete(PicturePath(dropped));
        });
    }

    /// <summary>Takes <paramref name="nest"/> off the list; the nest itself is left alone.</summary>
    public void Remove(RecentNest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        TryChangeFiles(() =>
        {
            WriteList(List().Where(other => !other.IsSameNest(nest)));
            File.Delete(PicturePath(nest));
        });
    }

    /// <summary>The nest's picture as a PNG, or null when there is none.</summary>
    public byte[]? ReadPicture(RecentNest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        try
        {
            return File.Exists(PicturePath(nest)) ? File.ReadAllBytes(PicturePath(nest)) : null;
        }
        catch (Exception ex) when (SettingsFile.IsUnreadableFile(ex))
        {
            return null;
        }
    }

    private void WriteList(IEnumerable<RecentNest> nests) =>
        SettingsFile.Write(ListPath, JsonSerializer.Serialize(nests, JsonOptions));

    private string PicturePath(RecentNest nest) => Path.Combine(_directory, nest.PictureFileName);

    private static void TryChangeFiles(Action change)
    {
        try
        {
            change();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
