using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;
using OpenNest.IO;

namespace OpenNest.Desktop;

/// <summary>
/// Downloads the latest revision of nest drawings and plans their update
/// (<see cref="LibraryDrawingUpdate"/>). Reads only: the nest and the library are unchanged.
/// </summary>
public static class LibraryUpdateDownload
{
    /// <summary>
    /// Plans updating every one of <paramref name="candidates"/> that can be updated. A download that
    /// fails, or a revision the server no longer has, throws an <see cref="IOException"/> or the
    /// client's own exception.
    /// </summary>
    public static async Task<LibraryDrawingUpdate> PlanAsync(Nest nest, string serverUrl, IDrawingLibrary library,
        IEnumerable<LibraryUpdateCandidate> candidates, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(library);
        ArgumentNullException.ThrowIfNull(candidates);
        var requests = new List<LibraryUpdateRequest>();
        foreach (var candidate in candidates)
        {
            if (!candidate.CanUpdate)
                continue;
            var record = candidate.Record;
            var bytes = await library.GetRevisionPackageAsync(record.Id, record.Revision, cancellationToken)
                ?? throw new IOException($"Revision {record.Revision} of '{record.Name}' is no longer on the server.");
            var contents = await Task.Run(() => DrawingPackage.Read(bytes), cancellationToken);
            requests.Add(new LibraryUpdateRequest(candidate.Drawing, record,
                new LibraryPackage(bytes, contents.Drawing, contents.Units, contents.Warnings)));
        }

        return LibraryDrawingUpdate.Plan(nest, serverUrl, requests);
    }
}
