using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The post processor a nest's machine is posted with (<see cref="MachineConfig.PostProcessor"/>),
/// found among the posts loaded on this PC. When there is none to use, <see cref="Problem"/> says
/// why and the user picks a post instead; one is never guessed.
/// </summary>
public sealed class MachinePost
{
    private readonly string machineName;
    private readonly string key;

    private MachinePost(string machineName, string key, IPostProcessor post, string problem)
    {
        this.machineName = machineName;
        this.key = key;
        Post = post;
        Problem = problem;
    }

    /// <summary>The machine's post, or null when it has none or it is not installed on this PC.</summary>
    public IPostProcessor Post { get; }

    /// <summary>Why <see cref="Post"/> is null, for the user; null when there is a post.</summary>
    public string Problem { get; }

    /// <summary>
    /// The post of <paramref name="assigned"/>, the nest's machine, whose configuration is
    /// <paramref name="machine"/> (null when it is not on file).
    /// </summary>
    public static MachinePost Find(NestMachine assigned, MachineConfig machine, IEnumerable<IPostProcessor> posts)
    {
        ArgumentNullException.ThrowIfNull(posts);
        if (assigned == null)
            return None("This nest has no machine. Pick one in Nest > Machine, or pick a post.");
        if (machine == null)
            return None($"The machine {assigned.Name} is not on file, so its post is not known. Pick a post.");
        if (string.IsNullOrWhiteSpace(machine.PostProcessor))
            return None($"{machine.Name} has no post. Set it in Tools > Machine Configuration, or pick a post.");

        var post = posts.FirstOrDefault(candidate => IsKeyOf(machine.PostProcessor, candidate));
        var problem = post == null
            ? $"{machine.Name}'s post, {ShortName(machine.PostProcessor)}, is not installed on this PC. Pick a post."
            : null;
        return new MachinePost(machine.Name, machine.PostProcessor, post, problem);
    }

    /// <summary>
    /// That the nest's machine posts with another post than <paramref name="chosen"/>, or null when
    /// the machine has no post set or this is it.
    /// </summary>
    public string Mismatch(IPostProcessor chosen)
    {
        ArgumentNullException.ThrowIfNull(chosen);
        return key == null || IsKeyOf(key, chosen)
            ? null
            : $"This nest is for {machineName}, which posts with {Post?.Name ?? ShortName(key)}.";
    }

    /// <summary>What to ask before posting with <paramref name="chosen"/>, or null when there is no <see cref="Mismatch"/>.</summary>
    public string MismatchQuestion(IPostProcessor chosen) =>
        Mismatch(chosen) is { } mismatch ? $"{mismatch}\n\nPost it with {chosen.Name} anyway?" : null;

    /// <summary>
    /// <paramref name="shown"/>, the posts not hidden on this PC, with the machine's own post
    /// added when it is hidden.
    /// </summary>
    public IReadOnlyList<IPostProcessor> AddTo(IReadOnlyList<IPostProcessor> shown)
    {
        ArgumentNullException.ThrowIfNull(shown);
        return Post == null || shown.Contains(Post) ? shown : shown.Append(Post).ToList();
    }

    /// <summary>Whether <paramref name="key"/> names <paramref name="post"/>.</summary>
    public static bool IsKeyOf(string key, IPostProcessor post) =>
        string.Equals(key, SharedSettingsSource.PostKey(post), StringComparison.Ordinal);

    /// <summary>A post's key without its namespace, for a post that is not loaded to give its name.</summary>
    public static string ShortName(string key) => key[(key.LastIndexOf('.') + 1)..];

    private static MachinePost None(string problem) => new(null, null, null, problem);
}
