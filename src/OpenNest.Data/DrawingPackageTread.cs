using System.IO.Compression;
using System.Text.Json.Nodes;

namespace OpenNest.Data;

/// <summary>The tread side a drawing package's <c>nest.json</c> names, without reading its geometry.</summary>
internal static class DrawingPackageTread
{
    /// <summary>"up" or "down", or null when the package names no side.</summary>
    /// <exception cref="InvalidDataException">The package is not a readable archive.</exception>
    public static string? Read(byte[] package)
    {
        using var archive = new ZipArchive(new MemoryStream(package, writable: false), ZipArchiveMode.Read);
        if (archive.GetEntry("nest.json") is not { } entry)
            return null;

        using var reader = new StreamReader(entry.Open());
        var drawings = JsonNode.Parse(reader.ReadToEnd())?["drawings"] as JsonArray;
        return (drawings?.FirstOrDefault() as JsonObject)?["treadSide"] is JsonValue side
            && side.TryGetValue(out string? name)
                ? name
                : null;
    }
}
