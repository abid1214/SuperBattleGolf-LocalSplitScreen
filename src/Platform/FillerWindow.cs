using System;
using System.Runtime.InteropServices;

namespace SbgSplitScreen.Platform
{
    /// <summary>
    /// A plain black, non-activating popup used to cover the unused quarter of a 3-player grid. It uses
    /// DefWindowProc directly (no managed callback), and Unity's main-thread message loop services it.
    /// Must be created and destroyed on Unity's main thread.
    /// </summary>
    internal static class FillerWindow
    {
        private const string ClassName = "SbgSplitScreenFiller";
        private const long WS_EX_TOOLWINDOW = 0x00000080L;
        private const int BLACK_BRUSH = 4;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WNDCLASSEX
        {
            public int cbSize;
            public uint style;
            public IntPtr lpfnWndProc;
            public int cbClsExtra, cbWndExtra;
            public IntPtr hInstance, hIcon, hCursor, hbrBackground;
            public string lpszMenuName, lpszClassName;
            public IntPtr hIconSm;
        }

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern ushort RegisterClassExW(ref WNDCLASSEX wc);

        [DllImport("user32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateWindowExW(long exStyle, string className, string windowName, long style,
            int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyWindow(IntPtr hwnd);

        [DllImport("gdi32.dll")]
        private static extern IntPtr GetStockObject(int obj);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string name);

        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)]
        private static extern IntPtr GetProcAddress(IntPtr module, string name);

        private static bool registered;
        private static IntPtr hwnd;

        public static void Show(PixelRect rect, bool topmost)
        {
            Hide();
            if (rect.IsEmpty) return;
            try
            {
                IntPtr instance = GetModuleHandleW(null);
                if (!registered)
                {
                    var wc = new WNDCLASSEX
                    {
                        cbSize = Marshal.SizeOf(typeof(WNDCLASSEX)),
                        lpfnWndProc = GetProcAddress(GetModuleHandleW("user32.dll"), "DefWindowProcW"),
                        hInstance = instance,
                        hbrBackground = GetStockObject(BLACK_BRUSH),
                        lpszClassName = ClassName,
                    };
                    registered = RegisterClassExW(ref wc) != 0 || Marshal.GetLastWin32Error() == 1410; // ERROR_CLASS_ALREADY_EXISTS
                }
                if (!registered) return;

                long ex = WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE | (topmost ? Win32.WS_EX_TOPMOST : 0);
                hwnd = CreateWindowExW(ex, ClassName, "", Win32.WS_POPUP | Win32.WS_VISIBLE,
                    rect.X, rect.Y, rect.Width, rect.Height, IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not create the black filler window: {e.Message}");
                hwnd = IntPtr.Zero;
            }
        }

        public static void Hide()
        {
            if (hwnd == IntPtr.Zero) return;
            DestroyWindow(hwnd);
            hwnd = IntPtr.Zero;
        }
    }
}
