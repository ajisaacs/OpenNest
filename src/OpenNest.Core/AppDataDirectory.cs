using System;
using System.IO;

namespace OpenNest
{
    /// <summary>
    /// The folder holding this PC's OpenNest settings: %APPDATA%\OpenNest, or the folder named by
    /// the <c>OPENNEST_APPDATA</c> environment variable. Windows resolves the roaming AppData folder
    /// from the user's profile, not from the APPDATA variable, so the variable is the only way to
    /// give one process (help screenshot captures, for example) its own settings.
    /// </summary>
    public static class AppDataDirectory
    {
        public const string Variable = "OPENNEST_APPDATA";

        public static string Path
        {
            get
            {
                var overridePath = Environment.GetEnvironmentVariable(Variable);
                return string.IsNullOrWhiteSpace(overridePath)
                    ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OpenNest")
                    : System.IO.Path.GetFullPath(overridePath);
            }
        }

        /// <summary>A file or folder under <see cref="Path"/>.</summary>
        public static string Combine(params string[] parts)
        {
            var all = new string[parts.Length + 1];
            all[0] = Path;
            parts.CopyTo(all, 1);
            return System.IO.Path.Combine(all);
        }
    }
}
