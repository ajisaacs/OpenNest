namespace OpenNest.Tests.Posting;

/// <summary>
/// A post writing one numbered program per sheet, or the chosen file for one sheet.
/// </summary>
internal sealed class SheetPost(int sheets) : IMultiFilePostProcessor
{
    public string Name => "Sheets";
    public string Author => "";
    public string Description => "";

    /// <summary>
    /// Runs after the programs are written, before <see cref="Post(Nest, string)"/> returns.
    /// </summary>
    public Action AfterWriting { get; init; } = () => { };

    public IReadOnlyList<string> GetOutputFiles(Nest nest, string outputFile) => sheets == 1
        ? [outputFile]
        : Enumerable.Range(1, sheets)
            .Select(n => Path.Combine(Path.GetDirectoryName(outputFile)!,
                $"{Path.GetFileNameWithoutExtension(outputFile)}-{n}{Path.GetExtension(outputFile)}"))
            .ToList();

    public void Post(Nest nest, Stream outputStream) => throw new NotSupportedException();

    public void Post(Nest nest, string outputFile)
    {
        foreach (var file in GetOutputFiles(nest, outputFile))
            File.WriteAllText(file, $"new {Path.GetFileName(file)}");
        AfterWriting();
    }
}
