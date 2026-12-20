#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.NestingEngines;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs;

/// <summary>
/// Turns copies back to their type's most common orientation on each sheet, after nesting,
/// wherever the turned copy still fits where it lay (see docs/part-orientation.md). A copy is
/// turned in place: its box keeps its center, or one of its corners, and it must keep the sheet's
/// spacing from every other part, stay inside the box the sheet's parts filled before the pass (so
/// the drop, its salvage credit and the cut-off do not change), in the work area, on an outlined
/// sheet's usable area and off its clamps. Copies nested into each other, such as paired triangles, do not fit turned and
/// keep their turns, so the pass removes only turns the layout did not need. Sheets, parts and
/// their places stay; a result that would fail the layout check after the pass is returned as it
/// came, so the pass never makes a nest worse.
/// </summary>
public static class OrientationTidy
{
    /// <summary>Passes over a sheet; a copy turned back can make room for another.</summary>
    private const int Passes = 2;

    /// <summary>
    /// <paramref name="result"/> with turned copies turned back where they fit, or
    /// <paramref name="result"/> itself when the job does not keep parts one way, nothing could
    /// turn, or the turned layout fails <see cref="NestLayoutCheck"/>.
    /// </summary>
    public static NestJobResult Apply(NestJob job, NestJobResult result, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(result);
        if (!job.Options.KeepsPartsOneWay)
            return result;

        var parts = job.Parts.ToDictionary(p => p.Id, StringComparer.Ordinal);
        var geometry = new Dictionary<string, JobPartGeometry?>(StringComparer.Ordinal);
        JobPartGeometry? GeometryOf(string id) =>
            geometry.TryGetValue(id, out var found) ? found
                : geometry[id] = JobPartGeometry.TryRead(parts[id].Geometry);

        var changed = false;
        var plates = new List<NestJobPlateResult>(result.Plates.Count);
        foreach (var plate in result.Plates)
        {
            token.ThrowIfCancellationRequested();
            var placements = plate.Placements.ToList();
            if (placements.All(p => p.PartId != null && parts.ContainsKey(p.PartId)))
                changed |= TidySheet(plate, placements, parts, GeometryOf, token);
            plates.Add(new NestJobPlateResult(plate.PlateIndex, plate.Stock, placements, plate.CommonLines));
        }
        if (!changed)
            return result;

        var tidied = new NestJobResult(result.Status, result.StopReason, plates, result.Fulfillment, result.StockUsage);
        var violations = NestLayoutCheck.Violations(job, tidied);
        NestTrace.Current?.Write("orientationTidy", new
        {
            turnedBefore = OrientationMix.Turned(job, result),
            turnedAfter = OrientationMix.Turned(job, tidied),
            violations = violations.Count,
        });
        return violations.Count == 0 ? tidied : result;
    }

