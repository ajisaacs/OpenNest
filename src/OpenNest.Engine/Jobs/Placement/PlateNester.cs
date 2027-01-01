using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.Jobs.Placement.Fillers;
using OpenNest.Geometry;
namespace OpenNest.Engine.Jobs.Placement;

/// <summary>
/// Built-in placement strategy for the whole-job runner, for every entry in
/// <see cref="PlacementStrategies"/>. Fills each candidate trial with a <see cref="PlateFiller"/>
/// on a fresh private plate and owns its own run-scoped bookkeeping: remaining demand is read
/// from the request and placement counts are derived from returned placements, so the filler's
/// private <see cref="NestItem.Quantity"/> mutations never feed back into job accounting.
/// </summary>
/// <remarks>
/// The identity/progress boundary mechanics live in <see cref="CandidatePlacementContext"/>: one
/// private <see cref="Drawing"/> per requirement is created once per solve and reused across every
/// candidate trial (the runner reuses one <see cref="IPlateNester"/> instance per job). This is safe
/// because the fillers mutate <see cref="NestItem.Quantity"/> (per-trial) and canonical-frame copies,
/// never the shared <see cref="Drawing"/> or its <c>Quantity</c>. Identity is by Drawing reference,
/// never by name. Each trial gets a fresh private <see cref="Plate"/> and filler, so learned angles
/// never cross trials.
/// </remarks>
internal sealed class PlateNester : IPlateNester
{
    private readonly Func<Plate, PlateFiller> fillerFactory;
    private readonly OrderedPlateNester restrictedRotationNester = new();
    private readonly CandidatePlacementContext context = new();
    private readonly Dictionary<string, Shape> perimeters = new(StringComparer.Ordinal);

    /// <param name="fillerFactory">Builds the trial's filler; injectable for tests.</param>
    internal PlateNester(Func<Plate, PlateFiller> fillerFactory)
    {
        this.fillerFactory =
            fillerFactory ?? throw new ArgumentNullException(nameof(fillerFactory));
    }

    public PlateCandidate Place(
        PlatePlacementRequest request,
        IProgress<NestJobProgress> progress = null,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        token.ThrowIfCancellationRequested();

        // No filler can express a locked or bounded rotation (start == end == 0 reads as
        // "unconstrained"): the Pairs/RectBestFit strategies rotate freely and the strip fills
        // try two classification angles, so they can return poses the requirement's
        // RotationPolicy forbids. Restricted requirements go to the policy-aware ordered nester,
        // which only proposes allowed angles and validates each pose.
        if (request.Parts.Any(part => part.Rotation.Kind != RotationPolicyKind.Automatic))
            return restrictedRotationNester.Place(request, progress, token);

        var plate = DrawingJobMapper.CreatePlate(request.Stock);
        // Quantity is the request's remaining demand; the filler may mutate these per-trial items,
        // and that mutation is deliberately discarded — placement counts come from the result.
        var items = context.CreateItems(request.Parts);

        var filler =
            fillerFactory(plate)
            ?? throw new InvalidOperationException("Filler factory returned null.");
        var legacyProgress = CandidateProgressBridge.Create(progress, request.Stock.Id);
        var parts = filler.Nest(items, legacyProgress, token);
        token.ThrowIfCancellationRequested();
        if (parts == null)
            throw new InvalidOperationException("Filler returned null placements.");

        return new PlateCandidate(
            context.MapPlacements(parts).ConvertAll(pose => PulledInside(pose, request)));
    }

    /// <summary>
    /// The pose, moved back to the work area's edge when the part ends within the fillers'
    /// tolerance past it. The fillers keep a part, or an interlocked pair, that fits their area
    /// to within the geometry tolerance (<see cref="NestTolerances.WorkAreaSlack"/>), which with
    /// the outline's own reach can be past what the runner's candidate validation allows, and it
    /// refuses the whole plate. The move is a small part of the spacing slack, so the part's
    /// neighbors stay legal. A part on the edge is not touched, and one farther out is left for
    /// the validation to refuse.
    /// The part is measured as the validation does: where rounded arc ends leave two radii, the
    /// box of a turned program can differ from its turned contour's by the same tolerance.
    /// </summary>
    private NestJobPlacement PulledInside(NestJobPlacement pose, PlatePlacementRequest request)
    {
        if (PerimeterOf(pose.PartId, request) is not { } perimeter)
            return pose;
        var workArea = request.Stock.WorkArea;
        var box = NestJobPlacementValidator.TransformContour(perimeter, pose).BoundingBox;
        var x = Pull(workArea.Left - box.Left, box.Right - workArea.Right);
        var y = Pull(workArea.Bottom - box.Bottom, box.Top - workArea.Top);
        return x == 0 && y == 0 ? pose : pose with { X = pose.X + x, Y = pose.Y + y };
    }

    /// <summary>The requirement's own outline, or null when it cannot be read.</summary>
    private Shape PerimeterOf(string partId, PlatePlacementRequest request)
    {
        if (!perimeters.TryGetValue(partId, out var perimeter))
        {
            var part = request.Parts.First(candidate => candidate.Id == partId);
            perimeters[partId] = perimeter = JobPartGeometry.TryRead(part.Geometry)?.Perimeter;
        }
        return perimeter;
    }

    /// <summary>
    /// The move along one axis for a part <paramref name="under"/> past the low edge and
    /// <paramref name="over"/> past the high edge (negative when inside): back to the edge it
    /// passed, when that is within reach. A part larger than the work area is moved only while it
    /// then passes the other edge by no more than the validation allows.
    /// </summary>
    private static double Pull(double under, double over)
    {
        if (under + over > NestTolerances.WorkAreaSlack)
            return 0;
        if (InReach(under))
            return under;
        return InReach(over) ? -over : 0;
    }

    // The fillers' tolerance is on the program's box, and the outline may reach as far past it.
    private static bool InReach(double overhang) =>
        overhang > EdgeRounding && overhang <= 2 * NestTolerances.WorkAreaSlack;

    // A part this little past the edge counts as on it.
    private const double EdgeRounding = 0.0000001;
}
