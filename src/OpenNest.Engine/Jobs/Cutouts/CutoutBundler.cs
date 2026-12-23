#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Jobs.Adapters;
using Bundle = OpenNest.Engine.Jobs.Cutouts.CutoutPipelinePrepass.Bundle;

namespace OpenNest.Engine.Jobs.Cutouts;

/// <summary>Builds <see cref="CutoutPipelinePrepass"/>'s frame bundles, one frame copy at a time.
/// Demand and bundles change only once a copy's inserts are chosen, so between copies they always
/// describe the whole job.</summary>
internal sealed class CutoutBundler
{
    // A job with thousands of repeats still offers the residual as ordinary demand;
    // do not multiply expensive Clipper/Fill preparation by every physical instance.
    // Counts the bundles the lattice and NFP searches were consulted for.
    private const int MaxSearchedBundlesPerJob = 32;

    // Bundles packed as discs alone cost a few analytic passes each, so a job of repeated
    // rings nests them all; this only bounds the preparation of a very large job.
    private const int MaxBundlesPerJob = 4096;

    private readonly NestJob original;
    private readonly CancellationToken token;
    private readonly double spacing;
    private readonly CutoutMemo memo = new();
    private readonly Dictionary<string, int> remaining;
    private readonly Dictionary<string, JobPartGeometry?> geometry;

    // Proxies join these as they are built, so a larger frame can take one as an insert.
    private readonly List<NestJobPart> offers;
    private readonly Dictionary<string, NestJobPart> requirements;
    private readonly Dictionary<string, bool> round;

    // An insert's outline cannot fit a hole of smaller area; bolt holes skip the searches.
    private readonly Dictionary<string, double> outline;

    // Lattice and NFP placement read a part's holes as free space, so they take as inserts
    // only parts whose holes no part of the job fits by area: no later insert can land in
    // one. Proxies are never solid; their frames' holes hold reserved inserts.
    private readonly Dictionary<string, bool> solid;
    private readonly Dictionary<string, Bundle> bundles = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<NestJobPart>> byFrame = new(StringComparer.Ordinal);

    // A proposal depends on the frame, the hole and the offered inserts with their local
    // rotation policies, not on the frame angle itself: automatic-rotation inserts ask the
    // same question at every angle, and so does every instance of the same frame while the
    // remaining demand is unchanged. Replay those answers.
    private readonly Dictionary<string, (IReadOnlyList<NestJobPlacement> Poses, bool Searched)> proposals =
        new(StringComparer.Ordinal);
    private int searchedBundles;

    private sealed record FrameFill(IReadOnlyList<NestJobPlacement> Inserts, double Angle, bool Searched);

    internal CutoutBundler(NestJob original, CancellationToken token)
    {
        this.original = original;
        this.token = token;
        // One reservation vector works for every offered stock. Current jobs cannot
        // represent stock-conditional insert quantities; use the largest spacing.
        spacing = original.Plates.Max(p => p.PartSpacing);
        remaining = original.Parts.ToDictionary(p => p.Id, p => p.Quantity);
        geometry = original.Parts.ToDictionary(p => p.Id, p => memo.Read(p.Geometry));
        offers = original.Parts.ToList();
        requirements = original.Parts.ToDictionary(p => p.Id);
        round = original.Parts.ToDictionary(p => p.Id, p => geometry[p.Id] is { } g
            && memo.ItemOf(g).FillRatio >= CutoutCirclePacker.MinFillRatio);
        outline = original.Parts.ToDictionary(p => p.Id, p => geometry[p.Id] is { } g
            ? System.Math.Abs(g.Perimeter.Area()) : double.PositiveInfinity);
        var smallestOutline = outline.Values.DefaultIfEmpty(double.PositiveInfinity).Min();
        solid = original.Parts.ToDictionary(p => p.Id, p => geometry[p.Id] is { } g
            && g.Cutouts.All(c => System.Math.Abs(c.Area()) < smallestOutline));
    }

    /// <summary>Every bundle built so far, by proxy id.</summary>
    internal IReadOnlyDictionary<string, Bundle> Bundles => bundles;

    /// <summary>Bundles as many copies of every frame as take an insert.</summary>
    internal void BundleFrames(Action<int>? bundled = null)
    {
        // Smallest first: a frame can only hold smaller parts, so its candidate inner bundles
        // already exist, and small holes take small inserts before large holes are tried.
        var frames = original.Parts.Where(p => geometry[p.Id] is { Cutouts.Count: > 0 })
            .OrderBy(p => System.Math.Abs(geometry[p.Id]!.Perimeter.Area()))
            .ToArray();
        foreach (var frame in frames)
        {
            byFrame[frame.Id] = new List<NestJobPart>();
            for (var instance = 0; instance < frame.Quantity; instance++)
            {
                token.ThrowIfCancellationRequested();
                if (bundles.Count >= MaxBundlesPerJob)
                    return;
                var fill = BestFill(frame);
                if (fill.Inserts.Count == 0)
                    break;
                AddBundle(frame, instance, fill);
                bundled?.Invoke(bundles.Count);
            }
        }
    }

