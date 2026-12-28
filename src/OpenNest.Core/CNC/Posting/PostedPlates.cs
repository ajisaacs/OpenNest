using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.CNC.Posting;

/// <summary>The plates of a nest that a post writes a program for.</summary>
public static class PostedPlates
{
    /// <summary>
    /// The plates with a part to cut, in nest order. An empty plate, or one holding only
    /// display-only parts, gets no program.
    /// </summary>
    public static List<Plate> Of(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return nest.Plates.Where(plate => plate.CutParts.Any()).ToList();
    }
}
