namespace OpenNest.IO.Bom
{
    public class BomItem
    {
        /// <summary>The worksheet row the item was read from; the header is row 1.</summary>
        public int SheetRow { get; set; }

        [Column("Item #", "Item Number", "Item Num")]
        public int? ItemNum { get; set; }

        [Column("File Name")]
        public string FileName { get; set; }

        /// <summary>The whole number in the quantity column; null when it is blank or holds anything else.</summary>
        [Column("Qty", "Quantity")]
        public int? Qty { get; set; }

        /// <summary>
        /// The quantity column's text when it is not a whole number, such as "12 EA" or 2.9; null
        /// when <see cref="Qty"/> was read or the cell is blank.
        /// </summary>
        public string UnreadQty { get; set; }

        [Column("Description")]
        public string Description { get; set; }

        [Column("Part", "Part Name")]
        public string PartName { get; set; }

        [Column("Config", "Configuration")]
        public string ConfigurationName { get; set; }

        [Column("Thickness")]
        public double? Thickness { get; set; }

        [Column("Material")]
        public string Material { get; set; }

        [Column("K-Factor")]
        public double? KFactor { get; set; }

        [Column("Default Bend Radius")]
        public double? DefaultBendRadius { get; set; }
    }
}
