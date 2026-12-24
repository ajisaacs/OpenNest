using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>One page of saved-nest metadata returned by <c>GET /api/nests/query</c>.</summary>
public sealed class NestPage : IBrowsePage
{
    /// <summary>At most <see cref="Limit"/> matching records, in the requested order.</summary>
    public IReadOnlyList<NestRecord> Items { get; init; } = Array.Empty<NestRecord>();

    /// <summary>Number of records matching the search across all pages.</summary>
    public int Total { get; init; }

    public int Offset { get; init; }

    public int Limit { get; init; }

    /// <summary>
    /// One entry per record in <see cref="Items"/>, in the same order, when the query filtered by
    /// part (<see cref="NestQuery.Part"/>); null, and left out of the JSON, otherwise.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<NestPartMatch>? PartMatches { get; init; }

    int IBrowsePage.ItemCount => Items.Count;
}

/// <summary>The drawings of one nest whose names matched a part search.</summary>
public sealed class NestPartMatch
{
    public Guid NestId { get; init; }

    /// <summary>One entry per matching name, ordered by name; drawings sharing a name are added together.</summary>
    public IReadOnlyList<NestPartCount> Parts { get; init; } = Array.Empty<NestPartCount>();

    /// <summary>The matching parts with their nested counts, such as "PT01 (6), PT02 (1)".</summary>
    public string Describe() =>
        string.Join(", ", Parts.Select(part => $"{part.Name} ({part.Nested:N0})"));
}
