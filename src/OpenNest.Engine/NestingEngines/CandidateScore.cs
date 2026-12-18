#nullable enable
using System.Linq;
using OpenNest.Engine.Jobs;

namespace OpenNest.Engine.NestingEngines;

/// <summary>Ranks whole-job candidate results: a valid layout before an invalid one, then the
/// fewest unplaced parts, then the lowest <see cref="NestJobCost"/>, then the largest
/// <see cref="NestJobCost.CompactnessOffcut(NestJob, NestJobResult)"/> (without salvage credit every
/// one-sheet layout costs the same), then the largest free strip at any size (offcuts too small to
/// salvage all count as none, yet a wider drop is still the better one); remaining ties keep
/// candidate order.</summary>
internal sealed record CandidateScore(
    NestJobResult Result, bool Valid, int Unplaced, double Cost, double Offcut, int Order, bool Priced,
    double Strip = 0)
{
    public static CandidateScore Of(NestJob job, NestJobResult result, int order)
    {
        var valid = NestLayoutCheck.Violations(job, result).Count == 0;
        var placed = result.Plates.Sum(p => p.Placements.Count);
        var unplaced = System.Math.Max(0, job.Parts.Sum(p => p.Quantity) - placed);
        // Cost needs every placement to name a known part, which only a valid result guarantees.
        var cost = valid ? NestJobCost.Evaluate(job, result) : double.PositiveInfinity;
        var (offcut, strip) = valid ? NestJobCost.CompactnessOffcuts(job, result) : (0, 0);
        return new CandidateScore(result, valid, unplaced, cost, offcut, order, NestJobCost.UsesExplicitCosts(job), strip);
    }

    public bool IsBetterThan(CandidateScore other)
    {
        if (Valid != other.Valid)
            return Valid;
        if (Unplaced != other.Unplaced)
            return Unplaced < other.Unplaced;
        if (Priced && Cost != other.Cost)
            return Cost < other.Cost;
        var scale = System.Math.Max(1, System.Math.Max(System.Math.Abs(Cost), System.Math.Abs(other.Cost)));
        if (double.IsFinite(Cost) && double.IsFinite(other.Cost) && System.Math.Abs(Cost - other.Cost) > 1e-9 * scale)
            return Cost < other.Cost;
        var offcutScale = System.Math.Max(1, System.Math.Max(Offcut, other.Offcut));
        if (System.Math.Abs(Offcut - other.Offcut) > 1e-9 * offcutScale)
            return Offcut > other.Offcut;
        var stripScale = System.Math.Max(1, System.Math.Max(Strip, other.Strip));
        if (System.Math.Abs(Strip - other.Strip) > 1e-9 * stripScale)
            return Strip > other.Strip;
        return Order < other.Order;
    }
}
