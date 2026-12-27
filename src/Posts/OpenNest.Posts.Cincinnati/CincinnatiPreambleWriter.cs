using System;
using System.Collections.Generic;
using System.IO;
using OpenNest;
using OpenNest.CNC;

namespace OpenNest.Posts.Cincinnati;

/// <summary>
/// Emits the main program header and variable declaration subprogram
/// for a Cincinnati laser post-processor output file.
/// </summary>
public sealed class CincinnatiPreambleWriter
{
    private readonly CincinnatiPostConfig _config;

    /// <summary>The time in the header; now unless a caller sets it.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.Now;

    public CincinnatiPreambleWriter(CincinnatiPostConfig config)
    {
        _config = config;
    }

    /// <summary>
    /// Writes the main program header block.
    /// </summary>
    /// <param name="initialLibrary">Resolved G89 library file for the initial process setup.</param>
    /// <param name="operatorNote">
    /// What to load on the head for the nest's cut profile; null for none.
    /// </param>
    /// <param name="sourceComment">What posted the program (<see cref="PostSource"/>); null for none.</param>
    public void WriteMainProgram(
        TextWriter w,
        string nestName,
        string materialDescription,
        List<Plate> plates,
        string initialLibrary,
        string operatorNote = null,
        string sourceComment = null
    )
    {
        w.WriteLine(CoordinateFormatter.Comment($"NEST {nestName}"));
        w.WriteLine(CoordinateFormatter.Comment($"CONFIGURATION - {_config.ConfigurationName}"));
        w.WriteLine(
            CoordinateFormatter.Comment(
                Clock().ToString(
                    "MM-dd-yyyy hh:mm:ss tt",
                    System.Globalization.CultureInfo.InvariantCulture
                )
            )
        );

        if (sourceComment != null)
            w.WriteLine(CoordinateFormatter.Comment(sourceComment));

        if (!string.IsNullOrEmpty(materialDescription))
            w.WriteLine(CoordinateFormatter.Comment($"Material = {materialDescription}"));

        if (!string.IsNullOrEmpty(operatorNote))
            w.WriteLine(CoordinateFormatter.Comment(operatorNote));

        if (_config.UseExactStopMode)
            w.WriteLine("G61");

        w.WriteLine(CoordinateFormatter.Comment("MAIN PROGRAM"));

        w.WriteLine(_config.PostedUnits == Units.Millimeters ? "G21 G90" : "G20 G90");

        if (_config.UseSmartRapids)
            w.WriteLine("G121 (SMART RAPIDS)");

        w.WriteLine("M42");

        if (!string.IsNullOrEmpty(initialLibrary))
            w.WriteLine($"G89 P{initialLibrary}");

        w.WriteLine($"M98 P{_config.VariableDeclarationSubprogram} (Variable Declaration)");

        if (_config.PalletExchange == PalletMode.StartAndEnd)
            w.WriteLine("M50");

        // Before GOTO1, so restarting at a sheet still runs in lower pallet mode.
        if (_config.UseLowerPalletFunction)
            w.WriteLine("M43 (LOWER PALLET FUNCTION ON)");

        w.WriteLine("GOTO1 (GOTO SHEET NUMBER)");

        for (var i = 0; i < plates.Count; i++)
        {
            var layoutNumber = i + 1;
            var subNum = _config.SheetSubprogramStart + i;
            var qty = System.Math.Max(plates[i].Quantity, 1);
            var lParam = qty > 1 ? $" L{qty}" : "";
            var sheetLabel =
                qty > 1 ? $"LAYOUT {layoutNumber} - {qty} SHEETS" : $"LAYOUT {layoutNumber}";
            w.WriteLine($"N{layoutNumber} M98 P{subNum}{lParam} ({sheetLabel})");
        }

        if (_config.UseLowerPalletFunction)
            w.WriteLine("M44 (LOWER PALLET FUNCTION OFF)");

        w.WriteLine("M42");
        w.WriteLine("M30 (END OF MAIN)");
    }

    /// <summary>
    /// Writes the variable declaration subprogram block.
    /// </summary>
    public void WriteVariableDeclaration(TextWriter w, ProgramVariableManager vars)
    {
        w.WriteLine("(*****************************************************)");
        w.WriteLine($":{_config.VariableDeclarationSubprogram}");
        w.WriteLine("(Variable Declaration Start)");

        foreach (var line in vars.EmitDeclarations())
            w.WriteLine(line);

        w.WriteLine("M99 (Variable Declaration End)");
    }
}
