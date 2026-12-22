using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenNest;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Reading;
using OpenNest.Desktop;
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
        // Taken now, so a file changed while this run plans and posts is reported.
        options.CompareProgramSha256 = PostedProgramFiles.Hash(options.CompareProgram);
        if (!options.PostRequested)
            return options.ProgramInput ? null : "--compare-program needs --post, or a program as the input.";
        if (options.PostName == null)
            return null; // the machine's post is checked once the nest is loaded

        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        // An unknown post is reported where it is used.
        return FindPost(options) is { } post ? ReadBackRefusal(post) : null;
    }

    /// <summary>Why --compare-program cannot read back what <paramref name="post"/> writes; null when it can.</summary>
    static string ReadBackRefusal(IPostProcessor post) => post is IPostedProgramReader
        ? null
        : $"--compare-program reads back the program --post writes, and '{post.Name}' does not read programs back.";

    /// <summary>
    /// Gives the posts that read programs back the settings they post with, before any program is
    /// read. A post whose settings are unusable is refused by <see cref="ReadProgram"/>.
    /// </summary>
    static void PrepareReaders(Options options)
    {
        if (!options.ProgramInput && options.CompareProgram == null)
            return;
        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        options.ReaderProblems = options.Machines.Shared.LoadReaderSettings(options.LoadedPosts);
        WarnIfOffline(options);
    }

    /// <summary>
    /// Reads <paramref name="path"/> with the named or recognizing post, after
    /// <see cref="PrepareReaders"/>; null after printing why not.
    /// </summary>
    static PostedProgram ReadProgram(string path, Options options)
    {
        var reader = PostedProgramFiles.FindReader(options.LoadedPosts, path, options.ReadWith, out var error);
        if (reader == null)
        {
            Console.Error.WriteLine($"Error: cannot read '{path}': {error}");
            return null;
        }
        if (options.ReaderProblems.TryGetValue(reader, out var problem))
        {
            Console.Error.WriteLine($"Error: cannot read '{path}': {SharedSettingsSource.OneLine(problem)}");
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
        Console.WriteLine($"Read: {path} ({reader.Name}): {program.Sheets.Count} sheet(s), {parts} part(s), {cuts} cut(s), "
            + $"SHA-256 {PostedProgramFiles.Short(program.Sha256)}");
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
        options.InputProgramPath = path;

        var built = PostedNestBuilder.Build(program);
        options.BuiltProgram = built;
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
    /// Plans cutting. A program input's own sheet cuts (cut-offs and cuts of no part) have no
    /// material for Plan Cutting to plan, so they are set aside and put back after it, cut last
    /// with a head raise before each (docs/posted-program-import.md).
    /// </summary>
    static bool PlanWithSheetCutsAside(Nest nest, IEnumerable<Plate> plates, CuttingParameters explicitParameters,
        Options options, CancellationToken token)
    {
        var scope = plates.ToList();
        var sheetCuts = options.BuiltProgram != null ? PostedSheetCuts.SetAside(options.BuiltProgram, scope) : null;
        var aside = sheetCuts?.Count ?? 0;
        var planned = false;
        try
        {
            planned = PlanCutting(nest, scope, explicitParameters, options, token);
        }
        finally
        {
            sheetCuts?.PutBack(markHeadRaises: planned);
        }
        if (planned && aside > 0)
            Console.WriteLine($"The program's own sheet cuts ({aside} part(s)) were kept out of planning and "
                + "are cut after every part, each after a head raise"
                + (sheetCuts.Moved ? "; the program cut some of them earlier." : "."));
        return planned;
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
            var post = FindPost(options);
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

        // A file read earlier in the run may have changed since: say so, loudly, before and after the report.
        var changes = new List<string>();
        if (options.InputProgramPath != null && PostedProgramFiles.ChangeWarning(options.InputProgram, options.InputProgramPath) is { } input)
            changes.Add(input);
        if (!string.IsNullOrEmpty(options.CompareProgramSha256) && theirs.Sha256 != options.CompareProgramSha256)
            changes.Add($"WARNING: '{options.CompareProgram}' changed while this run planned and posted (SHA-256 "
                + $"{PostedProgramFiles.Short(options.CompareProgramSha256)} at the start, {PostedProgramFiles.Short(theirs.Sha256)} when compared).");

        var result = PostedProgramComparison.Compare(ours, theirs);
        var rows = PostedProgramEstimates.Rows(ours, theirs, CutParameters.Default);
        Console.WriteLine("---");
        changes.ForEach(Console.WriteLine);
        Console.WriteLine(PostedProgramComparisonReport.ToText(result, rows));
        changes.ForEach(Console.WriteLine);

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
