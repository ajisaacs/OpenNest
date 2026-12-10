using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace OpenNest.WinForms.Tests;

/// <summary>
/// Builds the shared <see cref="KeysConverter"/> key-name cache before any test
/// runs.
/// </summary>
/// <remarks>
/// Menu items format their shortcut text through the converter that
/// <see cref="TypeDescriptor"/> caches, one instance shared by every thread.
/// It builds its per-culture dictionary of key names lazily and without a lock,
/// so two test classes constructing a main form on their own STA threads at once
/// can both fill it and fail with "An item with the same key has already been
/// added". Filling it here, on one thread, leaves the parallel tests only reading.
/// </remarks>
internal static class WarmKeysConverter
{
#pragma warning disable CA2255 // Must run before parallel tests build menus.
    [ModuleInitializer]
    internal static void Warm()
    {
        var converter = TypeDescriptor.GetConverter(typeof(Keys));
        var cultures = new[]
        {
            CultureInfo.CurrentCulture,
            CultureInfo.CurrentUICulture,
            CultureInfo.InvariantCulture,
            CultureInfo.GetCultureInfo("en-US"),
            CultureInfo.GetCultureInfo("de-DE"),
        };
        foreach (var culture in cultures)
            converter.ConvertToString(null, culture, Keys.Control | Keys.Shift | Keys.S);
    }
#pragma warning restore CA2255
}
