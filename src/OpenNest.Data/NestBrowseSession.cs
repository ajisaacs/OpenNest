namespace OpenNest.Data;

/// <summary>
/// Browse state for the Database-mode Open dialog: the requested search, sort and page,
/// and the last page applied. Paging, superseding and disposal follow
/// <see cref="BrowseSession{TPage, TSort}"/>. Call from one thread (the UI thread).
/// </summary>
public sealed class NestBrowseSession : BrowseSession<NestPage, NestSortField>
{
    private readonly INestRepository _repository;

    public NestBrowseSession(INestRepository repository, int pageSize = NestQuery.DefaultLimit,
        NestSortField sort = NestSortField.SavedAt, bool descending = true)
        : base(pageSize, NestQuery.MaxLimit, Enum.IsDefined(sort) ? sort : NestSortField.SavedAt, descending)
    {
        ArgumentNullException.ThrowIfNull(repository);
        _repository = repository;
    }

    /// <summary>Whether superseded nests (parts moved into another nest) are left out.</summary>
    public bool HideSuperseded { get; private set; }

    /// <summary>Trimmed part name text of the latest request; blank means any part.</summary>
    public string Part { get; private set; } = "";

    /// <summary>What the search and part text match, such as "nests with part "PT01"".</summary>
    public string MatchDescription
    {
        get
        {
            var matching = Search.Length == 0 ? "" : $" matching \"{Search}\"";
            var withPart = Part.Length == 0 ? "" : $" with part \"{Part}\"";
            return (matching + withPart).Length == 0 ? "all nests" : "nests" + matching + withPart;
        }
    }

    /// <inheritdoc />
    public override string Summary =>
        PageSummary("nests", Search.Length + Part.Length == 0 && !HideSuperseded
            ? "No nests on the server."
            : "No nests match the filter.");

    /// <summary>Applies new search and part text together and returns to the first page.</summary>
    public Task<bool> SetSearchAsync(string? search, string? part)
    {
        Part = (part ?? "").Trim();
        return SetSearchAsync(search);
    }

    /// <summary>Shows or hides superseded nests and returns to the first page.</summary>
    public Task<bool> SetHideSupersededAsync(bool hide)
    {
        HideSuperseded = hide;
        return FirstPageAsync();
    }

    /// <summary>
    /// Makes page requests (offset, limit) for the current filters and sort. Later changes to
    /// the session do not affect them, so a caller can read every match while browsing goes on.
    /// </summary>
    public Func<int, int, NestQuery> CapturePages()
    {
        var (search, part, hideSuperseded) = (Search, Part, HideSuperseded);
        var (sort, descending) = (Sort, Descending);
        return (offset, limit) => new NestQuery
        {
            Search = search,
            Part = part,
            HideSuperseded = hideSuperseded,
            Sort = sort,
            Descending = descending,
            Offset = offset,
            Limit = limit,
        };
    }

    protected override Task<NestPage> QueryAsync(CancellationToken cancellationToken) =>
        _repository.QueryAsync(CapturePages()(Offset, PageSize), cancellationToken);
}
