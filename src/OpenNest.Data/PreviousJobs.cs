using System.Net.Http;
using System.Text.Json;

namespace OpenNest.Data;

/// <summary>
/// The customers and job numbers Edit Nest lists in its drop-downs: those entered on this PC
/// and, in Database mode, those of the nests last saved on the server. Values that differ only
/// in case or spacing are listed once. The lists are suggestions; any typed value may be used.
/// </summary>
public sealed class PreviousJobs
{
    /// <summary>The user settings the values entered on this PC are kept under, by both desktop apps.</summary>
    public const string CustomersSettingName = "PreviousCustomers";

    public const string JobNumbersSettingName = "PreviousJobNumbers";

    /// <summary>Most values of each kind remembered on this PC.</summary>
    public const int MaxRemembered = 100;

    /// <summary>Most server nests read, newest saved first.</summary>
    public const int MaxNests = 4 * NestQuery.MaxLimit;

    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(10);

    private PreviousJobs(IEnumerable<string?> customers, IEnumerable<string?> jobNumbers)
    {
        Customers = Distinct(customers).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        JobNumbers = Distinct(jobNumbers.SelectMany(SplitJobNumbers)).ToList();
    }

    /// <summary>Customers, sorted.</summary>
    public IReadOnlyList<string> Customers { get; }

    /// <summary>Single job numbers, last used first.</summary>
    public IReadOnlyList<string> JobNumbers { get; }

    /// <summary>The values entered on this PC, from the two settings' text (<see cref="RememberCustomer"/>).</summary>
    public static PreviousJobs FromSettings(string? customers, string? jobNumbers) =>
        new(Lines(customers), Lines(jobNumbers));

    /// <summary>The customers setting's text once <paramref name="customer"/> has been used.</summary>
    public static string RememberCustomer(string? stored, string? customer) => Remember(stored, new[] { customer });

    /// <summary>The job numbers setting's text once the comma-separated <paramref name="jobNumbers"/> have been used.</summary>
    public static string RememberJobNumbers(string? stored, string? jobNumbers) =>
        Remember(stored, SplitJobNumbers(jobNumbers));

    /// <summary>
    /// These values together with those of the nests last saved in <paramref name="openRepository"/>'s
    /// repository; null from it is File mode. Best effort: a server that cannot be read adds nothing.
    /// </summary>
    public async Task<PreviousJobs> WithSavedNestsAsync(Func<INestRepository?> openRepository,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(openRepository);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(RequestTimeout);
        try
        {
            if (openRepository() is not { } repository)
                return this;
            var nests = await ReadNewestAsync(repository, timeout.Token);
            // The server's come first: they are in the order the whole shop last used them.
            return new PreviousJobs(nests.Select(nest => nest.Customer).Concat(Customers),
                nests.Select(nest => nest.JobNumber).Concat(JobNumbers));
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException
            or JsonException or ArgumentException or FormatException or InvalidOperationException or NotSupportedException)
        {
            return this;
        }
    }

    private static async Task<List<NestRecord>> ReadNewestAsync(INestRepository repository, CancellationToken cancellationToken)
    {
        var nests = new List<NestRecord>();
        while (nests.Count < MaxNests)
        {
            var page = await repository.QueryAsync(
                new NestQuery { Offset = nests.Count, Limit = NestQuery.MaxLimit }, cancellationToken);
            nests.AddRange(page.Items);
            if (page.Items.Count == 0 || nests.Count >= page.Total)
                break;
        }
        return nests;
    }

    private static string Remember(string? stored, IEnumerable<string?> used) =>
        string.Join('\n', Distinct(used.Concat(Lines(stored))).Take(MaxRemembered));

    private static string[] Lines(string? stored) => (stored ?? "").Split('\n');

    private static string[] SplitJobNumbers(string? text) => (text ?? "").Split(',');

    private static IEnumerable<string> Distinct(IEnumerable<string?> values) =>
        values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => MaterialListRules.Spelling(value))
            .DistinctBy(SharedListNames.Key);
}
