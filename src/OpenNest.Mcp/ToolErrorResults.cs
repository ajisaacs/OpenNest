using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace OpenNest.Mcp;

/// <summary>
/// Marks a failed tool call as one. Every tool answers with text and reports a failure as a line
/// starting with <c>Error:</c>; this sets <see cref="CallToolResult.IsError"/> on such a result, so
/// a client need not read the text to tell a failure from a success, and turns an exception a tool
/// lets escape into the same kind of result with its message.
/// </summary>
public static class ToolErrorResults
{
    /// <summary>What a failure line starts with, at the start of the line.</summary>
    public const string Prefix = "Error:";

    /// <summary>
    /// The call-tool filter the server installs: one tool at a time through <paramref name="gate"/>,
    /// with the tool's failures marked. An escaped exception is logged before it becomes a result.
    /// </summary>
    public static McpRequestFilter<CallToolRequestParams, CallToolResult> CallToolFilter(SessionToolGate gate)
    {
        ArgumentNullException.ThrowIfNull(gate);
        return next => (context, token) => gate.RunAsync(
            gated => RunAsync(
                running => next(context, running),
                gated,
                ex => context.Services?.GetService<ILoggerFactory>()?.CreateLogger(typeof(ToolErrorResults))
                    .LogError(ex, "Tool '{Tool}' failed", context.Params?.Name)),
            token);
    }

    /// <summary>
    /// Runs one tool call and gives its result with failures marked: <see cref="Mark"/> for the
    /// result it returns, <see cref="FromException"/> for an exception that <see cref="IsToolFailure"/>
    /// (<paramref name="onFailure"/> sees it first, to log it). Any other exception escapes.
    /// </summary>
    public static async ValueTask<CallToolResult> RunAsync(
        Func<CancellationToken, ValueTask<CallToolResult>> call,
        CancellationToken token,
        Action<Exception> onFailure = null)
    {
        ArgumentNullException.ThrowIfNull(call);
        try
        {
            return Mark(await call(token).ConfigureAwait(false));
        }
        catch (Exception ex) when (IsToolFailure(ex, token))
        {
            onFailure?.Invoke(ex);
            return FromException(ex);
        }
    }

    /// <summary>
    /// True when <paramref name="text"/> reports a failure: one of its lines starts with
    /// <c>Error:</c>. The line need not be the first (a tool may list violations or a verification
    /// report before it), but it starts at the line's first character, so an indented line such as
    /// one group's error inside a larger answer does not count.
    /// </summary>
    public static bool IsErrorText(string text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        var start = 0;
        while (start < text.Length)
        {
            if (string.CompareOrdinal(text, start, Prefix, 0, Prefix.Length) == 0)
                return true;

            var end = text.IndexOf('\n', start);
            if (end < 0)
                break;
            start = end + 1;
        }

        return false;
    }

    /// <summary>
    /// Sets <see cref="CallToolResult.IsError"/> on <paramref name="result"/> when any of its text
    /// blocks <see cref="IsErrorText"/>; the text is left as it is. A result that already says it is
    /// an error stays one.
    /// </summary>
    public static CallToolResult Mark(CallToolResult result)
    {
        if (result?.Content != null && result.Content.OfType<TextContentBlock>().Any(block => IsErrorText(block.Text)))
            result.IsError = true;
        return result;
    }

    /// <summary>
    /// False for what is not the tool's own failure and must reach the SDK as it is: the request's
    /// cancellation, and a protocol error (<see cref="McpProtocolException"/>: an unknown tool or a
    /// malformed request, answered as a JSON-RPC error). Everything else a tool call throws is one,
    /// including a wrong or missing argument and a time-out the caller did not ask for.
    /// </summary>
    public static bool IsToolFailure(Exception exception, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is not McpProtocolException
            && !(exception is OperationCanceledException && token.IsCancellationRequested);
    }

    /// <summary>The error result for an exception a tool let escape: <c>Error:</c> and its message.</summary>
    public static CallToolResult FromException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var message = string.IsNullOrWhiteSpace(exception.Message) ? exception.GetType().Name : exception.Message;
        return new CallToolResult
        {
            IsError = true,
            Content = [new TextContentBlock { Text = $"{Prefix} {message}" }],
        };
    }
}
