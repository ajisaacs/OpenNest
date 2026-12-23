#nullable enable
using System;
using System.Threading;

namespace OpenNest.Engine.Jobs.Cutouts;

/// <summary>
/// An engine under a time limit, which the cutout pre-pass <see cref="NestPipeline"/> runs before
/// it must share. Engines without it get the whole pre-pass, however long it takes.
/// </summary>
internal interface ICutoutPrepassLimiter
{
    /// <summary>
    /// Runs <paramref name="prepare"/> on <paramref name="job"/>, giving it a token that ends the
    /// pre-pass early: it then answers with the bundles finished by then, or null without any.
    /// That token must also follow <paramref name="token"/>, the caller's own cancellation.
    /// </summary>
    CutoutPipelinePrepass? PrepareCutouts(NestJob job, Func<CancellationToken, CutoutPipelinePrepass?> prepare,
        CancellationToken token);
}
