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

    protected override Task<NestPage> QueryAsync(CancellationToken cancellationToken) =>
        _repository.QueryAsync(
            new NestQuery
            {
                Search = Search,
                HideSuperseded = HideSuperseded,
                Sort = Sort,
                Descending = Descending,
                Offset = Offset,
                Limit = PageSize,
            },
            cancellationToken);
}
