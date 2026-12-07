namespace OpenNest.IO
{
    /// <summary>What <see cref="CadExporter.ExportDrawing"/> writes besides the cut geometry and bends.</summary>
    public sealed class DrawingExportOptions
    {
        /// <summary>The program's geometry with its etch marks, and its bends.</summary>
        public static DrawingExportOptions Default { get; } = new DrawingExportOptions();

        /// <summary>
        /// Writes the program's scribe (etch) marks on the <c>SCRIBE</c> layer. On by default;
        /// turn it off for a file whose marks (part numbers, bend letters) should not be seen,
        /// such as one sent out for a quote.
        /// </summary>
        public bool IncludeMarks { get; init; } = true;
    }
}
