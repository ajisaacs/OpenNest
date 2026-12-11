using System.IO;

namespace OpenNest.Mcp;

/// <summary>Refusals several tools answer in the same words, kept in one place.</summary>
internal static class ToolRefusals
{
    /// <summary>The refusal for a <paramref name="path"/> that names no existing file; null when it names one.</summary>
    public static string MissingFile(string path) => File.Exists(path) ? null : $"Error: file not found: {path}";
}
