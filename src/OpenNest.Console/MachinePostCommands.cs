using System;
using System.Linq;
using OpenNest;
using OpenNest.Desktop;
using OpenNest.Forms;

/// <summary>The post of the nest's machine, for --post without a name. See docs/post-verification.md.</summary>
static partial class NestConsole
{
    /// <summary>The loaded post --post names, or null when none has that name.</summary>
    static IPostProcessor FindPost(Options options) => options.LoadedPosts?.FirstOrDefault(p =>
        p.Name.Equals(options.PostName, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Gives --post without a name the post of <paramref name="nest"/>'s machine, before anything
    /// is nested; false after printing why there is none. A named post that is not the machine's is
    /// used as asked, with a warning.
    /// </summary>
    static bool ChoosePost(Nest nest, Options options)
    {
        options.LoadedPosts ??= LoadPostProcessors(ResolvePostsDir(options));
        var machinePost = options.Machines.PostFor(nest, options.LoadedPosts);
        WarnIfOffline(options);
        if (options.PostName != null)
        {
            if (FindPost(options) is { } named && machinePost.Mismatch(named) is { } mismatch)
                Console.Error.WriteLine($"Warning: {mismatch} Posting with {named.Name}, as --post asks.");
            return true;
        }

        if (machinePost.Post == null)
        {
            Console.Error.WriteLine($"Error: {machinePost.Problem} To pick one here, use --post <name>.");
            PrintAvailablePosts(options);
            return false;
        }
        if (options.CompareProgram != null && ReadBackRefusal(machinePost.Post) is { } refusal)
        {
            Console.Error.WriteLine($"Error: {refusal}");
            return false;
        }

        options.PostName = machinePost.Post.Name;
        Console.WriteLine($"Post: {options.PostName} (set on {nest.Machine.Name})");
        return true;
    }

    /// <summary>
    /// Gives <paramref name="post"/> the nest server's settings for it, when the server holds them,
    /// and then what it reads from the nest and its machine, as the desktop does before each post.
    /// False after printing why the server's settings are unusable.
    /// </summary>
    static bool PreparePost(Nest nest, IPostProcessor post, Options options)
    {
        // First: PrepareForNest may choose from the settings, such as Cincinnati CL's cut library.
        var problem = post is IJsonConfigPostProcessor json ? options.Machines.Shared.LoadPostSettings(json) : null;
        WarnIfOffline(options);
        if (problem != null)
        {
            Console.Error.WriteLine($"Error: {SharedSettingsSource.OneLine(problem)} Nothing saved.");
            return false;
        }

        if (post is IPostProcessorNestAware nestAware)
            nestAware.PrepareForNest(nest);
        if (post is IPostProcessorMachineAware machineAware)
            machineAware.UseMachineValues(nest, options.Machines.SavedPostValuesFor(nest));
        if (post is IPostProcessorSourceAware sourceAware)
            sourceAware.UseSource(nest,
                new PostSource(MainStatusText.DisplayVersion(typeof(Program).Assembly), Environment.UserName));
        return true;
    }

    /// <summary>Says, once per run, that the nest server could not be reached and what is used instead.</summary>
    static void WarnIfOffline(Options options)
    {
        if (options.Machines.Shared.TakeOfflineWarning() is { } warning)
            Console.Error.WriteLine($"Warning: {SharedSettingsSource.OneLine(warning)}");
    }

    static void PrintAvailablePosts(Options options)
    {
        if (options.LoadedPosts.Count > 0)
            Console.Error.WriteLine($"Available: {string.Join(", ", options.LoadedPosts.Select(p => p.Name))}");
        else
            Console.Error.WriteLine($"No post processors found in: {ResolvePostsDir(options)}");
    }
}
