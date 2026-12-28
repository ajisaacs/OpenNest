using System;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace OpenNest.CNC.Reading;

/// <summary>
/// Says what a pattern match that ran out of time was doing, for the error a reader gives.
/// </summary>
public static class MatchTimeouts
{
    private const int ExcerptLength = 40;

    private static readonly char[] LineBreaks = { '\r', '\n' };

    /// <summary>
    /// What ran out of time: the time limit, the start of the text being matched, the pattern,
    /// and the method that ran the match (the first one on the timeout's stack outside the
    /// pattern matcher). Reads as the end of a sentence, with no full stop.
    /// </summary>
    public static string Describe(RegexMatchTimeoutException timeout)
    {
        ArgumentNullException.ThrowIfNull(timeout);
        return $"it took longer than {timeout.MatchTimeout.TotalSeconds:0.###} s to match "
            + $"\"{Excerpt(timeout.Input)}\" against the pattern {timeout.Pattern}, "
            + $"in {MethodOf(timeout)}";
    }

    /// <summary>The first line of the text, cut short when it is long.</summary>
    private static string Excerpt(string text)
    {
        var line = (text ?? "").Split(LineBreaks)[0];
        return line.Length <= ExcerptLength ? line : line[..ExcerptLength] + "...";
    }

    private static string MethodOf(Exception thrown)
    {
        foreach (var frame in new StackTrace(thrown).GetFrames())
        {
            var method = frame.GetMethod();
            var type = method?.DeclaringType;
            if (type != null && !IsPatternMatcher(type))
                return $"{type.FullName?.Replace('+', '.')}.{method.Name}";
        }
        return "a method that left no trace";
    }

    private static bool IsPatternMatcher(Type type) =>
        type.Namespace?.StartsWith(typeof(Regex).Namespace, StringComparison.Ordinal) == true;
}
