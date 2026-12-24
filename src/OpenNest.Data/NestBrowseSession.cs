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

    /// <inheritdoc />
    public override string Summary =>
        PageSummary("nests", Search.Length == 0 && !HideSuperseded ? "No nests on the server." : "No nests match the filter.");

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
        var (search, hideSuperseded, sort, descending) = (Search, HideSuperseded, Sort, Descending);
        return (offset, limit) => new NestQuery
        {
            Search = search,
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
