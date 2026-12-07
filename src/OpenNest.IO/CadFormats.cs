using System;
using System.Collections.Generic;
using System.IO;
using ACadSharp;

namespace OpenNest.IO
{
    /// <summary>The drawing file types <see cref="CadImporter"/> reads.</summary>
    public static class CadFormats
    {
        public const string OpenFileFilter =
            "CAD Files (*.dxf;*.dwg;*.svg)|*.dxf;*.dwg;*.svg|"
            + "DXF Files (*.dxf)|*.dxf|DWG Files (*.dwg)|*.dwg|SVG Files (*.svg)|*.svg";

        /// <summary>
        /// The DXF versions save dialogs offer, newest first, with the name each is listed under
        /// ("DXF 2018"). ACadSharp writes and reads back every one.
        /// </summary>
        public static readonly IReadOnlyList<(string Name, ACadVersion Version)> DxfVersions = new[]
        {
            ("DXF 2018", ACadVersion.AC1032),
            ("DXF 2013", ACadVersion.AC1027),
            ("DXF 2010", ACadVersion.AC1024),
            ("DXF 2007", ACadVersion.AC1021),
            ("DXF 2004", ACadVersion.AC1018),
            ("DXF 2000", ACadVersion.AC1015),
            ("DXF R14", ACadVersion.AC1014),
        };

        public static bool IsCadFile(string path)
        {
            var extension = Path.GetExtension(path);
            return extension.Equals(".dxf", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".dwg", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".svg", StringComparison.OrdinalIgnoreCase);
        }
    }
}
