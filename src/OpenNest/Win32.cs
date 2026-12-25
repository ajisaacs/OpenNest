using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace OpenNest
{
    public static class Win32
    {
        [DllImport("kernel32")]
        public static extern long WritePrivateProfileString(
            string section,
            string key,
            string val,
            string filePath
        );

        [DllImport("kernel32")]
        public static extern int GetPrivateProfileString(
            string section,
            string key,
            string def,
            StringBuilder retVal,
            int size,
            string filePath
        );

        /// <summary>The window with keyboard focus on this thread, or zero.</summary>
        [DllImport("user32.dll")]
        public static extern IntPtr GetFocus();

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", ExactSpelling = true)]
        public static extern int SetWindowPos(
            IntPtr hWnd,
            IntPtr hWndInsertAfter,
            int X,
            int Y,
            int cx,
            int cy,
            uint uFlags
        );

        [DllImport("user32.dll")]
        private static extern int GetUpdateRgn(IntPtr hWnd, IntPtr hRgn, bool bErase);

        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr handle);

        /// <summary>
        /// The exact part of the window's client area waiting to be painted, where a paint event
        /// gives only the rectangle around it. Read it before the window handles WM_PAINT.
        /// </summary>
        public static Region GetUpdateRegion(IntPtr hWnd)
        {
            var handle = CreateRectRgn(0, 0, 0, 0);
            try
            {
                GetUpdateRgn(hWnd, handle, false);
                return Region.FromHrgn(handle);
            }
            finally
            {
                DeleteObject(handle);
            }
        }

        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SystemParametersInfo(uint action, uint param,
            [MarshalAs(UnmanagedType.Bool)] out bool value, uint flags);

        /// <summary>Whether Windows' "Animation effects" setting is on.</summary>
        public static bool AnimationsEnabled
        {
            get
            {
                const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
                return !SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0) || enabled;
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool FlashWindowEx(ref FLASHWINFO info);

        [StructLayout(LayoutKind.Sequential)]
        private struct FLASHWINFO
        {
            public uint cbSize;
            public IntPtr hwnd;
            public uint dwFlags;
            public uint uCount;
            public uint dwTimeout;
        }

        /// <summary>Flashes the window's taskbar button until the window comes to the foreground.</summary>
        public static void FlashTaskbarUntilActive(IntPtr hWnd)
        {
            const uint FLASHW_TRAY = 0x2;
            const uint FLASHW_TIMERNOFG = 0xC;
            var info = new FLASHWINFO
            {
                cbSize = (uint)Marshal.SizeOf<FLASHWINFO>(),
                hwnd = hWnd,
                dwFlags = FLASHW_TRAY | FLASHW_TIMERNOFG,
            };
            FlashWindowEx(ref info);
        }

        #region Constants

        public const int GWL_EXSTYLE = -20;
        public const int WS_EX_CLIENTEDGE = 0x200;
        public const uint SWP_NOSIZE = 0x0001;
        public const uint SWP_NOMOVE = 0x0002;
        public const uint SWP_NOZORDER = 0x0004;
        public const uint SWP_NOREDRAW = 0x0008;
        public const uint SWP_NOACTIVATE = 0x0010;
        public const uint SWP_FRAMECHANGED = 0x0020;
        public const uint SWP_SHOWWINDOW = 0x0040;
        public const uint SWP_HIDEWINDOW = 0x0080;
        public const uint SWP_NOCOPYBITS = 0x0100;
        public const uint SWP_NOOWNERZORDER = 0x0200;
        public const uint SWP_NOSENDCHANGING = 0x0400;

        #endregion Constants
    }
}
