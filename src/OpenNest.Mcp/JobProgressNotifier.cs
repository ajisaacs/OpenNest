using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using ModelContextProtocol;
using OpenNest.Engine.Jobs;

namespace OpenNest.Mcp
{
    /// <summary>
    /// Turns a whole-job solve's progress into MCP progress notifications, so a client sees a long
    /// Auto Nest working instead of a silent call it may give up on: the best plan's sheets and
    /// unplaced parts when it improves, and the elapsed time at least every
    /// <see cref="HeartbeatInterval"/> while the engine reports nothing new. Engine reports come
    /// often; at most one notification goes out per <see cref="MinimumInterval"/>, except a better
    /// plan. Without a client progress token the MCP reporter drops every notification.
    /// </summary>
    public sealed class JobProgressNotifier : IProgress<NestJobProgress>, IDisposable
    {
        public static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(15);
        public static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(2);

        private readonly IProgress<ProgressNotificationValue> client;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly Timer heartbeat;
        private readonly object sync = new();
        private readonly int? limitSeconds;
        private string stage;
        private string plan = "no plan yet";
        private TimeSpan? lastSent;
        private float sequence;

        /// <param name="client">The tool call's progress reporter; null sends nothing.</param>
        /// <param name="stage">What is running, such as "Auto Nest" or "60 x 120 (2 of 5)".</param>
        /// <param name="limit">The solve's time limit, shown with the elapsed time; null for none.</param>
        public JobProgressNotifier(IProgress<ProgressNotificationValue> client, string stage, TimeSpan? limit = null)
        {
            this.client = client;
            this.stage = stage;
            limitSeconds = limit is { } l ? (int)System.Math.Ceiling(l.TotalSeconds) : null;
            heartbeat = new Timer(_ => Send(force: true), null, HeartbeatInterval, HeartbeatInterval);
        }

        /// <summary>Starts reporting a new stage, keeping the clock running.</summary>
        public void Stage(string name)
        {
            lock (sync)
            {
                stage = name;
                plan = "no plan yet";
            }
            Send(force: true);
        }

        public void Report(NestJobProgress value)
        {
            if (value == null)
                return;
            var better = false;
            if (value.Stage == NestJobStage.PlanImproved && value.Plan is { } result)
            {
                var sheets = result.Plates.Count;
                var unplaced = result.Fulfillment.Sum(f => f.Unplaced);
                lock (sync)
                    plan = $"best plan {sheets} sheet(s)" + (unplaced > 0 ? $", {unplaced} part(s) unplaced" : "");
                better = true;
            }
            Send(force: better);
        }

        /// <summary>Sends the current state unless one went out within <see cref="MinimumInterval"/>.</summary>
        private void Send(bool force)
        {
            if (client == null)
                return;
            ProgressNotificationValue note;
            lock (sync)
            {
                var now = clock.Elapsed;
                if (!force && lastSent is TimeSpan sent && now - sent < MinimumInterval)
                    return;
                lastSent = now;
                var elapsed = (int)now.TotalSeconds;
                var time = limitSeconds is int limit ? $"{elapsed} s of {limit} s" : $"{elapsed} s";
                note = new ProgressNotificationValue
                {
                    // Progress must increase with every notification.
                    Progress = ++sequence,
                    Message = $"{stage}: {plan}, {time}",
                };
            }
            try
            {
                client.Report(note);
            }
            catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
            {
                // The call ended while the solve was finishing; nothing is listening.
            }
        }

        public void Dispose() => heartbeat.Dispose();
    }
}
