using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Desktop.Packaging;

/// <summary>An anonymous package still showed a name it was to hide, so nothing was written.</summary>
public sealed class NestPackageLeakException : InvalidOperationException
{
    internal NestPackageLeakException(IReadOnlyList<string> leaks)
        : base("No package was written, because names it should hide are still in it:" + Environment.NewLine
            + string.Join(Environment.NewLine, leaks.Select(l => "- " + l)))
    {
        Leaks = leaks;
    }

    /// <summary>Each name found and where.</summary>
    public IReadOnlyList<string> Leaks { get; }
}

/// <summary>
/// Looks for the names an anonymous package must hide in every text it shows: file names, part
/// list cells, report fields and the notes in its part files. A name counts only as whole words,
/// case ignored, so the customer "GM" is not found in "SEGMENT".
/// </summary>
internal sealed class PackageLeakCheck
{
    private readonly List<string> customers;
    private readonly List<string> others;
    private readonly List<string> leaks = new();

    public PackageLeakCheck(IReadOnlyList<Nest> nests, NestPackageOptions options)
    {
        customers = Hidden(options.ReplacementCustomer != null ? NestPackagePlan.Customers(nests) : Enumerable.Empty<string>());
        var names = new List<string>();
        if (options.IsAnonymous)
        {
            names.AddRange(nests.Select(n => n.Name));
            names.AddRange(nests.SelectMany(n => n.JobNumber.Split(',')));
        }
        // Left-out drawings too: the nest's notes may name one.
        if (options.GenericPartNames)
            names.AddRange(nests.SelectMany(n => n.Drawings).Where(d => !d.IsCutOff).Select(d => d.Name));
        others = Hidden(names);
    }

    public bool Contains(string text) => customers.Concat(others).Any(name => Holds(text, name));

    /// <summary>Looks for every hidden name in <paramref name="text"/>.</summary>
    public void Check(string where, string text) => Check(where, text, customers.Concat(others));

    /// <summary>
    /// Looks only for customers, where the rest is meant to show: a real part name often starts
    /// with the job number, and a drawing may be named like a material.
    /// </summary>
    public void CheckCustomer(string where, string text) => Check(where, text, customers);

    private void Check(string where, string text, IEnumerable<string> names)
    {
        foreach (var name in names.Where(name => Holds(text, name)))
        {
            var leak = $"\"{name}\" in {where}: {text.Trim()}";
            if (!leaks.Contains(leak))
                leaks.Add(leak);
        }
    }

    // A one-letter name would be found everywhere by chance.
    private static List<string> Hidden(IEnumerable<string> names) =>
        names.Select(n => n?.Trim() ?? "").Where(n => n.Length > 1).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    public void ThrowIfAny()
    {
        if (leaks.Count > 0)
            throw new NestPackageLeakException(leaks);
    }

    private static bool Holds(string text, string name)
    {
        if (string.IsNullOrEmpty(text))
            return false;
        for (var at = text.IndexOf(name, StringComparison.OrdinalIgnoreCase); at >= 0;
            at = text.IndexOf(name, at + 1, StringComparison.OrdinalIgnoreCase))
        {
            var end = at + name.Length;
            var startsWord = at == 0 || !char.IsLetterOrDigit(name[0]) || !char.IsLetterOrDigit(text[at - 1]);
            var endsWord = end == text.Length || !char.IsLetterOrDigit(name[^1]) || !char.IsLetterOrDigit(text[end]);
            if (startsWord && endsWord)
                return true;
        }
        return false;
    }
}
