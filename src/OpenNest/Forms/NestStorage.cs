using System;
using System.Collections.Generic;
using OpenNest.Data;
using OpenNest.Desktop.Packaging;

namespace OpenNest.Forms
{
    /// <summary>
    /// App-scoped nest storage-mode selection (File vs Database) and the shared
    /// <see cref="RemoteNestRepository"/> for the configured server. Settings persist
    /// to %APPDATA%\OpenNest\storage.json via <see cref="NestStorageSettings"/>.
    /// </summary>
    public static class NestStorage
    {
        private static NestStorageSettings settings =
            NestStorageSettings.Load(NestStorageSettings.DefaultPath);

        private static RemoteNestRepository cachedRepository;
        private static string cachedServerUrl;
        private static RemoteDrawingLibrary cachedLibrary;
        private static string cachedLibraryUrl;
        private static RemoteDrawingSetStore cachedSets;
        private static string cachedSetsUrl;

        /// <summary>Tooltip for drawing library and set commands while File mode is active.</summary>
        public const string DatabaseModeOnly = "Database mode only";

        /// <summary>Current settings, loaded once at process start.</summary>
        public static NestStorageSettings Settings => settings;

        /// <summary>What the generic part names of past packages stand for, on the server or this PC by storage mode.</summary>
        public static ExportedPackageLog ExportedPackages { get; } = new(
            () => Settings, new ExportedPackageFiles(ExportedPackageFiles.DefaultDirectory), Environment.UserName);

        /// <summary>
        /// Persists new settings and invalidates the cached repository so the next
        /// <see cref="CreateRepository"/> call picks up a changed server URL.
        /// The server joins the saved list under <paramref name="serverName"/>; null keeps
        /// the name it already has. If persistence fails the current mode remains unchanged.
        /// </summary>
        public static void Save(NestStorageMode mode, string serverUrl, string serverName = null)
        {
            var next = new NestStorageSettings
            {
                Mode = mode,
                ServerUrl = serverUrl,
                Servers = new List<SavedNestServer>(settings.Servers),
            };
            next.RememberServer(serverUrl, serverName);
            next.Save(NestStorageSettings.DefaultPath);
            settings = next;
        }

        /// <summary>
        /// Replaces the saved-server list and the server in use, keeping the storage mode.
        /// If persistence fails the current settings remain unchanged.
        /// </summary>
        public static void SaveServers(IReadOnlyList<SavedNestServer> servers, string activeUrl)
        {
            var next = new NestStorageSettings
            {
                Mode = settings.Mode,
                ServerUrl = activeUrl,
                Servers = new List<SavedNestServer>(servers),
            };
            next.Save(NestStorageSettings.DefaultPath);
            settings = NestStorageSettings.Load(NestStorageSettings.DefaultPath);
        }

        /// <summary>
        /// Removes a server from the saved list without changing the mode or the server in
        /// use. If persistence fails the list remains unchanged.
        /// </summary>
        public static void ForgetServer(string serverUrl)
        {
            var next = new NestStorageSettings
            {
                Mode = settings.Mode,
                ServerUrl = settings.ServerUrl,
                Servers = new List<SavedNestServer>(settings.Servers),
            };
            if (!next.ForgetServer(serverUrl))
                return;
            next.Save(NestStorageSettings.DefaultPath);
            settings = next;
        }

        /// <summary>
        /// The shared repository for the current server URL, recreated only when the
        /// URL changes. Throws <see cref="ArgumentException"/> if the configured URL
        /// is not a valid absolute http/https address.
        /// </summary>
        public static INestRepository CreateRepository() =>
            GetOrCreate(ref cachedRepository, ref cachedServerUrl, url => new RemoteNestRepository(url));

        /// <summary>
        /// The shared drawing library client for the current server URL, recreated only when
        /// the URL changes. Throws <see cref="ArgumentException"/> for an invalid URL.
        /// </summary>
        public static IDrawingLibraryStore CreateDrawingLibrary() =>
            GetOrCreate(ref cachedLibrary, ref cachedLibraryUrl, url => new RemoteDrawingLibrary(url));

        /// <summary>
        /// The shared drawing set client for the current server URL, recreated only when the
        /// URL changes. Throws <see cref="ArgumentException"/> for an invalid URL.
        /// </summary>
        public static IDrawingSetStore CreateDrawingSetStore() =>
            GetOrCreate(ref cachedSets, ref cachedSetsUrl, url => new RemoteDrawingSetStore(url));

        private static T GetOrCreate<T>(ref T cached, ref string cachedUrl, Func<string, T> create)
            where T : NestServerClient
        {
            if (cached == null || cachedUrl != settings.ServerUrl)
            {
                cached?.Dispose();
                cached = create(settings.ServerUrl);
                cachedUrl = settings.ServerUrl;
            }

            return cached;
        }
    }
}
