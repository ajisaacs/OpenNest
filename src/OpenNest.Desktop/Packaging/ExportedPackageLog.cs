using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Data;

namespace OpenNest.Desktop.Packaging;

/// <summary>Past packages matching a search, newest first.</summary>
/// <param name="Total">How many match; more than <paramref name="Packages"/> holds when a search finds too many.</param>
/// <param name="Problem">Why the nest server's packages are missing from them, or null.</param>
/// <param name="Waiting">How many of all packages wait on this PC for the nest server to take them.</param>
public sealed record ExportedPackageSearch(IReadOnlyList<ExportedPackage> Packages, int Total, string Problem, int Waiting);

/// <summary>
/// Keeps what the parts of packages with generic names were really called: on the nest server in
/// Database mode, on this PC in File mode. A server that cannot take one leaves it on this PC,
/// to be sent the next time the log is used. Never throws for a server or file failure: the
/// package is already written, so the caller only passes the returned text on.
/// </summary>
public sealed class ExportedPackageLog
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly Func<NestStorageSettings> storage;
    private readonly ExportedPackageFiles files;
    private readonly string userName;
    private readonly Func<string, RemoteExportedPackages> connect;

    /// <param name="storage">The current storage mode and server, read on every use.</param>
    /// <param name="connect">Makes the client for a server URL; tests pass their own.</param>
    public ExportedPackageLog(Func<NestStorageSettings> storage, ExportedPackageFiles files, string userName,
        Func<string, RemoteExportedPackages> connect = null)
    {
        this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
        this.files = files ?? throw new ArgumentNullException(nameof(files));
        this.userName = userName ?? "";
        this.connect = connect ?? (url => new RemoteExportedPackages(url, Timeout));
    }

    /// <summary>
    /// Records <paramref name="package"/> and returns what the user must know, or null when it is
    /// where it belongs. It is on this PC before the server is asked, so closing the app loses nothing.
    /// </summary>
    public async Task<string> RecordAsync(ExportedPackage package)
    {
        ArgumentNullException.ThrowIfNull(package);
        package.ExportedBy = userName;
        var server = Server();
        string fileProblem = null;
        try
        {
            files.Save(package, server);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            fileProblem = ex.Message;
        }

        var problem = fileProblem;
        if (server != null)
        {
            try
            {
                using (var client = connect(server))
                    await client.SaveAsync(package);
                files.Remove(package.Id);
                await SendPendingAsync(CancellationToken.None);
                return null;
            }
            catch (Exception ex) when (IsServerFailure(ex))
            {
                if (fileProblem == null)
                    return "The original part names are kept on this PC and will be sent to the nest server later, "
                        + $"because it could not take them now: {ex.Message}";
                problem = ex.Message;
            }
        }
        return problem == null
            ? null
            : $"The original part names could not be saved in OpenNest, so keep the Original Names file: {problem}";
    }

    /// <summary>The newest packages matching <paramref name="search"/>, from the server and this PC.</summary>
    public async Task<ExportedPackageSearch> SearchAsync(string search, CancellationToken cancellationToken = default)
    {
        // Not at each search typed: a server that never answers a send would hold up every one.
        if (string.IsNullOrWhiteSpace(search))
            await SendPendingAsync(cancellationToken);
        var page = new ExportedPackagePage();
        var problem = await AskServerAsync(
            async client => page = await client.SearchAsync(search, cancellationToken: cancellationToken), cancellationToken);
        var stored = page.Items.Select(p => p.Id).ToHashSet();
        var kept = files.List();
        var here = kept.Select(entry => entry.Package).Where(p => !stored.Contains(p.Id) && p.Matches(search)).ToList();
        var server = Server();
        return new ExportedPackageSearch(
            page.Items.Concat(here).OrderByDescending(p => p.ExportedAt).Take(ExportedPackageRules.MaxLimit).ToList(),
            page.Total + here.Count, problem, server == null ? 0 : kept.Count(entry => WaitsFor(entry, server)));
    }

    /// <summary>The package names used so far, with their latest use; only this PC's when the server cannot say.</summary>
    public async Task<IReadOnlyList<ExportedPackageName>> NamesAsync(CancellationToken cancellationToken = default)
    {
        await SendPendingAsync(cancellationToken);
        IReadOnlyList<ExportedPackageName> names = Array.Empty<ExportedPackageName>();
        await AskServerAsync(async client => names = await client.NamesAsync(cancellationToken), cancellationToken);
        return names.Concat(files.List().Select(entry => new ExportedPackageName
        {
            Name = entry.Package.Name,
            ExportedAt = entry.Package.ExportedAt,
        })).ToList();
    }

    /// <summary>A warning when <paramref name="name"/> was given to an earlier package, or null.</summary>
    public static string UsedNameWarning(IEnumerable<ExportedPackageName> used, string name)
    {
        var latest = used.Where(u => string.Equals(u.Name, (name ?? "").Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(u => u.ExportedAt).FirstOrDefault();
        return latest == null
            ? null
            : $"{latest.Name} was already used for a package on {latest.ExportedAt.ToLocalTime():d}, so one part name could "
                + "mean two different parts. Use another name unless this package replaces that one.";
    }

    private string Server()
    {
        var settings = storage();
        return settings is { IsDatabaseMode: true } ? settings.ServerUrl : null;
    }

    // Returns why the server could not answer, or null.
    private async Task<string> AskServerAsync(Func<RemoteExportedPackages, Task> ask, CancellationToken cancellationToken)
    {
        if (Server() is not { } server)
            return null;
        try
        {
            using var client = connect(server);
            await ask(client);
            return null;
        }
        catch (Exception ex) when (IsServerFailure(ex) && !cancellationToken.IsCancellationRequested)
        {
            return ex.Message;
        }
    }

    // Sends what waits here for the current server. What fails just stays, whatever was asked for besides.
    private async Task SendPendingAsync(CancellationToken cancellationToken)
    {
        if (Server() is not { } server)
            return;
        foreach (var entry in files.List().Where(entry => WaitsFor(entry, server)))
        {
            try
            {
                using var client = connect(server);
                await client.SaveAsync(entry.Package, cancellationToken);
                files.Remove(entry.Package.Id);
            }
            catch (Exception ex) when (IsServerFailure(ex) && !cancellationToken.IsCancellationRequested)
            {
                // One the server refuses must not hold up the rest; a server that cannot be reached
                // or is too old ends the attempt, or each would wait for its own timeout.
                if (ex is not IOException or ServerTooOldException)
                    return;
            }
        }
    }

    // Only the server it was exported under: another server's packages are not this one's.
    private static bool WaitsFor(ExportedPackageFiles.Entry entry, string server) =>
        string.Equals(entry.PendingServer, server, StringComparison.OrdinalIgnoreCase);

    // Includes a configured address that is not a URL, and an answer that is not JSON.
    private static bool IsServerFailure(Exception ex) =>
        ex is HttpRequestException or OperationCanceledException or IOException or ArgumentException
            or System.Text.Json.JsonException;
}
