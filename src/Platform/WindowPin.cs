using System;
using System.Runtime.InteropServices;

namespace SbgSplitScreen.Platform
{
    /// <summary>
    /// Keeps the game window exactly on its tile. Unity's windowed mode keeps re-applying its own title bar and size
    /// (it shrinks windows that wouldn't fit with a title bar, and pins non-resizable windows to its own size), which
    /// fought our tiling and made player 1's window flicker and overlap the others. While pinned, this window-procedure
    /// hook lets Unity process every message as usual and then overrides the frame style, position and size it asked for.
    /// It also swallows Alt+Enter, which would switch the window to fullscreen.
    /// </summary>
    internal static class WindowPin
    {
        private const int GWLP_WNDPROC = -4;
        private const uint WM_WINDOWPOSCHANGING = 0x0046;
        private const uint WM_GETMINMAXINFO = 0x0024;
        private const uint WM_STYLECHANGING = 0x007C;
        private const uint WM_NCDESTROY = 0x0082;
        private const uint WM_SYSKEYDOWN = 0x0104;
        private const uint WM_SYSCHAR = 0x0106;
        private const int VK_RETURN = 0x0D;
        private const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_HIDEWINDOW = 0x0080;
        private const int Minimized = -32000;

        private const long FrameStyles = Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_SYSMENU |
                                         Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX | Win32.WS_BORDER | Win32.WS_DLGFRAME;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct WINDOWPOS
        {
            public IntPtr hwnd, hwndInsertAfter;
            public int x, y, cx, cy;
            public uint flags;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct STYLESTRUCT
        {
            public uint styleOld, styleNew;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int x, y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MINMAXINFO
        {
            public POINT reserved, maxSize, maxPosition, minTrackSize, maxTrackSize;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr CallWindowProcW(IntPtr prevProc, IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hwnd);

        // Kept in static fields so the garbage collector never frees the delegate Windows is calling.
        private static WndProc hook;
        private static IntPtr hookPtr;
        private static IntPtr originalProc;
        private static IntPtr hookedWindow;
        private static PixelRect rect;
        private static volatile bool active;

        public static bool IsPinned => active;

        /// <summary>Pins <paramref name="hwnd"/> to <paramref name="target"/> (call again to move the pin).</summary>
        public static void Pin(IntPtr hwnd, PixelRect target)
        {
            if (hwnd == IntPtr.Zero || target.IsEmpty) return;
            rect = target;
            if (hookedWindow != hwnd)
            {
                Release();
                if (hookedWindow != IntPtr.Zero) return; // couldn't unhook a previous window; stay out of the way
                if (hook == null)
                {
                    hook = Hook;
                    hookPtr = Marshal.GetFunctionPointerForDelegate(hook);
                }
                originalProc = Win32.SetWindowLongPtr(hwnd, GWLP_WNDPROC, hookPtr);
                if (originalProc == IntPtr.Zero)
                {
                    Plugin.Log.LogWarning("Couldn't hook the game window; it will be put back on its tile once a second instead.");
                    return;
                }
                hookedWindow = hwnd;
            }
            active = true;
        }

        /// <summary>Stops enforcing and removes the hook (if nobody hooked the window after us).</summary>
        public static void Release()
        {
            active = false;
            if (hookedWindow == IntPtr.Zero) return;
            if (Win32.GetWindowLongPtr(hookedWindow, GWLP_WNDPROC) == hookPtr)
            {
                Win32.SetWindowLongPtr(hookedWindow, GWLP_WNDPROC, originalProc);
                hookedWindow = IntPtr.Zero;
                originalProc = IntPtr.Zero;
            }
            // Otherwise another component wrapped our hook; it stays installed as a pure pass-through.
        }

        private static unsafe IntPtr Hook(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            var original = originalProc;
            IntPtr result = IntPtr.Zero;
            bool passedOn = false;
            try
            {
                if (msg == WM_NCDESTROY)
                {
                    // The window is going away: unhook and let Unity finish with its own procedure.
                    active = false;
                    if (Win32.GetWindowLongPtr(hwnd, GWLP_WNDPROC) == hookPtr) Win32.SetWindowLongPtr(hwnd, GWLP_WNDPROC, original);
                    hookedWindow = IntPtr.Zero;
                }
                else if (active)
                {
                    switch (msg)
                    {
                        case WM_SYSKEYDOWN:
                        case WM_SYSCHAR:
                            if ((int)wParam == VK_RETURN) return IntPtr.Zero; // Alt+Enter: stay windowed
                            break;

                        case WM_STYLECHANGING:
                            if ((int)wParam == Win32.GWL_STYLE)
                            {
                                result = CallWindowProcW(original, hwnd, msg, wParam, lParam);
                                passedOn = true;
                                var style = (STYLESTRUCT*)lParam;
                                style->styleNew = (uint)((style->styleNew & ~FrameStyles) | Win32.WS_POPUP);
                                return result;
                            }
                            break;

                        case WM_GETMINMAXINFO:
                        {
                            result = CallWindowProcW(original, hwnd, msg, wParam, lParam);
                            passedOn = true;
                            var info = (MINMAXINFO*)lParam;
                            if (info->minTrackSize.x > rect.Width) info->minTrackSize.x = rect.Width;
                            if (info->minTrackSize.y > rect.Height) info->minTrackSize.y = rect.Height;
                            if (info->maxTrackSize.x < rect.Width) info->maxTrackSize.x = rect.Width;
                            if (info->maxTrackSize.y < rect.Height) info->maxTrackSize.y = rect.Height;
                            return result;
                        }

                        case WM_WINDOWPOSCHANGING:
                        {
                            // Let Unity (and Windows' size limits) have their say first, then put the tile back.
                            result = CallWindowProcW(original, hwnd, msg, wParam, lParam);
                            passedOn = true;
                            var pos = (WINDOWPOS*)lParam;
                            bool minimizing = (pos->x <= Minimized && pos->y <= Minimized) || IsIconic(hwnd);
                            if (!minimizing && (pos->flags & SWP_HIDEWINDOW) == 0)
                            {
                                if ((pos->flags & SWP_NOMOVE) == 0)
                                {
                                    pos->x = rect.X;
                                    pos->y = rect.Y;
                                }
                                if ((pos->flags & SWP_NOSIZE) == 0)
                                {
                                    pos->cx = rect.Width;
                                    pos->cy = rect.Height;
                                }
                            }
                            return result;
                        }
                    }
                }
            }
            catch (Exception)
            {
                // Never let an exception escape into Windows' message dispatch.
            }
            return passedOn ? result : CallWindowProcW(original, hwnd, msg, wParam, lParam);
        }
    }
}
