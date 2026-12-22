using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The Edit Nest dialog's Process list: the processes (such as amperages) the nest's post has for
/// the material and thickness in the dialog (<see cref="IPostProcessChoices"/>). It is shown when
/// there is something to choose. A choice stands while the material and thickness offer it; one
/// they do not have shows the default instead, and comes back with them. The nest's own choice is
/// never dropped unseen: while its material and thickness are untouched it stays listed even when
/// the post no longer has it.
/// </summary>
public sealed class NestProcessPicker
{
    private const double SameThickness = 0.0005;

    private readonly IPostProcessChoices? post;
    private readonly string loadedMaterial;
    private readonly double loadedThickness;
    private readonly Units loadedUnits;
    // The nest's choice, then the last one the user picked.
    private string wanted;

    /// <summary>
    /// Starts on <paramref name="loaded"/>, the nest's info. <paramref name="post"/> is null when
    /// the nest's machine has no post that offers processes; the nest's choice then stays as it is.
    /// </summary>
    public NestProcessPicker(IPostProcessChoices? post, NestInfoValues loaded)
    {
        ArgumentNullException.ThrowIfNull(loaded);
        this.post = post;
        loadedMaterial = SharedListNames.Key(loaded.MaterialName);
        loadedThickness = loaded.Thickness;
        loadedUnits = loaded.Units;
        wanted = loaded.CutProcess;
        Key = wanted;
        Refresh(loaded.MaterialName, loaded.Thickness, loaded.Units);
    }

    /// <summary>The list, the post's default first; empty when there is nothing to choose.</summary>
    public IReadOnlyList<PostProcessChoice> Entries { get; private set; } = Array.Empty<PostProcessChoice>();

    /// <summary>Whether the dialog shows the list.</summary>
    public bool IsShown => Entries.Count > 0;

    /// <summary>What the nest stores (<see cref="Nest.CutProcess"/>); blank for the default.</summary>
    public string Key { get; private set; }

    /// <summary>The entry shown as chosen, or -1 when the list is empty.</summary>
    public int SelectedIndex => Entries.ToList().FindIndex(entry => entry.Key == Key);

    /// <summary>The user picked the entry at <paramref name="index"/>.</summary>
    public void Pick(int index)
    {
        if (index < 0 || index >= Entries.Count)
            return;
        wanted = Entries[index].Key;
        Key = wanted;
    }

    /// <summary>Lists the processes for the dialog's material and thickness.</summary>
    public void Refresh(string? material, double thickness, Units units)
    {
        if (post == null)
            return;

        var offered = post.ProcessChoices(material ?? "", thickness, units);
        var untouched = SharedListNames.Key(material) == loadedMaterial && units == loadedUnits
            && System.Math.Abs(thickness - loadedThickness) <= SameThickness;
        var has = offered.Any(choice => choice.Key == wanted);
        Key = has || untouched ? wanted : "";

        var missing = Key.Length > 0 && !has;
        if (offered.Count < 2 && Key.Length == 0)
        {
            Entries = Array.Empty<PostProcessChoice>();
            return;
        }
        var entries = new List<PostProcessChoice>
        {
            new("", offered.Count > 0 ? $"Default: {offered[0].Text}" : "Default"),
        };
        entries.AddRange(offered);
        if (missing)
            entries.Add(new PostProcessChoice(Key, $"{Key} (not in the post's settings)"));
        Entries = entries;
    }
}
