using System.Globalization;
using System.Net;
using System.Net.Http.Json;

namespace OpenNest.Data;

/// <summary>
/// The exported packages every workstation shares (<c>/api/exported-packages</c>). A server
/// without them raises <see cref="ServerTooOldException"/>; other refusals surface as
/// <see cref="IOException"/>.
/// </summary>
public sealed class RemoteExportedPackages : NestServerClient
{
    private const string Route = "api/exported-packages";

    /// <summary>A client that gives up after <paramref name="timeout"/>, so an export never waits long on a server that is down.</summary>
    public RemoteExportedPackages(string baseUrl, TimeSpan timeout)
        : base(new HttpClient { Timeout = timeout }, baseUrl, ownsClient: true)
    {
    }

    /// <summary>For tests and hosts that pool HttpClient instances.</summary>
    public RemoteExportedPackages(HttpClient httpClient, string baseUrl)
        : base(httpClient, baseUrl, ownsClient: false)
    {
    }

    private static ServerTooOldException TooOld() => new("past packages");

    /// <summary>
    /// Stores a package. Sending one again is harmless: the server keeps the first. The server
    /// must answer with its id, since the caller then drops its own copy: a proxy's redirect or
    /// sign-in page is a success too.
    /// </summary>
    public async Task SaveAsync(ExportedPackage package, CancellationToken cancellationToken = default)
    {
        if (ExportedPackageRules.GetError(package) is { } error)
            throw new IOException(error);
        using var response = await _httpClient.PostAsync(Url(Route),
            JsonContent.Create(package, options: NestServerHttp.JsonOptions), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw TooOld();
        await NestServerHttp.EnsureSuccessAsync(response, "save the package's part names", cancellationToken);
        var answer = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!Guid.TryParse(answer.Trim().Trim('"'), out var stored) || stored != package.Id)
            throw new IOException("The nest server did not confirm the package's part names.");
    }

    /// <summary>The newest packages matching <paramref name="search"/> (see <see cref="ExportedPackage.Matches"/>); blank lists all.</summary>
    public async Task<ExportedPackagePage> SearchAsync(string? search, int limit = ExportedPackageRules.MaxLimit,
        CancellationToken cancellationToken = default)
    {
        ThrowIfInvalidQuery(ExportedPackageRules.GetSearchError(search, limit));
        using var response = await _httpClient.GetAsync(Url(
            $"{Route}?limit={limit.ToString(CultureInfo.InvariantCulture)}&search={Uri.EscapeDataString(ExportedPackageRules.NormalizeSearch(search))}"),
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw TooOld();
        await NestServerHttp.EnsureSuccessAsync(response, "read past packages", cancellationToken);
        var page = await response.Content.ReadFromJsonAsync<ExportedPackagePage>(NestServerHttp.JsonOptions, cancellationToken);
        if (page?.Items is null || page.Items.Any(package => ExportedPackageRules.GetError(package) is not null))
            throw new IOException("Nest server returned invalid past packages.");
        return page;
    }

    /// <summary>Every package name used, each with its latest use.</summary>
    public async Task<IReadOnlyList<ExportedPackageName>> NamesAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync(Url(Route + "/names"), cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            throw TooOld();
        await NestServerHttp.EnsureSuccessAsync(response, "read past package names", cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<ExportedPackageName>>(NestServerHttp.JsonOptions, cancellationToken)
            ?? throw new IOException("Nest server returned no past package names.");
    }
}