    /// <summary>The job the engine solves: a proxy for each bundle no other frame took, and the
    /// demand no bundle reserves.</summary>
    internal NestJob EngineJob()
    {
        var transformed = new List<NestJobPart>();
        foreach (var part in original.Parts)
        {
            // A proxy another frame took as an insert is reserved inside that frame's bundle.
            if (byFrame.TryGetValue(part.Id, out var proxies))
                transformed.AddRange(proxies.Where(p => remaining[p.Id] > 0));
            if (remaining[part.Id] > 0)
                transformed.Add(new NestJobPart(part.Id, part.Geometry, remaining[part.Id],
                    part.Priority, part.Rotation));
        }
        return new NestJob(transformed, original.Plates, original.Options);
    }

    /// <summary>The frame angle whose cutouts seat the most, with what they seat.</summary>
    private FrameFill BestFill(NestJobPart frame)
    {
        var best = new FrameFill(Array.Empty<NestJobPlacement>(), 0, false);
        var searched = false;
        // Outer-perimeter symmetry cannot deduplicate asymmetric cutouts.
        foreach (var angle in frame.Rotation.EnumerateAngles(maxSamples: 16))
        {
            token.ThrowIfCancellationRequested();
            if (!NestUnplacedParts.FitsOfferedStock(frame, angle, original.Plates))
                continue;
            var inserts = FillCutouts(frame, angle, ref searched);
            if (CutoutSeatedArea.More(Weight(inserts), Weight(best.Inserts)))
                best = new FrameFill(inserts, angle, false);
        }
        return best with { Searched = searched };
    }

    /// <summary>Checked inserts for every cutout of one frame copy at <paramref name="angle"/>.</summary>
    private IReadOnlyList<NestJobPlacement> FillCutouts(NestJobPart frame, double angle, ref bool searched)
    {
        var local = new List<NestJobPlacement>();
        var available = new Dictionary<string, int>(remaining);
        var cutouts = geometry[frame.Id]!.Cutouts;
        for (var hole = 0; hole < cutouts.Count; hole++)
        {
            token.ThrowIfCancellationRequested();
            var eligible = Eligible(frame, angle, System.Math.Abs(cutouts[hole].Area()), available);
            var flat = eligible.Where(p => solid.GetValueOrDefault(p.Id)).ToArray();
            var nested = CutoutCirclePacker.RoundHole(cutouts[hole]) == null
                ? Array.Empty<NestJobPart>()
                : eligible.Where(p => round[p.Id] && !solid.GetValueOrDefault(p.Id)).ToArray();
            if (flat.Length == 0 && nested.Length == 0)
                continue;
            foreach (var pose in Propose(frame, hole, flat, nested, ref searched))
            {
                token.ThrowIfCancellationRequested();
                if (!requirements[pose.PartId].Rotation.Allows(angle + pose.Rotation) || !ClearsAll(pose, local))
                    continue;
                local.Add(pose);
                available[pose.PartId]--;
            }
        }
        return local;
    }

    /// <summary>The parts and earlier bundles a cutout of <paramref name="holeArea"/> may be offered.</summary>
    private NestJobPart[] Eligible(NestJobPart frame, double angle, double holeArea,
        Dictionary<string, int> available) =>
        offers.Where(p => p.Id != frame.Id && available[p.Id] > 0
                && p.Priority == frame.Priority && outline[p.Id] <= holeArea
                && (!bundles.TryGetValue(p.Id, out var b)
                    || (b.FrameId != frame.Id && b.Levels < CutoutPipelinePrepass.MaxLevels)))
            .Select(p => new NestJobPart(p.Id, p.Geometry, available[p.Id],
                p.Priority, LocalRotation(p.Rotation, angle)))
            .ToArray();

    private bool ClearsAll(NestJobPlacement pose, List<NestJobPlacement> others) =>
        others.All(other => memo.Clears(geometry[other.PartId]!, other, geometry[pose.PartId]!, pose, spacing));

