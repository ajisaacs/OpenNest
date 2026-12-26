using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Forms;

/// <summary>
/// The status bar's process label and its menu: the process the nest is cut with, such as a
/// plasma post's amperage or a laser's cut profile (lens, nozzle, gas). Only a nest with
/// processes to choose shows it; a plasma machine without a post shows that it needs one.
/// </summary>
public sealed class CutProcessStatus
{
    /// <summary>Nothing to show.</summary>
    public static readonly CutProcessStatus Hidden = new("", "", false, []);

    private CutProcessStatus(string text, string toolTip, bool needsAttention, IReadOnlyList<CutProcessMenuItem> items)
    {
        Text = text;
        ToolTip = toolTip;
        NeedsAttention = needsAttention;
        Items = items;
    }

    /// <summary>The label, such as "130 A"; blank when hidden.</summary>
    public string Text { get; }

    public string ToolTip { get; }

    /// <summary>Whether to show the label as a warning: no post is set, or the post lacks the nest's process.</summary>
    public bool NeedsAttention { get; }

    /// <summary>The processes to pick from; empty when there is no choice.</summary>
    public IReadOnlyList<CutProcessMenuItem> Items { get; }

    /// <summary>Whether the processes are the machine's cut profiles, which Machine Configuration edits.</summary>
    public bool IsCutProfile { get; private init; }

    public bool IsShown => Text.Length > 0;

    /// <summary>The label for <paramref name="nest"/> on <paramref name="machine"/>, whose post is <paramref name="post"/> when it offers processes.</summary>
    public static CutProcessStatus For(Nest nest, MachineConfig machine, IPostProcessChoices post)
    {
        if (nest == null || machine == null)
            return Hidden;
        if (post == null)
            return machine.Type == MachineType.Plasma && string.IsNullOrWhiteSpace(machine.PostProcessor)
                ? new("No post", $"{machine.Name} has no post, so there is no amperage to choose. "
                    + "Set Post in Tools > Machine Configuration.", true, [])
                : Hidden;

        var choices = post.ProcessChoices(nest.Material?.Name ?? "", nest.Thickness, nest.Units);
        var current = nest.CutProcess.Length == 0
            ? choices.FirstOrDefault()
            : choices.FirstOrDefault(choice => choice.Key == nest.CutProcess);
        var isMissing = current == null && nest.CutProcess.Length > 0;
        if (current == null && !isMissing)
            return Hidden;

        // Picking the default stores its key, so reordering the post's table never changes this nest.
        var items = choices.Count > 1 || isMissing
            ? choices.Select(choice => new CutProcessMenuItem(choice.Text, choice.Key, choice == current)).ToList()
            : [];
        var isCutProfile = post is MachineCutProfiles;
        if (isMissing)
            return new(nest.CutProcess, "The settings have no such process for this material and "
                + "thickness, so the nest cannot be posted. Click to pick another.", true, items)
            { IsCutProfile = isCutProfile };
        return new(current.Text, items.Count > 0
            ? "Click to change the process this nest is cut with"
            : "The only process on file for this material and thickness", false, items)
        { IsCutProfile = isCutProfile };
    }
}

/// <summary>One process in the status bar's menu; <see cref="Key"/> is what the nest stores.</summary>
public sealed record CutProcessMenuItem(string Text, string Key, bool Checked);