    private static bool TidySheet(
        NestJobPlateResult plate,
        List<NestJobPlacement> placements,
        IReadOnlyDictionary<string, NestJobPart> parts,
        Func<string, JobPartGeometry?> geometryOf,
        CancellationToken token
    )
    {
        var stock = plate.Stock;
        // Common-line partners share an edge that depends on how each lies: leave them be.
        var grouped = plate.CommonLines.SelectMany(g => g.Placements).ToHashSet();
        var boxes = new Box?[placements.Count];
        for (var i = 0; i < placements.Count; i++)
            boxes[i] = BoxOf(geometryOf(placements[i].PartId), placements[i]);
        var known = boxes.OfType<Box>().ToList();
        if (known.Count == 0)
            return false;
        // The parts' extent before the pass: a turned copy stays inside it, so the drop keeps its size.
        var left = known.Min(b => b.Left);
        var bottom = known.Min(b => b.Bottom);
        var used = new Box(left, bottom, known.Max(b => b.Right) - left, known.Max(b => b.Top) - bottom);

        var changed = false;
        for (var pass = 0; pass < Passes; pass++)
        {
            var turnedThisPass = false;
            foreach (var type in Enumerable.Range(0, placements.Count).GroupBy(i => placements[i].PartId))
            {
                token.ThrowIfCancellationRequested();
                var part = parts[type.Key];
                var shape = geometryOf(type.Key);
                if (shape == null)
                    continue;
                var classes = type.ToDictionary(i => i, i => OrientationMix.ClassOf(part.Geometry, placements[i].Rotation));
                // Equal counts go to the class of the copy placed first on the sheet, never to how
                // classes happen to be numbered.
                var common = classes.GroupBy(c => c.Value)
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Min(c => c.Key)).First().Key;
                // The rotations the common orientation already lies at, most used first.
                var targets = type.Where(i => classes[i] == common)
                    .GroupBy(i => placements[i].Rotation)
                    .OrderByDescending(g => g.Count()).ThenBy(g => g.Key)
                    .Select(g => g.Key).ToList();

                foreach (var index in type.Where(i => classes[i] != common && !grouped.Contains(i)))
                {
                    if (boxes[index] is not { } box)
                        continue;
                    foreach (var rotation in targets)
                    {
                        if (TryTurn(stock, used, placements, boxes, index, shape, box, rotation, geometryOf) is not { } turned)
                            continue;
                        placements[index] = turned;
                        boxes[index] = BoxOf(shape, turned);
                        turnedThisPass = true;
                        break;
                    }
                }
            }
            changed |= turnedThisPass;
            if (!turnedThisPass)
                break;
        }
        return changed;
    }

    /// <summary>The copy at <paramref name="index"/> turned to <paramref name="rotation"/> where
    /// its box keeps its center or a corner, if it fits there; null otherwise.</summary>
    private static NestJobPlacement? TryTurn(
        NestPlateStock stock,
        Box used,
        List<NestJobPlacement> placements,
        Box?[] boxes,
        int index,
        JobPartGeometry shape,
        Box box,
        double rotation,
        Func<string, JobPartGeometry?> geometryOf
    )
    {
        var local = LocalBox(shape, rotation);
        var current = placements[index];
        var anchors = new[]
        {
            new Vector(box.Center.X - local.Center.X, box.Center.Y - local.Center.Y),
            new Vector(box.Left - local.Left, box.Bottom - local.Bottom),
            new Vector(box.Right - local.Right, box.Bottom - local.Bottom),
            new Vector(box.Left - local.Left, box.Top - local.Top),
            new Vector(box.Right - local.Right, box.Top - local.Top),
        };
        var tried = new List<Vector>();
        foreach (var anchor in anchors)
        {
            if (tried.Any(t => t.DistanceTo(anchor) <= Tolerance.Epsilon))
                continue;
            tried.Add(anchor);
            var pose = current with { X = anchor.X, Y = anchor.Y, Rotation = rotation };
            if (Fits(stock, used, placements, boxes, index, shape, pose, geometryOf))
                return pose;
        }
        return null;
    }

    private static bool Fits(
        NestPlateStock stock,
        Box used,
        List<NestJobPlacement> placements,
        Box?[] boxes,
        int index,
        JobPartGeometry shape,
        NestJobPlacement pose,
        Func<string, JobPartGeometry?> geometryOf
    )
    {
        var box = BoxOf(shape, pose);
        var work = stock.WorkArea;
        var slack = NestTolerances.WorkAreaSlack;
        if (box.Left < work.X - slack || box.Bottom < work.Y - slack
            || box.Right > work.Right + slack || box.Top > work.Top + slack)
            return false;
        if (box.Left < used.Left - slack || box.Bottom < used.Bottom - slack
            || box.Right > used.Right + slack || box.Top > used.Top + slack)
            return false;

        var clamp = stock.ClampClearance;
        if (stock.ClampZones.Any(z => z.Bounds.Offset(clamp).Intersects(box)))
            return false;

        var prepared = NestLayoutCheck.Prepare(shape, pose, stock.PartSpacing);
        if (!NestLayoutCheck.InsideOutline(prepared, stock, slack))
            return false;

        var reach = box.Offset(stock.PartSpacing + Tolerance.Epsilon);
        for (var other = 0; other < placements.Count; other++)
        {
            if (other == index || boxes[other] is not { } near || !reach.Intersects(near))
                continue;
            if (geometryOf(placements[other].PartId) is not { } neighbor
                || !NestLayoutCheck.Clears(prepared, neighbor, placements[other]))
                return false;
        }
        return true;
    }

    private static Box? BoxOf(JobPartGeometry? shape, NestJobPlacement pose)
    {
        if (shape == null)
            return null;
        var local = LocalBox(shape, pose.Rotation);
        return new Box(local.X + pose.X, local.Y + pose.Y, local.Length, local.Width);
    }

    /// <summary>The perimeter's box turned by <paramref name="rotation"/> about the origin.</summary>
    private static Box LocalBox(JobPartGeometry shape, double rotation)
    {
        var turned = (Shape)shape.Perimeter.Clone();
        turned.Rotate(rotation);
        turned.UpdateBounds();
        return turned.BoundingBox;
    }
}
