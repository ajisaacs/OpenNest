using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using ClosedXML.Excel;

namespace OpenNest.IO.Bom
{
    /// <summary>
    /// Reads a BOM workbook's part rows: a SolidWorks-style BOM, or the part list of a nest
    /// package (File &gt; Export Package). See docs/bom-import.md.
    /// </summary>
    public class BomReader : IDisposable
    {
        private const string PartsSheet = "Parts";

        private static readonly PropertyInfo FileNameProperty = typeof(BomItem).GetProperty(nameof(BomItem.FileName));
        private static readonly PropertyInfo PartNameProperty = typeof(BomItem).GetProperty(nameof(BomItem.PartName));
        private static readonly PropertyInfo QtyProperty = typeof(BomItem).GetProperty(nameof(BomItem.Qty));
        private static readonly PropertyInfo ThicknessProperty = typeof(BomItem).GetProperty(nameof(BomItem.Thickness));

        private readonly XLWorkbook workbook;

        public BomReader(string file)
        {
            // Shared, so a BOM still open in Excel can be read.
            using var stream = new FileStream(
                file,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete
            );
            workbook = new XLWorkbook(stream);
        }

        /// <summary>
        /// The rows of the "Parts" sheet, or of the first sheet whose header row names the
        /// drawing files, in sheet order. Rows with nothing in any known column are left out.
        /// Throws <see cref="InvalidOperationException"/> when no sheet has such a header.
        /// </summary>
        public List<BomItem> GetItems()
        {
            var (worksheet, columns) = FindPartsWorksheet();
            var lastRow = worksheet.LastRowUsed()?.RowNumber() ?? 1;
            var items = new List<BomItem>();

            for (var rowIndex = 2; rowIndex <= lastRow; rowIndex++)
            {
                if (columns.Values.All(column => worksheet.Cell(rowIndex, column).IsEmpty()))
                    continue;

                var item = new BomItem { SheetRow = rowIndex };
                foreach (var (property, column) in columns)
                    property.SetValue(item, Read(worksheet.Cell(rowIndex, column), property));
                if (columns.TryGetValue(QtyProperty, out var qtyColumn) && item.Qty == null)
                    item.UnreadQty = worksheet.Cell(rowIndex, qtyColumn).ToTextOrNull();
                items.Add(item);
            }

            return items;
        }

        private static object Read(IXLCell cell, PropertyInfo property)
        {
            if (property == QtyProperty)
                return cell.ToQuantityOrNull();
            var type = property.PropertyType;
            if (type == typeof(int?))
                return cell.ToIntOrNull();
            if (type == typeof(string))
                return cell.IsEmpty() ? null : cell.GetString();
            if (type != typeof(double?))
                throw new NotImplementedException($"Unsupported property type: {type}");

            // A thickness may be text with its name, as a nest package writes it: 0.375" (3/8).
            // Text never goes through the cell's own parse, which reads 0.375 as 375 where a
            // point groups thousands.
            if (property == ThicknessProperty && !cell.IsEmpty() && cell.DataType != XLDataType.Number)
                return BomThickness.TryParse(cell.GetString(), out var thickness) ? thickness : null;
            return cell.ToDoubleOrNull();
        }

        // "Parts" first, as BOMs name it; a nest package's part list is named after the package.
        private (IXLWorksheet, Dictionary<PropertyInfo, int>) FindPartsWorksheet()
        {
            var sheets = workbook.Worksheets.ToList();
            if (workbook.TryGetWorksheet(PartsSheet, out var parts))
            {
                sheets.Remove(parts);
                sheets.Insert(0, parts);
            }

            foreach (var sheet in sheets)
            {
                var columns = FindColumns(sheet);
                if (columns.ContainsKey(FileNameProperty))
                    return (sheet, columns);
            }

            throw new InvalidOperationException(
                "The workbook has no sheet with a 'File Name' or 'Part Name' column in its first row."
            );
        }

        private static Dictionary<PropertyInfo, int> FindColumns(IXLWorksheet worksheet)
        {
            var columns = new Dictionary<PropertyInfo, int>();
            var lastColumn = worksheet.LastColumnUsed()?.ColumnNumber() ?? 0;

            foreach (var property in typeof(BomItem).GetProperties())
            {
                var names = property.GetCustomAttribute<ColumnAttribute>()?.Names;
                if (names == null)
                    continue;

                for (var column = 1; column <= lastColumn; column++)
                {
                    var header = worksheet.Cell(1, column).GetString().Trim();
                    if (!names.Any(n => string.Equals(n, header, StringComparison.OrdinalIgnoreCase)))
                        continue;

                    columns.Add(property, column);
                    break;
                }
            }

            // A list with no File Name column names its drawing files in Part Name.
            if (!columns.ContainsKey(FileNameProperty) && columns.TryGetValue(PartNameProperty, out var partName))
                columns.Add(FileNameProperty, partName);
            return columns;
        }

        public void Dispose()
        {
            workbook?.Dispose();
        }
    }
}
