using ClosedXML.Excel;

namespace OpenNest.IO.Bom
{
    public static class CellExtensions
    {
        public static int? ToIntOrNull(this IXLCell cell)
        {
            if (cell.IsEmpty())
                return null;
            if (cell.DataType == XLDataType.Number)
                return (int)cell.GetDouble();
            if (int.TryParse(cell.GetString(), out var i))
                return i;
            return null;
        }

        /// <summary>The cell's text without outer spaces; null when there is none.</summary>
        public static string ToTextOrNull(this IXLCell cell)
        {
            var text = cell.IsEmpty() ? "" : cell.GetString().Trim();
            return text.Length == 0 ? null : text;
        }

        /// <summary>
        /// The whole number a quantity cell holds, as a number or as text; null when it is blank
        /// or holds anything else, which is never rounded or guessed at.
        /// </summary>
        public static int? ToQuantityOrNull(this IXLCell cell)
        {
            if (cell.IsEmpty())
                return null;
            if (cell.DataType == XLDataType.Number)
                return BomQuantity.WholeNumber(cell.GetDouble());
            return BomQuantity.TryRead(cell.GetString(), out var quantity) ? quantity : null;
        }

        public static double? ToDoubleOrNull(this IXLCell cell)
        {
            if (cell.IsEmpty())
                return null;
            if (cell.DataType == XLDataType.Number)
                return cell.GetDouble();
            if (double.TryParse(cell.GetString(), out var result))
                return result;
            return null;
        }
    }
}
