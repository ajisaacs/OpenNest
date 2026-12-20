using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Desktop;

/// <summary>
/// The post processors this PC leaves off the Post menus, chosen in Tools &gt; Options. The
/// setting stores the hidden names, one per line and matched without regard to case, so a post
/// added later shows until someone hides it. Hiding changes only the menus: every post still
/// loads and registers its materials, and the MCP server and console still post with it.
/// </summary>
public static class PostProcessorVisibility
{
    /// <summary>The names in a stored value; blank lines are skipped.</summary>
    public static HashSet<string> ParseHidden(string value)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(value))
            return names;

        foreach (var line in value.Split('\n'))
        {
            var name = line.Trim();
            if (name.Length > 0)
                names.Add(name);
        }
        return names;
    }

    /// <summary>The stored form of <paramref name="names"/>.</summary>
    public static string FormatHidden(IEnumerable<string> names) =>
        names == null ? "" : string.Join("\n", names.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()));

    /// <summary>
    /// The stored value after the Options list is saved: the listed posts that are not shown,
    /// then the posts <paramref name="stored"/> hides that are not loaded now, so a post missing
    /// for a while (a failed DLL, a trial install) comes back hidden.
    /// </summary>
    public static string SaveEdits(IEnumerable<(string Name, bool Shown)> listed, string stored)
    {
        ArgumentNullException.ThrowIfNull(listed);
        var rows = listed.ToList();
        var names = new HashSet<string>(rows.Select(row => row.Name), StringComparer.OrdinalIgnoreCase);
        var hidden = rows.Where(row => !row.Shown).Select(row => row.Name);
        var notLoaded = ParseHidden(stored).Where(name => !names.Contains(name));
        return FormatHidden(hidden.Concat(notLoaded));
    }

    /// <summary>The posts to put on the menus, in load order: those not in <paramref name="hidden"/>.</summary>
    public static IReadOnlyList<IPostProcessor> Shown(IEnumerable<IPostProcessor> posts, ISet<string> hidden)
    {
        ArgumentNullException.ThrowIfNull(posts);
        return posts.Where(post => hidden == null || !hidden.Contains(post.Name)).ToList();
    }
}
