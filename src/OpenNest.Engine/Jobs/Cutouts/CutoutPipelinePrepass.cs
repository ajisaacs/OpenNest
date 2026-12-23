#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Cutouts;

/// <summary>Frame bundles prepared by <see cref="NestPipeline"/> before every whole-job solve:
/// engines place a frame proxy and never see its reserved inserts. Only actually placed
/// proxies expand, and the expanded physical layout is validated again.</summary>
/// <remarks>Bundles may nest: smaller frames are bundled first, so a larger round cutout can
/// take a ring part or an earlier bundle (a ring holding its own inserts) as one round insert.
/// Those go only through <see cref="CutoutCirclePacker"/>, which keeps every disc clear of the
/// others' whole enclosing circles; lattice and NFP placement could seat a part in a ring's
/// empty bore, or over a nested bundle's reserved inserts.</remarks>
internal sealed class CutoutPipelinePrepass : IPipelinePrepass
{
    /// <summary>Most parts on one frame-in-frame chain (flange, washer, smaller washer, slug, and
    /// so on). A set of rings in many sizes chains as deep as its bores allow; this only bounds
    /// the recursion that expands a bundle.</summary>
    internal const int MaxLevels = 32;

    /// <summary>Every frame proxy's part id starts with this; ordinary parts never do.</summary>
    internal const string ProxyPrefix = "__cutout-proxy-";

    /// <summary>True for a job holding frame proxies: a bundled cutout trial's engine job.</summary>
    internal static bool HasProxies(NestJob job) =>
        job.Parts.Any(p => p.Id.StartsWith(ProxyPrefix, StringComparison.Ordinal));

    // Levels: parts on the deepest chain through the frame; Area: the outlines of the frame and
    // everything seated in it, which is what taking the bundle spares the sheet.
    internal sealed record Bundle(string FrameId, IReadOnlyList<NestJobPlacement> LocalInserts,
        int Levels, double Area);
    private readonly IReadOnlyDictionary<string, Bundle> bundles;

    private CutoutPipelinePrepass(NestJob engineJob, IReadOnlyDictionary<string, Bundle> bundles)
    {
        EngineJob = engineJob;
        this.bundles = bundles;
    }

    public NestJob EngineJob { get; }

    public string ReconciliationFailure => "Cutout engine output failed reconciliation";

    internal static CutoutPipelinePrepass? Prepare(NestJob original, CancellationToken token) =>
        Prepare(original, token, token);

    /// <summary>
    /// As <see cref="Prepare(NestJob, CancellationToken)"/>, but <paramref name="stop"/> (which must
    /// also follow <paramref name="token"/>) ends the search early: the bundles finished by then
    /// are kept, as each was checked when it was made, and everything else stays ordinary demand.
    /// </summary>
    /// <param name="bundled">Told the bundle count after each one is made.</param>
    internal static CutoutPipelinePrepass? Prepare(NestJob original, CancellationToken token,
        CancellationToken stop, Action<int>? bundled = null)
    {
        token.ThrowIfCancellationRequested();
        if (original.Plates.Count == 0 || stop.IsCancellationRequested)
            return null;
        var bundler = new CutoutBundler(original, stop);
        try
        {
            bundler.BundleFrames(bundled);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !token.IsCancellationRequested)
        {
            // Out of time, not cancelled: the copy being filled is left out.
        }
        return bundler.Bundles.Count == 0 ? null
            : new CutoutPipelinePrepass(bundler.EngineJob(), bundler.Bundles);
    }

    /// <summary>Reserved insert copies per original requirement whose frame proxy the engine
    /// did not place; call only on engine output that <see cref="TryExpand"/> accepted.</summary>
    public IReadOnlyDictionary<string, int> ReleasedInserts(NestJobResult engineResult)
    {
        var placed = engineResult.Plates.SelectMany(p => p.Placements)
            .Select(p => p.PartId).ToHashSet(StringComparer.Ordinal);
        var released = new Dictionary<string, int>(StringComparer.Ordinal);
        // Nested proxies are never offered to the engine; their outermost frame releases them.
        foreach (var part in EngineJob.Parts)
            if (bundles.TryGetValue(part.Id, out var bundle) && !placed.Contains(part.Id))
                Release(bundle);
        return released;

        void Release(Bundle bundle)
        {
            foreach (var insert in bundle.LocalInserts)
            {
                if (bundles.TryGetValue(insert.PartId, out var nested))
                {
                    released[nested.FrameId] = released.GetValueOrDefault(nested.FrameId) + 1;
                    Release(nested);
                }
                else
                    released[insert.PartId] = released.GetValueOrDefault(insert.PartId) + 1;
            }
        }
    }

    /// <summary>Reject untrusted accounting before expansion. A failed trial is never bindable,
    /// including with allowInvalid. Only actually placed proxies consume reserved inserts;
    /// an unplaced proxy's inserts stay unplaced demand of their own requirements.</summary>
    public bool TryExpand(NestJob original, NestJobResult result, CancellationToken token,
        out NestJobResult? expanded,
        out string failure)
    {
        expanded = null;
        failure = "Invalid cutout engine accounting";
        if (!PipelinePrepassAccounting.Matches(EngineJob, result, token))
            return false;

        var builder = new NestJobResultBuilder(original);
        foreach (var sheet in result.Plates)
        {
            token.ThrowIfCancellationRequested();
            var poses = new List<(string PartId, double X, double Y, double Rotation)>();
            foreach (var pose in sheet.Placements)
            {
                if (!bundles.TryGetValue(pose.PartId, out var bundle))
                {
                    poses.Add((pose.PartId, pose.X, pose.Y, pose.Rotation));
                    continue;
                }
                Expand(bundle, pose.X, pose.Y, pose.Rotation, poses);
            }
            // Canonical stock reference, not an engine-supplied object with altered settings.
            var stock = original.Plates.Single(s => s.Id == sheet.StockId);
            try
            {
                builder.AddSheet(stock, poses);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return false;
            }
        }
        token.ThrowIfCancellationRequested();
        expanded = builder.Build(result.StopReason);
        return true;
    }

    // Inserts precede their frame at every level: cutting a frame's cutout releases the slug
    // each insert is cut from, so placed order (innermost first) is the safe cutting order.
    private void Expand(Bundle bundle, double x, double y, double rotation,
        List<(string PartId, double X, double Y, double Rotation)> poses)
    {
        var sine = PortableMath.Sin(rotation);
        var cosine = PortableMath.Cos(rotation);
        foreach (var local in bundle.LocalInserts)
        {
            var insertX = x + local.X * cosine - local.Y * sine;
            var insertY = y + local.X * sine + local.Y * cosine;
            if (bundles.TryGetValue(local.PartId, out var nested))
                Expand(nested, insertX, insertY, rotation + local.Rotation, poses);
            else
                poses.Add((local.PartId, insertX, insertY, rotation + local.Rotation));
        }
        poses.Add((bundle.FrameId, x, y, rotation));
    }
}
