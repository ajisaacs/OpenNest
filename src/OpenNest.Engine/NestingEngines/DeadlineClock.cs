#nullable enable
using System;
using System.Diagnostics;
using System.Threading;

namespace OpenNest.Engine.NestingEngines;

/// <summary>
/// Cancels <see cref="Token"/> at a time limit, or when the caller's token is. It waits on a
/// dedicated thread: a thread-pool timer (<see cref="CancellationTokenSource.CancelAfter(TimeSpan)"/>)
/// can fire many seconds late, or not before the solve ends, when the engine's parallel loops hold
/// every pool thread, as they do on one CPU. Disposing joins that thread, so nothing is cancelled
/// afterwards.
/// </summary>
internal sealed class DeadlineClock : IDisposable
{
    private readonly CancellationTokenSource source;
    private readonly ManualResetEventSlim finished = new();
    private readonly TimeSpan limit;
    private readonly Thread? thread;

    /// <param name="limit">Counted from now; without time left the token starts cancelled.</param>
    internal DeadlineClock(TimeSpan limit, CancellationToken token)
    {
        this.limit = limit;
        source = CancellationTokenSource.CreateLinkedTokenSource(token);
        Token = source.Token;
        if (limit <= TimeSpan.Zero)
        {
            source.Cancel();
            return;
        }
        thread = new Thread(CancelAtLimit) { IsBackground = true, Name = "OpenNest time limit" };
        thread.Start();
    }

    internal CancellationToken Token { get; }

    public void Dispose()
    {
        finished.Set();
        thread?.Join();
        finished.Dispose();
        source.Dispose();
    }

    private void CancelAtLimit()
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            var left = limit - clock.Elapsed;
            if (left <= TimeSpan.Zero)
                break;
            var wait = left.TotalMilliseconds >= int.MaxValue
                ? TimeSpan.FromMilliseconds(int.MaxValue - 1.0)
                : left;
            if (finished.Wait(wait))
                return;
        }
        source.Cancel();
    }
}
