using System.Collections.Generic;
using System.IO;

namespace OpenNest.CNC.Reading;

/// <summary>
/// A post that reads programs back: the ones it writes, and programs written for the same machine
/// by other software. Optional, beside <see cref="IPostProcessor"/>; front ends find it on the
/// loaded posts. A reader never throws on a line it does not know: it records a warning with the
/// line number and goes on (unknown or missing units read as inches, with a warning). Only a file
/// with no motion at all fails.
/// </summary>
public interface IPostedProgramReader
{
    /// <summary>File extensions this reader opens, with the dot, such as ".cnc".</summary>
    IReadOnlyList<string> ReadableExtensions { get; }

    /// <summary>
    /// How sure the reader is, from 0 to 1, that a file starting with <paramref name="head"/>
    /// (its first few kilobytes) is written in its dialect. 0 means not at all.
    /// </summary>
    double Recognize(string head);

    /// <summary>Reads a whole program. <paramref name="sourceName"/> names it in warnings.</summary>
    /// <exception cref="PostedProgramReadException">The file cannot be read as a program at all.</exception>
    PostedProgram Read(TextReader text, string sourceName);
}
