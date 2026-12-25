using System;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace OpenNest.Controls
{
    /// <summary>
    /// An off-screen image whose pixels can be read and written directly and copied to and from
    /// a <see cref="Graphics"/> without GDI+, which is far slower for many small areas.
    /// </summary>
    internal sealed class PixelBuffer : IDisposable
    {
        private readonly IntPtr deviceContext;
        private readonly IntPtr bitmap;
        private readonly IntPtr previousBitmap;
        private readonly IntPtr pixels;

        public PixelBuffer(Size size)
        {
            Size = size;
            var header = new BitmapInfoHeader
            {
                Size = Marshal.SizeOf<BitmapInfoHeader>(),
                Width = size.Width,
                Height = -size.Height, // top row first
                Planes = 1,
                BitCount = 32,
            };
            deviceContext = CreateCompatibleDC(IntPtr.Zero);
            bitmap = CreateDIBSection(deviceContext, ref header, 0, out pixels, IntPtr.Zero, 0);
            if (bitmap == IntPtr.Zero)
            {
                DeleteDC(deviceContext);
                throw new Win32Exception();
            }
            previousBitmap = SelectObject(deviceContext, bitmap);
        }

        public Size Size { get; }

        /// <summary>The pixel's color as 0xRRGGBB. Coordinates are not checked.</summary>
        public int this[int x, int y]
        {
            get => Marshal.ReadInt32(pixels, Offset(x, y)) & 0xFFFFFF;
            set => Marshal.WriteInt32(pixels, Offset(x, y), value);
        }

        private int Offset(int x, int y) => (y * Size.Width + x) * 4;

        /// <summary>Copies an area of what has been drawn on the graphics to the same place here.</summary>
        public void CopyFrom(Graphics source, Rectangle area)
        {
            var context = source.GetHdc();
            try
            {
                Copy(context, deviceContext, area);
            }
            finally
            {
                source.ReleaseHdc(context);
            }
            GdiFlush(); // before the pixels are read directly
        }

        /// <summary>Copies areas of another buffer to the same places here.</summary>
        public void CopyFrom(PixelBuffer source, ReadOnlySpan<Rectangle> areas)
        {
            foreach (var area in areas)
                Copy(source.deviceContext, deviceContext, area);
            GdiFlush();
        }

        /// <summary>Copies areas to the same places on the graphics, in device pixels.</summary>
        public void CopyTo(Graphics target, ReadOnlySpan<Rectangle> areas)
        {
            var context = target.GetHdc();
            try
            {
                foreach (var area in areas)
                    Copy(deviceContext, context, area);
            }
            finally
            {
                target.ReleaseHdc(context);
            }
        }

        private static void Copy(IntPtr source, IntPtr target, Rectangle area)
        {
            const int SRCCOPY = 0x00CC0020;
            BitBlt(target, area.X, area.Y, area.Width, area.Height, source, area.X, area.Y, SRCCOPY);
        }

        public void Dispose()
        {
            SelectObject(deviceContext, previousBitmap);
            DeleteObject(bitmap);
            DeleteDC(deviceContext);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size;
            public int Width;
            public int Height;
            public short Planes;
            public short BitCount;
            public int Compression;
            public int SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public int ClrUsed;
            public int ClrImportant;
        }

        [DllImport("gdi32.dll", SetLastError = true)]
        private static extern IntPtr CreateDIBSection(IntPtr deviceContext, ref BitmapInfoHeader header,
            uint usage, out IntPtr pixels, IntPtr section, uint offset);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateCompatibleDC(IntPtr deviceContext);

        [DllImport("gdi32.dll")]
        private static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr handle);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool BitBlt(IntPtr target, int x, int y, int width, int height,
            IntPtr source, int sourceX, int sourceY, int operation);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GdiFlush();

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr handle);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteDC(IntPtr deviceContext);
    }
}
