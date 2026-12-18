using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace SbgSplitScreen.Platform
{
    /// <summary>A rectangle in physical desktop pixels.</summary>
    public struct PixelRect
    {
        public int X, Y, Width, Height;

        public PixelRect(int x, int y, int width, int height)
        {
            X = x; Y = y; Width = width; Height = height;
        }

        public bool IsEmpty => Width <= 0 || Height <= 0;

        public override string ToString() => $"{X},{Y},{Width},{Height}";

        public static bool TryParse(string s, out PixelRect rect)
        {
            rect = default;
            if (string.IsNullOrEmpty(s)) return false;
            var parts = s.Split(',');
            if (parts.Length != 4) return false;
            if (!int.TryParse(parts[0], out var x) || !int.TryParse(parts[1], out var y) ||
                !int.TryParse(parts[2], out var w) || !int.TryParse(parts[3], out var h))
                return false;
            rect = new PixelRect(x, y, w, h);
            return !rect.IsEmpty;
        }
    }

    /// <summary>Finds and manipulates the Unity player window of a process.</summary>
    internal static class GameWindow
    {
        private const string UnityWindowClass = "UnityWndClass";

        public static IntPtr FindMainWindow(int processId)
        {
            IntPtr found = IntPtr.Zero;
            Win32.EnumWindows((hwnd, _) =>
            {
                Win32.GetWindowThreadProcessId(hwnd, out uint pid);
                if (pid != (uint)processId) return true;
                if (Win32.GetClassName(hwnd) != UnityWindowClass) return true;
                found = hwnd;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        public static IntPtr FindOwnWindow() => FindMainWindow(Process.GetCurrentProcess().Id);

        /// <summary>Removes the frame and moves/resizes the window so its client area is exactly <paramref name="rect"/>.</summary>
        public static void ApplyBorderless(IntPtr hwnd, PixelRect rect, bool topmost, bool noActivate)
        {
            if (hwnd == IntPtr.Zero) return;

            long style = Win32.GetStyle(hwnd);
            long newStyle = (style & ~(Win32.WS_CAPTION | Win32.WS_THICKFRAME | Win32.WS_SYSMENU |
                                       Win32.WS_MINIMIZEBOX | Win32.WS_MAXIMIZEBOX | Win32.WS_BORDER | Win32.WS_DLGFRAME))
                            | Win32.WS_POPUP | Win32.WS_VISIBLE;
            if (newStyle != style) Win32.SetStyle(hwnd, newStyle);

            long ex = Win32.GetExStyle(hwnd);
            long newEx = ex & ~(Win32.WS_EX_DLGMODALFRAME | Win32.WS_EX_WINDOWEDGE | Win32.WS_EX_CLIENTEDGE | Win32.WS_EX_STATICEDGE);
            newEx = noActivate ? newEx | Win32.WS_EX_NOACTIVATE : newEx & ~Win32.WS_EX_NOACTIVATE;
            if (newEx != ex) Win32.SetExStyle(hwnd, newEx);

            Win32.SetWindowPos(hwnd, topmost ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST,
                rect.X, rect.Y, rect.Width, rect.Height,
                Win32.SWP_FRAMECHANGED | Win32.SWP_SHOWWINDOW | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);
        }

        /// <summary>A no-activate window never takes the keyboard focus when shown or clicked.</summary>
        public static void SetNoActivate(IntPtr hwnd, bool noActivate)
        {
            if (hwnd == IntPtr.Zero) return;
            long ex = Win32.GetExStyle(hwnd);
            long newEx = noActivate ? ex | Win32.WS_EX_NOACTIVATE : ex & ~Win32.WS_EX_NOACTIVATE;
            if (newEx != ex) Win32.SetExStyle(hwnd, newEx);
        }

        /// <summary>True when the window already has a borderless client area matching <paramref name="rect"/>.</summary>
        public static bool IsPlaced(IntPtr hwnd, PixelRect rect)
        {
            if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return false;
            if ((Win32.GetStyle(hwnd) & Win32.WS_CAPTION) != 0) return false;
            return r.Left == rect.X && r.Top == rect.Y && r.Width == rect.Width && r.Height == rect.Height;
        }

        public struct SavedState
        {
            public long Style, ExStyle;
            public Win32.RECT Rect;
            public bool Valid;
        }

        public static SavedState Save(IntPtr hwnd)
        {
            var s = new SavedState();
            if (hwnd == IntPtr.Zero) return s;
            s.Style = Win32.GetStyle(hwnd);
            s.ExStyle = Win32.GetExStyle(hwnd);
            s.Valid = Win32.GetWindowRect(hwnd, out s.Rect);
            return s;
        }

        public static void Restore(IntPtr hwnd, SavedState s)
        {
            if (hwnd == IntPtr.Zero || !s.Valid) return;
            Win32.SetStyle(hwnd, s.Style);
            Win32.SetExStyle(hwnd, s.ExStyle & ~Win32.WS_EX_TOPMOST);
            Win32.SetWindowPos(hwnd, Win32.HWND_NOTOPMOST, s.Rect.Left, s.Rect.Top, s.Rect.Width, s.Rect.Height,
                Win32.SWP_FRAMECHANGED | Win32.SWP_SHOWWINDOW | Win32.SWP_NOACTIVATE);
        }

        /// <summary>One line for the log: where the window really is versus where it should be.</summary>
        public static string Describe(IntPtr hwnd, PixelRect target)
        {
            if (hwnd == IntPtr.Zero || !Win32.GetWindowRect(hwnd, out var r)) return "window not found";
            Win32.GetClientRect(hwnd, out var c);
            bool caption = (Win32.GetStyle(hwnd) & Win32.WS_CAPTION) != 0;
            return $"window={r} client={c.Width}x{c.Height} caption={caption} target={target} " +
                   $"render={UnityEngine.Screen.width}x{UnityEngine.Screen.height} mode={UnityEngine.Screen.fullScreenMode} pinned={WindowPin.IsPinned}";
        }

        public static void SetTitle(IntPtr hwnd, string title)
        {
            if (hwnd != IntPtr.Zero) Win32.SetWindowText(hwnd, title);
        }

        /// <summary>Gives keyboard focus to <paramref name="hwnd"/> (works when the calling process currently owns the foreground).</summary>
        public static bool Focus(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return false;
            return Win32.SetForegroundWindow(hwnd);
        }

        public static bool IsForeground(IntPtr hwnd) => hwnd != IntPtr.Zero && Win32.GetForegroundWindow() == hwnd;

        public struct MonitorInfo
        {
            public PixelRect Bounds;
            public PixelRect WorkArea;
            public bool Primary;
        }

        public static List<MonitorInfo> GetMonitors()
        {
            var list = new List<MonitorInfo>();
            Win32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr hdc, ref Win32.RECT r, IntPtr data) =>
            {
                if (TryGetMonitorInfo(hMon, out var info)) list.Add(info);
                return true;
            }, IntPtr.Zero);
            // Primary first, then left-to-right, top-to-bottom: a stable, human-friendly order.
            list.Sort((a, b) =>
            {
                if (a.Primary != b.Primary) return a.Primary ? -1 : 1;
                int c = a.Bounds.X.CompareTo(b.Bounds.X);
                return c != 0 ? c : a.Bounds.Y.CompareTo(b.Bounds.Y);
            });
            return list;
        }

        public static bool TryGetMonitorForWindow(IntPtr hwnd, out MonitorInfo info)
        {
            info = default;
            if (hwnd == IntPtr.Zero) return false;
            return TryGetMonitorInfo(Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST), out info);
        }

        private static bool TryGetMonitorInfo(IntPtr hMon, out MonitorInfo info)
        {
            info = default;
            var mi = new Win32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Win32.MONITORINFO)) };
            if (!Win32.GetMonitorInfo(hMon, ref mi)) return false;
            info.Bounds = new PixelRect(mi.rcMonitor.Left, mi.rcMonitor.Top, mi.rcMonitor.Width, mi.rcMonitor.Height);
            info.WorkArea = new PixelRect(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Width, mi.rcWork.Height);
            info.Primary = (mi.dwFlags & Win32.MONITORINFOF_PRIMARY) != 0;
            return true;
        }
    }
}
