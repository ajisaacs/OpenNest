using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using OpenNest.CNC.Reading;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>A document this PC could upload to a nest server that does not hold it yet.</summary>
public sealed record SharedSettingUpload(string Kind, string Key, string Json, string Label);

/// <summary>
/// The settings every workstation shares through the nest server in Database mode: machines,
/// post settings, clamp settings, nest defaults and shop rates (see docs/shared-settings.md). Each kind
/// is read from the server once it holds a copy and from this PC's own files until then.
/// The server's copy is re-read when it is older than a few minutes, and always before
/// posting or editing machines; while the server is unreachable the last copy read is used
/// and nothing shared can be changed. Front ends show the texts it returns. Disposing it
/// releases the store's HTTP client.
/// </summary>
public sealed class SharedSettingsSource : IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan OfflineRetry = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly object sync = new();
    private readonly Func<NestStorageSettings> storageSettings;
    private readonly Func<string, SharedSettingsStore> createStore;
    private readonly Func<DateTime> now;
    private SharedSettingsStore store;
    private string storeUrl;
    private bool offlineWarned;

    /// <param name="storageSettings">The current storage mode and server, read on every use.</param>
    /// <param name="createStore">Makes the store for a server URL; defaults to <see cref="CreateStore"/>.</param>
    /// <param name="now">The clock deciding when the copy is stale; defaults to <see cref="DateTime.Now"/>.</param>
    public SharedSettingsSource(
        Func<NestStorageSettings> storageSettings,
        Func<string, SharedSettingsStore> createStore = null,
        Func<DateTime> now = null)
    {
        this.storageSettings = storageSettings ?? throw new ArgumentNullException(nameof(storageSettings));
        this.createStore = createStore ?? CreateStore;
        this.now = now ?? (() => DateTime.Now);
    }

    /// <summary>
    /// A source reading the storage mode once from %APPDATA%\OpenNest\storage.json, for a front
    /// end that does not change it while running.
    /// </summary>
    public static SharedSettingsSource FromStorageFile(string path = null)
    {
        var settings = NestStorageSettings.Load(path ?? NestStorageSettings.DefaultPath);
        return new SharedSettingsSource(() => settings);
    }

    /// <summary>
    /// The store for <paramref name="serverUrl"/>: requests give up after five seconds and the
    /// last copy read is kept under %APPDATA%\OpenNest\SharedSettings. Throws
    /// <see cref="ArgumentException"/> for an invalid URL.
    /// </summary>
    public static SharedSettingsStore CreateStore(string serverUrl) =>
        new(new RemoteSharedSettings(serverUrl, Timeout), CachePath(serverUrl), Environment.UserName);

    /// <summary>Where this PC keeps its last copy of a server's shared settings.</summary>
    public static string CachePath(string serverUrl)
    {
        var key = (serverUrl ?? "").Trim().TrimEnd('/').ToLowerInvariant();
        var name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..16];
        return AppDataDirectory.Combine("SharedSettings", name + ".json");
    }

    /// <summary>
    /// The shared settings for the configured server, re-read from it when
    /// <paramref name="refresh"/> is set or the copy is stale; null in File mode or when the
    /// server predates shared settings.
    /// </summary>
    public SharedSettingsStore Current(bool refresh = false)
    {
        var settings = storageSettings();
        if (settings == null || !settings.IsDatabaseMode)
            return null;

        lock (sync)
        {
            if (!EnsureStore(settings))
                return null;

            var age = now() - (store.RefreshedAt ?? DateTime.MinValue);
            if (refresh || age > (store.IsOffline ? OfflineRetry : MaxAge))
                store.Refresh();
            return store.IsUnsupported ? null : store;
        }
    }

    /// <summary>
    /// The shared settings as last read, never contacting the server: the copy read this session,
    /// else this PC's cached copy (see <see cref="SharedSettingsStore.LoadCachedCopy"/>), however
    /// old. For reads on the UI thread that must not wait on the server, such as a dialog's
    /// hints; null in File mode, when the server predates shared settings, or when no copy was
    /// ever read (this PC's own settings are used then). Writes nothing.
    /// </summary>
    public SharedSettingsStore Cached()
    {
        var settings = storageSettings();
        if (settings == null || !settings.IsDatabaseMode)
            return null;

        lock (sync)
        {
            if (!EnsureStore(settings))
                return null;
            store.LoadCachedCopy();
            return store.IsUnsupported ? null : store;
        }
    }

    // The store for the configured server, made (replacing one for another server) when needed.
    // False for an invalid URL. Callers hold the lock.
    private bool EnsureStore(NestStorageSettings settings)
    {
        if (store != null && storeUrl == settings.ServerUrl)
            return true;
        store?.Dispose();
        store = null;
        try
        {
            store = createStore(settings.ServerUrl);
        }
        catch (ArgumentException)
        {
            return false;
        }
        storeUrl = settings.ServerUrl;
        return true;
    }

    /// <summary>Releases the store, and with it its HTTP client.</summary>
    public void Dispose()
    {
        lock (sync)
        {
            store?.Dispose();
            store = null;
            storeUrl = null;
        }
    }

    /// <summary>The shared document of <paramref name="kind"/> under <paramref name="key"/>, or null when this PC's own is used.</summary>
    public SharedSettingRecord Find(string kind, string key, bool refresh = false) =>
        Current(refresh)?.Get(kind, key);

    /// <summary>The store when the server holds documents of <paramref name="kind"/>, so they replace this PC's own.</summary>
    public SharedSettingsStore Holding(string kind, bool refresh = false) =>
        Current(refresh) is { } current && current.List(kind).Count > 0 ? current : null;

    /// <summary>Whether the last read of the server failed, so the last copy read is in use.</summary>
    public bool IsOffline => store?.IsOffline == true;

    /// <summary>
    /// What to tell the user, once per session, when the server could not be reached and the
    /// last copy read is in use; null when there is nothing (more) to say.
    /// </summary>
    public string TakeOfflineWarning()
    {
        if (offlineWarned || OfflineWarning is not { } warning)
            return null;
        offlineWarned = true;
        return warning;
    }

    /// <summary>
    /// The text of <see cref="TakeOfflineWarning"/> whenever the last read of the server failed,
    /// for a front end that says so with each answer; null otherwise.
    /// </summary>
    public string OfflineWarning
    {
        get
        {
            var current = store;
            if (current is not { IsOffline: true })
                return null;
            var copy = current.ReadAt is { } readAt
                ? $"the copy read {readAt:g}"
                : "this PC's own settings (no copy of the shared ones has been read yet)";
            return $"The nest server could not be reached, so machines, post settings, clamps, nest defaults and shop rates come from {copy}. "
                + "They cannot be changed until the server is back.\n\n" + current.LastError?.Message;
        }
    }

    /// <summary>A text of this source on one line, for a front end that prints lines.</summary>
    public static string OneLine(string text) =>
        string.Join(" ", text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Where Tools > Machine Configuration reads and saves, for its title.</summary>
    public string MachineSource(IDataProvider provider)
    {
        if (provider is not SharedMachineProvider)
            return Current() == null ? "" : "this PC only: not shared on the server yet";
        return store?.IsOffline == true ? "shared, read-only: the server cannot be reached" : "shared on the nest server";
    }

    /// <summary>
    /// Where Tools > Nest Defaults saves (the server once it holds them) and whether it can save there now.
    /// </summary>
    public (string Text, bool ReadOnly) NestDefaultsSource()
    {
        if (Find(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey) == null)
            return (Current() == null ? "Saved on this PC." : "Saved on this PC only: not shared on the server yet.", false);
        return store?.IsOffline == true
            ? ("Shared, read-only: the server cannot be reached.", true)
            : ("Shared with every workstation on the nest server.", false);
    }

    /// <summary>
    /// Where the shop rates are saved (the server once it holds them) and whether they can be
    /// saved there now, for a rates dialog.
    /// </summary>
    public (string Text, bool ReadOnly) ShopRatesSource()
    {
        if (Find(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey) == null)
            return (Current() == null ? "Saved on this PC." : "Saved on this PC only: not shared on the server yet.", false);
        return store?.IsOffline == true
            ? ("Shared, read-only: the server cannot be reached.", true)
            : ("Shared with every workstation on the nest server.", false);
    }

    /// <summary>The key of a post's shared settings.</summary>
    public static string PostKey(IPostProcessor postProcessor) => postProcessor.GetType().FullName;

    /// <summary>
    /// Gives a post that shares its settings the server's, re-read for this post, when the
    /// server holds them. Returns why they are unusable (nothing may be posted), or null.
    /// </summary>
    public string LoadPostSettings(IJsonConfigPostProcessor post) =>
        LoadPostSettings(Current(refresh: true), post, "nothing was posted");

    /// <summary>
    /// Gives <paramref name="post"/> the server's settings as last read (<see cref="Cached"/>),
    /// when they are not the ones it has; settings that cannot be read leave it as it is.
    /// </summary>
    public void LoadCachedPostSettings(IJsonConfigPostProcessor post)
    {
        var json = Cached()?.Get(SharedSettingKinds.Post, PostKey(post))?.Json;
        if (json == null || (cachedPostSettings.TryGetValue(post, out var loaded) && loaded == json))
            return;
        cachedPostSettings.AddOrUpdate(post, json);
        LoadPostSettings(Cached(), post, "");
    }

    // The settings each post was last given from the cached copy, so a status bar refresh does
    // not load the same ones again.
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<IJsonConfigPostProcessor, string> cachedPostSettings = new();

    /// <summary>
    /// Gives those of <paramref name="posts"/> that read programs back the server's settings,
    /// re-read once, when the server holds them, so a program is recognized and read with the
    /// settings it is posted with. Returns, by post, why its settings are unusable (it may read
    /// nothing); empty when there is no problem.
    /// </summary>
    public IReadOnlyDictionary<IPostProcessor, string> LoadReaderSettings(IEnumerable<IPostProcessor> posts)
    {
        var problems = new Dictionary<IPostProcessor, string>();
        var readers = posts.Where(post => post is IPostedProgramReader).OfType<IJsonConfigPostProcessor>().ToList();
        if (readers.Count == 0)
            return problems;

        var current = Current(refresh: true);
        foreach (var reader in readers)
        {
            if (LoadPostSettings(current, reader, "the program was not read") is { } problem)
                problems[reader] = problem;
        }
        return problems;
    }

    // Null when the post took the settings, or keeps its own because current holds none for it.
    private static string LoadPostSettings(SharedSettingsStore current, IJsonConfigPostProcessor post, string consequence)
    {
        var record = current?.Get(SharedSettingKinds.Post, PostKey(post));
        if (record == null)
            return null;
        try
        {
            post.LoadConfig(record.Json);
            return null;
        }
        catch (System.Text.Json.JsonException ex)
        {
            return $"The shared {post.Name} settings on the nest server could not be read, so {consequence}.\n\n{ex.Message}";
        }
    }

    /// <summary>
    /// Saves a post's settings where they are read: the server once it holds them, otherwise
    /// the post's own file. JSON equal to <paramref name="unchanged"/> (the settings before the
    /// dialog opened) is not saved, so posting without editing never writes a shared revision.
    /// Throws <see cref="IOException"/> when the server cannot take them.
    /// </summary>
    public void SavePostSettings(IConfigurablePostProcessor postProcessor, string unchanged)
    {
        if (postProcessor is not IJsonConfigPostProcessor post)
        {
            postProcessor.SaveConfig();
            return;
        }
        var json = post.SerializeConfig();
        if (json == unchanged)
            return;
        if (Current() is { } current && current.Get(SharedSettingKinds.Post, PostKey(post)) != null)
            current.Save(SharedSettingKinds.Post, PostKey(post), json);
        else
            post.SaveConfig();
    }

    /// <summary>
    /// This PC's machines (with their clamps; only while the server holds none), post settings,
    /// nest defaults (when <paramref name="localDefaultsJson"/> gives them) and shop rates (when
    /// <paramref name="localShopRatesJson"/> gives them) that <paramref name="current"/> does not
    /// hold yet. Documents the server holds are never listed.
    /// </summary>
    public static IReadOnlyList<SharedSettingUpload> PendingUploads(
        SharedSettingsStore current,
        Func<IEnumerable<MachineConfig>> localMachines,
        IEnumerable<IPostProcessor> postProcessors,
        Func<string> localDefaultsJson,
        Func<string> localShopRatesJson = null)
    {
        var uploads = new List<SharedSettingUpload>();
        if (current.List(SharedSettingKinds.Machine).Count == 0)
        {
            foreach (var machine in localMachines())
                uploads.Add(new(SharedSettingKinds.Machine, machine.Id.ToString("D"), SharedMachineProvider.Serialize(machine),
                    $"Machine: {machine.Name}"));
        }
        foreach (var post in (postProcessors ?? []).OfType<IJsonConfigPostProcessor>())
        {
            if (current.Get(SharedSettingKinds.Post, PostKey(post)) == null)
                uploads.Add(new(SharedSettingKinds.Post, PostKey(post), post.SerializeConfig(), $"Post settings: {post.Name}"));
        }
        if (current.Get(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey) == null
            && localDefaultsJson() is { } defaults)
            uploads.Add(new(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey, defaults, "Nest defaults"));
        if (localShopRatesJson != null
            && current.Get(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey) == null
            && localShopRatesJson() is { } rates)
            uploads.Add(new(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey, rates, "Shop rates"));
        return uploads;
    }

    /// <summary>The question offering <paramref name="uploads"/> to the server.</summary>
    public static string DescribeUploads(IEnumerable<SharedSettingUpload> uploads) =>
        "The nest server does not have these settings yet:\n\n"
        + string.Join("\n", uploads.Select(u => "• " + u.Label))
        + "\n\nUpload this PC's copies so every workstation nests and posts with them? "
        + "Until then, each PC keeps using its own.";

    /// <summary>
    /// Saves each upload to <paramref name="current"/>; returns what to tell the user about the
    /// ones that failed, or null when all were uploaded.
    /// </summary>
    public static string Upload(SharedSettingsStore current, IEnumerable<SharedSettingUpload> uploads)
    {
        var failures = new List<string>();
        foreach (var upload in uploads)
        {
            try
            {
                current.Save(upload.Kind, upload.Key, upload.Json);
            }
            catch (IOException ex)
            {
                failures.Add($"{upload.Label}: {ex.Message}");
            }
        }
        return failures.Count > 0 ? "Some settings were not uploaded:\n\n" + string.Join("\n", failures) : null;
    }
}
