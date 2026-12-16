using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace OpenNest.Avalonia
{
    /// <summary>Layout pieces the Avalonia dialogs share.</summary>
    internal static class DialogLayout
    {
        /// <summary>A titled box, as the WinForms group boxes.</summary>
        public static Control Group(string header, Control content) => new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = header, FontWeight = FontWeight.SemiBold },
                new Border
                {
                    BorderBrush = Brush.Parse("#C8CDD2"),
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(10),
                    Child = content,
                },
            },
        };
    }
}
