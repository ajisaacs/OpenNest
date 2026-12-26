using System.Net.Http;
using System.Text.Json;

namespace OpenNest.Data;

/// <summary>
/// The customers and job numbers Edit Nest lists in its drop-downs: those entered on this PC
/// and, in Database mode, those of the nests last saved on the server. Values that differ only
/// in case or spacing are listed once, and each job number belongs to the customer it was used
/// with. The lists are suggestions; any typed value may be used.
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

    // Last used first.
    private readonly List<Job> _jobs;

    private PreviousJobs(IEnumerable<string?> customers, IEnumerable<Job> jobs)
    {
        Customers = Distinct(customers).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToList();
        _jobs = Distinct(jobs).ToList();
    }

    /// <summary>Customers, sorted.</summary>
    public IReadOnlyList<string> Customers { get; }

    /// <summary>
    /// The single job numbers used with <paramref name="customer"/>, last used first; every
    /// customer's when it is blank.
    /// </summary>
    public IReadOnlyList<string> JobNumbersFor(string? customer)
    {
        var key = SharedListNames.Key(customer);
        return Distinct(_jobs.Where(job => key.Length == 0 || SharedListNames.Key(job.Customer) == key).Select(job => job.Number))
            .ToList();
    }

    /// <summary>The values entered on this PC, from the two settings' text (<see cref="RememberCustomer"/>).</summary>
    public static PreviousJobs FromSettings(string? customers, string? jobNumbers) =>
        new(Lines(customers), Lines(jobNumbers).Select(ReadJob));

    /// <summary>The customers setting's text once <paramref name="customer"/> has been used.</summary>
    public static string RememberCustomer(string? stored, string? customer) =>
        Join(Distinct(Lines(stored).Prepend(customer)));

    /// <summary>
    /// The job numbers setting's text once the comma-separated <paramref name="jobNumbers"/> have
    /// been used with <paramref name="customer"/>.
    /// </summary>
    public static string RememberJobNumbers(string? stored, string? customer, string? jobNumbers) =>
        Join(Distinct(JobsOf(customer, jobNumbers).Concat(Lines(stored).Select(ReadJob))).Select(WriteJob));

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
                nests.SelectMany(nest => JobsOf(nest.Customer, nest.JobNumber)).Concat(_jobs));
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

    private static string Join(IEnumerable<string> lines) => string.Join('\n', lines.Take(MaxRemembered));

    private static string[] Lines(string? stored) => (stored ?? "").Split('\n');

    private static IEnumerable<Job> JobsOf(string? customer, string? jobNumbers) =>
        (jobNumbers ?? "").Split(',').Select(number => new Job(customer, number));

    // A stored job is its number, a tab and its customer. The first build to keep them stored
    // the number alone, which reads as a job with no customer.
    private static Job ReadJob(string line) =>
        line.Split('\t', 2) is [var number, var customer] ? new Job(customer, number) : new Job("", line);

    private static string WriteJob(Job job) => $"{job.Number}\t{job.Customer}";

    private static IEnumerable<Job> Distinct(IEnumerable<Job> jobs) =>
        jobs
            .Where(job => !string.IsNullOrWhiteSpace(job.Number))
            .Select(job => new Job(MaterialListRules.Spelling(job.Customer), MaterialListRules.Spelling(job.Number)))
            .DistinctBy(job => (SharedListNames.Key(job.Customer), SharedListNames.Key(job.Number)));

    private static IEnumerable<string> Distinct(IEnumerable<string?> values) =>
        values
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => MaterialListRules.Spelling(value))
            .DistinctBy(SharedListNames.Key);

    private readonly record struct Job(string? Customer, string? Number);
}
