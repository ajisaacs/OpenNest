using System.Collections.Generic;

namespace OpenNest.CNC.Reading;

/// <summary>A nest rebuilt from a posted program by <see cref="PostedNestBuilder"/>.</summary>
public sealed class PostedNestBuildResult
{
    internal PostedNestBuildResult(Nest nest, IReadOnlyList<PostedProgramWarning> warnings,
        IReadOnlyDictionary<Part, PostedPart> sources)
    {
        Nest = nest;
        Warnings = warnings;
        Sources = sources;
    }

    /// <summary>The rebuilt nest: one plate per posted sheet, its parts in the posted cut order.</summary>
    public Nest Nest { get; }

    /// <summary>What the builder left out or could not build. The reader's own warnings stay on the program.</summary>
    public IReadOnlyList<PostedProgramWarning> Warnings { get; }

    /// <summary>The posted part each placed part was built from.</summary>
    public IReadOnlyDictionary<Part, PostedPart> Sources { get; }
}
