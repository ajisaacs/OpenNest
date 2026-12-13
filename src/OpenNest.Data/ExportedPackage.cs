namespace OpenNest.Data;

/// <summary>
/// What one exported package with generic part names called each part: the only way back from
/// "RFQ1211-03" to the real part once the list saved beside the zip is gone. Recorded once and
/// never changed; two exports may share a name, so each has its own id. It holds the names the
/// package hides and never goes in a package or a nest. See docs/nest-packages.md.
/// </summary>
public sealed class ExportedPackage
{
    public Guid Id { get; set; }

    /// <summary>The package's name, which its zip and its generic part names carry.</summary>
    public string Name { get; set; } = "";

    public DateTimeOffset ExportedAt { get; set; }

    public string ExportedBy { get; set; } = "";

    /// <summary>The customer shown instead of the real ones: null when they were kept, blank when removed.</summary>
    public string? ReplacementCustomer { get; set; }

    public List<ExportedPackagePart> Parts { get; set; } = new();

    /// <summary>Whether the package's name or any of its parts holds <paramref name="search"/>; case ignored.</summary>
    public bool Matches(string? search)
    {
        var text = ExportedPackageRules.NormalizeSearch(search);
        return text.Length == 0 || Holds(Name, text) || Parts.Any(part => part.Matches(text));
    }

    internal static bool Holds(string? value, string text) =>
        value?.Contains(text, StringComparison.OrdinalIgnoreCase) == true;
}

/// <summary>One part of an <see cref="ExportedPackage"/> under both its names.</summary>
public sealed class ExportedPackagePart
{
    /// <summary>The name in the package.</summary>
    public string Name { get; set; } = "";

    public string OriginalName { get; set; } = "";

    /// <summary>The real customer.</summary>
    public string Customer { get; set; } = "";

    /// <summary>The nests it was in, separated by commas.</summary>
    public string Nests { get; set; } = "";

    public string Material { get; set; } = "";

    public string Thickness { get; set; } = "";

    public int Quantity { get; set; }

    /// <summary>Whether either name, the customer or the nests hold <paramref name="search"/>; case ignored.</summary>
    public bool Matches(string? search)
    {
        var text = ExportedPackageRules.NormalizeSearch(search);
        return text.Length == 0 || ExportedPackage.Holds(Name, text) || ExportedPackage.Holds(OriginalName, text)
            || ExportedPackage.Holds(Customer, text) || ExportedPackage.Holds(Nests, text);
    }
}

/// <summary>The newest packages matching a search, and how many match in all.</summary>
public sealed class ExportedPackagePage
{
    public List<ExportedPackage> Items { get; set; } = new();

    public int Total { get; set; }
}

/// <summary>A package name already used, and when it was last used.</summary>
public sealed class ExportedPackageName
{
    public string Name { get; set; } = "";

    public DateTimeOffset ExportedAt { get; set; }
}

public static class ExportedPackageRules
{
    /// <summary>Longest text in a record; a part's nests and customers are lists, so it is generous.</summary>
    public const int MaxTextLength = 100_000;

    /// <summary>Largest record the server accepts (16 MiB), tens of thousands of parts.</summary>
    public const int MaxBodyBytes = 16 * 1024 * 1024;

    public const int MaxSearchLength = 200;

    /// <summary>Most packages one search returns.</summary>
    public const int MaxLimit = 200;

    /// <summary>The first rule <paramref name="package"/> breaks, or null when it may be stored.</summary>
    public static string? GetError(ExportedPackage? package)
    {
        if (package is null)
            return "Missing package.";
        if (package.Id == Guid.Empty)
            return "id is required.";
        if (string.IsNullOrWhiteSpace(package.Name))
            return "name is required.";
        var error = DrawingLibraryRules.TextError("name", package.Name, MaxTextLength)
            ?? DrawingLibraryRules.TextError("exportedBy", package.ExportedBy, MaxTextLength)
            ?? DrawingLibraryRules.TextError("replacementCustomer", package.ReplacementCustomer ?? "", MaxTextLength);
        if (error is not null)
            return error;
        if (package.Parts is not { Count: > 0 })
            return "parts are required.";
        foreach (var part in package.Parts)
        {
            if (part is null)
                return "A part is missing.";
            error = DrawingLibraryRules.TextError("part name", part.Name, MaxTextLength)
                ?? DrawingLibraryRules.TextError("originalName", part.OriginalName, MaxTextLength)
                ?? DrawingLibraryRules.TextError("customer", part.Customer, MaxTextLength)
                ?? DrawingLibraryRules.TextError("nests", part.Nests, MaxTextLength)
                ?? DrawingLibraryRules.TextError("material", part.Material, MaxTextLength)
                ?? DrawingLibraryRules.TextError("thickness", part.Thickness, MaxTextLength);
            if (error is not null)
                return error;
        }
        return null;
    }

    public static string NormalizeSearch(string? search) => (search ?? "").Trim();

    /// <summary>Why a search cannot be run, or null.</summary>
    public static string? GetSearchError(string? search, int limit)
    {
        var text = NormalizeSearch(search);
        if (text.Length > MaxSearchLength)
            return $"search must be at most {MaxSearchLength} characters.";
        if (text.Contains('\0'))
            return "search must not contain NUL characters.";
        return limit is < 1 or > MaxLimit ? $"limit must be between 1 and {MaxLimit}." : null;
    }
}
