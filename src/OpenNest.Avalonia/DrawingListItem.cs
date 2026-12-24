using System.ComponentModel;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using OpenNest.Avalonia.Rendering;
using OpenNest.Desktop;

namespace OpenNest.Avalonia
{
    /// <summary>
    /// One row of the Drawings tab list: the shared <see cref="DrawingListRow"/> with its picture
    /// and the WinForms row colors (a pale yellow row once nothing remains to nest, a green or
    /// orange bar for a required quantity that is or is not all nested). The list updates a row
    /// in place while the drawings and their order stay the same.
    /// </summary>
    public sealed class DrawingListItem : INotifyPropertyChanged
    {
        /// <summary>The picture's size, as the WinForms list draws it.</summary>
        public const int ThumbnailWidth = 85;

        public const int ThumbnailHeight = 75;

        private static readonly IBrush Plain = Brushes.White;
        private static readonly IBrush Highlight = new SolidColorBrush(Color.FromRgb(255, 255, 225));
        private static readonly IBrush CompleteBar = new SolidColorBrush(Color.FromRgb(76, 175, 80));
        private static readonly IBrush ShortBar = new SolidColorBrush(Color.FromRgb(255, 152, 0));

        private DrawingListRow row;
        private double scaling;

        public DrawingListItem(DrawingListRow row, double scaling)
        {
            this.row = row;
            this.scaling = scaling;
        }

        public event PropertyChangedEventHandler PropertyChanged;

        public Drawing Drawing => row.Drawing;

        public string Name => row.Name;

        public string Quantity => row.Quantity;

        public bool HasQuantity => row.Quantity != null;

        public string Size => row.Size;

        public string Area => row.Area;

        /// <summary>What is wrong with the drawing's outline, or null.</summary>
        public string Warning => row.Warning == null ? null : "⚠ " + row.Warning;

        public bool HasWarning => row.Warning != null;

        public string WarningTip => row.WarningTip;

        public IBrush Background => row.IsHighlighted ? Highlight : Plain;

        public IBrush Bar => row.Bar switch
        {
            DrawingQuantityBar.Complete => CompleteBar,
            DrawingQuantityBar.Short => ShortBar,
            _ => Brushes.Transparent,
        };

        // Drawn when first shown and cached per drawing until its program or color changes.
        public Bitmap Thumbnail => DrawingThumbnail.For(row.Drawing, ThumbnailWidth, ThumbnailHeight, scaling);

        /// <summary>Shows <paramref name="value"/>, the same drawing's current row.</summary>
        public void Update(DrawingListRow value, double renderScaling)
        {
            row = value;
            scaling = renderScaling;
            // Every property: a color or program change redraws the picture too.
            foreach (var name in Properties)
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        private static readonly string[] Properties =
        {
            nameof(Drawing), nameof(Name), nameof(Quantity), nameof(HasQuantity), nameof(Size), nameof(Area),
            nameof(Background), nameof(Bar), nameof(Thumbnail), nameof(Warning), nameof(HasWarning), nameof(WarningTip),
        };
    }
}