    /// <summary>Reserves the chosen inserts and one frame copy under a new proxy.</summary>
    private void AddBundle(NestJobPart frame, int instance, FrameFill fill)
    {
        var proxyId = $"{CutoutPipelinePrepass.ProxyPrefix}{frame.Id}-{instance}";
        if (requirements.ContainsKey(proxyId))
            throw new InvalidOperationException("Cutout proxy ID collides with a requirement.");
        var levels = 1 + fill.Inserts.Max(p => bundles.TryGetValue(p.PartId, out var b) ? b.Levels : 1);
        bundles.Add(proxyId, new Bundle(frame.Id, fill.Inserts, levels, outline[frame.Id] + Weight(fill.Inserts)));
        if (fill.Searched)
            searchedBundles++;
        var proxy = new NestJobPart(proxyId, frame.Geometry, 1, frame.Priority, RotationPolicy.Fixed(fill.Angle));
        byFrame[frame.Id].Add(proxy);
        remaining[frame.Id]--;
        foreach (var pose in fill.Inserts)
            remaining[pose.PartId]--;
        offers.Add(proxy);
        requirements.Add(proxyId, proxy);
        geometry.Add(proxyId, geometry[frame.Id]);
        outline.Add(proxyId, outline[frame.Id]);
        round.Add(proxyId, round[frame.Id]);
        remaining.Add(proxyId, 1);
    }

    private IReadOnlyList<NestJobPlacement> Propose(NestJobPart frame, int hole,
        NestJobPart[] flat, NestJobPart[] nested, ref bool searched)
    {
        // Past the limit a hole is offered to the disc packer alone.
        var search = searchedBundles < MaxSearchedBundlesPerJob;
        var key = ProposalKey(frame, hole, flat, nested, search);
        if (!proposals.TryGetValue(key, out var proposed))
        {
            proposed = Search(frame, hole, flat, nested, search);
            proposals[key] = proposed;
        }
        searched |= proposed.Searched;
        return proposed.Poses;
    }

    // Ties keep the flat router's proposal, which predates nesting.
    private (IReadOnlyList<NestJobPlacement> Poses, bool Searched) Search(NestJobPart frame, int hole,
        NestJobPart[] flat, NestJobPart[] nested, bool search)
    {
        // A round hole whose flat inserts are all round is the disc packer's alone, inside
        // the router too: no lattice or NFP search runs for it.
        var discs = CutoutCirclePacker.RoundHole(geometry[frame.Id]!.Cutouts[hole]) != null
            && flat.All(p => round[p.Id]);
        IReadOnlyList<NestJobPlacement> poses = Array.Empty<NestJobPlacement>();
        if (nested.Length > 0)
            poses = CutoutCirclePacker.Fill(frame, hole,
                flat.Where(p => round[p.Id]).Concat(nested).ToArray(), spacing, memo, token);
        // Seating every flat copy as a disc leaves the slower proposals nothing to beat.
        var flatIds = flat.Select(p => p.Id).ToHashSet(StringComparer.Ordinal);
        if (flat.Length == 0
            || poses.Count(p => flatIds.Contains(p.PartId)) == flat.Sum(p => (long)p.Quantity)
            || !(search || discs))
            return (poses, false);
        var router = CutoutRouter.Fill(frame, hole, flat, spacing, memo, token);
        return (CutoutSeatedArea.More(Weight(poses), Weight(router)) ? poses : router, !discs);
    }

    // Outline area a proposal seats: a nested bundle counts its frame and contents.
    private double Weight(IReadOnlyList<NestJobPlacement> poses) =>
        poses.Sum(p => bundles.TryGetValue(p.PartId, out var b) ? b.Area : outline[p.PartId]);

    private static string ProposalKey(NestJobPart frame, int hole, NestJobPart[] flat, NestJobPart[] nested,
        bool search)
    {
        var key = new System.Text.StringBuilder();
        key.Append(frame.Id).Append('|').Append(hole).Append(search ? "|s" : "|d");
        foreach (var part in flat)
            Append(part, 'f');
        foreach (var part in nested)
            Append(part, 'n');
        return key.ToString();

        void Append(NestJobPart part, char kind)
        {
            var policy = part.Rotation;
            key.Append('|').Append(kind).Append(part.Id).Append(':').Append(part.Quantity).Append(':')
                .Append((int)policy.Kind).Append(':').Append(policy.Start.ToString("R")).Append(':')
                .Append(policy.End.ToString("R")).Append(':').Append(policy.Step.ToString("R")).Append(':')
                .Append(policy.Allow180Equivalent ? 1 : 0);
        }
    }

    private static RotationPolicy LocalRotation(RotationPolicy original, double frameAngle) =>
        original.Kind switch
        {
            RotationPolicyKind.Automatic => RotationPolicy.Automatic,
            RotationPolicyKind.Fixed => RotationPolicy.Fixed(original.Start - frameAngle,
                original.Allow180Equivalent),
            _ => RotationPolicy.BoundedSweep(original.Start - frameAngle,
                original.End - frameAngle, original.Step, original.Allow180Equivalent),
        };
}
