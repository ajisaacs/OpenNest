using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest;
using OpenNest.CNC.Reading;
using OpenNest.IO;

/// <summary>
/// Reading posted programs back: a program as the input nest, and --compare-program. See
/// docs/posted-program-import.md.
/// </summary>
static partial class NestConsole
{
    private const int ShownWarnings = 20;

    /// <summary>
    /// True when <paramref name="path"/> is a program a loaded post reads back: not a nest, zip or
    /// CAD file, and an extension some reader opens.
    /// </summary>
    static bool IsProgramFile(string path, Options options)
    {
        if (path.EndsWith(NestFormat.FileExtension, StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || IsCadFile(path))
            return false;
        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        return PostedProgramFiles.IsReadable(options.LoadedPosts, path);
    }

    /// <summary>
    /// Why --compare-program or --compare-csv cannot run, checked before anything is nested, saved
    /// or posted; null when they can (or are not given).
    /// </summary>
    static string ComparisonRefusal(Options options)
    {
        if (options.CompareCsv != null && options.CompareProgram == null)
            return "--compare-csv needs --compare-program.";
        if (options.CompareProgram == null)
            return null;
        if (!File.Exists(options.CompareProgram))
            return $"file not found: {options.CompareProgram}";
        if (options.PostName == null)
            return options.ProgramInput ? null : "--compare-program needs --post, or a program as the input.";

        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        var post = options.LoadedPosts.FirstOrDefault(p => p.Name.Equals(options.PostName, StringComparison.OrdinalIgnoreCase));
        return post == null || post is IPostedProgramReader
            ? null // an unknown post is reported where it is used
            : $"--compare-program reads back the program --post writes, and '{post.Name}' does not read programs back.";
    }

    /// <summary>Reads <paramref name="path"/> with the named or recognizing post; null after printing why not.</summary>
    static PostedProgram ReadProgram(string path, Options options)
    {
        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        var reader = PostedProgramFiles.FindReader(options.LoadedPosts, path, options.ReadWith, out var error);
        if (reader == null)
        {
            Console.Error.WriteLine($"Error: cannot read '{path}': {error}");
            return null;
        }

        PostedProgram program;
        try
        {
            program = PostedProgramFiles.Read(reader, path);
        }
        catch (PostedProgramReadException ex)
        {
            Console.Error.WriteLine($"Error: '{path}' is not a program {reader.Name} reads: {ex.Message}");
            return null;
        }

        var cuts = program.Sheets.Sum(sheet => sheet.Cuts.Count());
        var parts = program.Sheets.Sum(sheet => sheet.Parts.Count(part => !part.IsSheetCuts));
        Console.WriteLine($"Read: {path} ({reader.Name}): {program.Sheets.Count} sheet(s), {parts} part(s), {cuts} cut(s)");
        PrintMessages("Note", program.Notes, program.Notes.Count);
        PrintMessages("Warning", program.Warnings, ShownWarnings);
        return program;
    }

    /// <summary>A nest rebuilt from the program input; null after printing why not.</summary>
    static Nest LoadProgramNest(string path, Options options)
    {
        if (options.InputFiles.Count > 1)
        {
            Console.Error.WriteLine("Error: a program input is read on its own; give no other input files.");
            return null;
        }

        var program = ReadProgram(path, options);
        if (program == null)
            return null;
        options.InputProgram = program;

        var built = PostedNestBuilder.Build(program);
        PrintMessages("Warning", built.Warnings, ShownWarnings);
        var nest = built.Nest;
        if (nest.Plates.Count == 0)
        {
            Console.Error.WriteLine("Error: the program holds no sheet to rebuild.");
            return null;
        }
        if (options.PlateIndex >= nest.Plates.Count)
        {
            Console.Error.WriteLine($"Error: plate index {options.PlateIndex} out of range (0-{nest.Plates.Count - 1})");
            return null;
        }

        Console.WriteLine($"Rebuilt nest: {nest.Name}: {nest.Plates.Count} plate(s), {nest.Drawings.Count(d => !d.IsCutOff)} drawing(s), "
            + $"{nest.Plates.Sum(plate => plate.Parts.Count)} part(s)");
        return nest;
    }

    /// <summary>
    /// Compares the program this run posted (or, with no post, the program input) with
    /// --compare-program, and prints the report. False after printing why it cannot.
    /// </summary>
    static bool CompareWithProgram(Options options)
    {
        PostedProgram ours;
        if (options.PostedFiles != null)
        {
            var post = options.LoadedPosts?.FirstOrDefault(p => p.Name.Equals(options.PostName, StringComparison.OrdinalIgnoreCase));
            if (post is not IPostedProgramReader)
            {
                Console.Error.WriteLine($"Error: --compare-program needs a post that reads programs back; '{options.PostName}' does not.");
                return false;
            }
            var programs = new List<PostedProgram>();
            foreach (var file in options.PostedFiles)
            {
                try
                {
                    programs.Add(PostedProgramFiles.Read(post, file));
                }
                catch (PostedProgramReadException ex)
                {
                    Console.Error.WriteLine($"Error: cannot read back '{file}': {ex.Message}");
                    return false;
                }
            }
            ours = PostedProgramFiles.Merge(programs);
        }
        else if (options.InputProgram != null)
            ours = options.InputProgram;
        else
        {
            Console.Error.WriteLine("Error: --compare-program needs --post, or a program as the input.");
            return false;
        }

        var theirs = ReadProgram(options.CompareProgram, options);
        if (theirs == null)
            return false;

        var result = PostedProgramComparison.Compare(ours, theirs);
        var rows = PostedProgramEstimates.Rows(ours, theirs, CutParameters.Default);
        Console.WriteLine("---");
        Console.WriteLine(PostedProgramComparisonReport.ToText(result, rows));

        if (options.CompareCsv != null)
        {
            try
            {
                File.WriteAllText(options.CompareCsv, PostedProgramComparisonReport.ToCsv(result));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Error: cannot write '{options.CompareCsv}': {ex.Message}");
                return false;
            }
            Console.WriteLine($"Comparison CSV: {options.CompareCsv}");
        }
        return true;
    }

    static void PrintMessages(string kind, IReadOnlyCollection<PostedProgramWarning> messages, int shown)
    {
        foreach (var message in messages.Take(shown))
            Console.WriteLine($"  {kind}: {message}");
        if (messages.Count > shown)
            Console.WriteLine($"  ... and {messages.Count - shown} more {kind.ToLowerInvariant()}s");
    }
}
