using System;
using System.Collections.Generic;
using System.Globalization;

namespace OpenNest.Desktop.Packaging;

/// <summary>What a nest package holds and which names it shows; see docs/nest-packages.md.</summary>
public sealed record NestPackageOptions
{
    /// <summary>The package's name: its part list, generic part names and renamed nests carry it.</summary>
    public string Name { get; init; } = "";

    /// <summary>The customer shown instead of every real one: null keeps them, blank removes them.</summary>
    public string ReplacementCustomer { get; init; }

    /// <summary>Names the parts "&lt;Name&gt;-01", "&lt;Name&gt;-02"... instead of their own names.</summary>
    public bool GenericPartNames { get; init; }

    /// <summary>Puts each nest's report PDF in the package.</summary>
    public bool IncludeReports { get; init; } = true;

    /// <summary>Prints each nest's notes in its report. Off by default: they are written for the shop.</summary>
    public bool IncludeNotes { get; init; }

    /// <summary>
    /// Writes etch marks in the part files. Null, the default, writes them unless
    /// <see cref="GenericPartNames"/> is set, since they may spell out the real part number.
    /// </summary>
    public bool? IncludeMarks { get; init; }

    /// <summary>The exact names of drawings to leave out; their parts are left off the reports too.</summary>
    public IReadOnlyCollection<string> Exclude { get; init; } = Array.Empty<string>();

    /// <summary>True when the customer or the part names are replaced.</summary>
    public bool IsAnonymous => ReplacementCustomer != null || GenericPartNames;

    /// <summary>Whether the part files get etch marks and the nest reports draw them.</summary>
    public bool WritesMarks => IncludeMarks ?? !GenericPartNames;

    /// <summary>The name suggested for an anonymous package made on <paramref name="day"/>, such as "RFQ1211".</summary>
    public static string NeutralName(DateTime day) => "RFQ" + day.ToString("MMdd", CultureInfo.InvariantCulture);
}
