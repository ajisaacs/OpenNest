using System;
using System.Linq;
using OpenNest;
using OpenNest.Desktop;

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

    /// <summary>Hands <paramref name="post"/> what it reads from the nest and its machine, as the desktop does before each post.</summary>
    static void PreparePost(Nest nest, IPostProcessor post, Options options)
    {
        if (post is IPostProcessorNestAware nestAware)
            nestAware.PrepareForNest(nest);
        if (post is IPostProcessorMachineAware machineAware)
            machineAware.UseMachineValues(nest, options.Machines.SavedPostValuesFor(nest));
    }

    static void PrintAvailablePosts(Options options)
    {
        if (options.LoadedPosts.Count > 0)
            Console.Error.WriteLine($"Available: {string.Join(", ", options.LoadedPosts.Select(p => p.Name))}");
        else
            Console.Error.WriteLine($"No post processors found in: {ResolvePostsDir(options)}");
    }
}
