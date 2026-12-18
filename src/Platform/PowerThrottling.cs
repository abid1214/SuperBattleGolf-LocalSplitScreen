using System;
using System.Runtime.InteropServices;

namespace SbgSplitScreen.Platform
{
    /// <summary>
    /// Windows gives a window that is visible but not focused a lower "quality of service": on hybrid CPUs (Intel 12th gen and
    /// later) its threads are more likely to run on the efficiency cores, on battery its clock speed is capped, and when it is
    /// covered its timer requests may be ignored. Every split-screen window but the focused one is in that situation, so each
    /// one tells Windows it is not background work. No administrator rights are needed; it only affects this process.
    /// </summary>
    internal static class PowerThrottling
    {
        private const int ProcessPowerThrottling = 4;     // PROCESS_INFORMATION_CLASS
        private const uint CurrentVersion = 1;            // PROCESS_POWER_THROTTLING_CURRENT_VERSION
        private const uint ExecutionSpeed = 0x1;          // PROCESS_POWER_THROTTLING_EXECUTION_SPEED
        private const uint IgnoreTimerResolution = 0x4;   // PROCESS_POWER_THROTTLING_IGNORE_TIMER_RESOLUTION (Windows 11)

        [StructLayout(LayoutKind.Sequential)]
        private struct State
        {
            public uint Version, ControlMask, StateMask;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetProcessInformation(IntPtr process, int infoClass, ref State info, int size);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetProcessInformation(IntPtr process, int infoClass, ref State info, int size);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        /// <summary>
        /// Opts this process out of power throttling: full speed on any core, and timer requests always honoured.
        /// Returns a short description of what was set, or null if Windows refused (older versions, Wine).
        /// </summary>
        public static string Disable()
        {
            if (Set(ExecutionSpeed | IgnoreTimerResolution, 0)) return "full speed, timers honoured";
            // Windows 10 doesn't know the timer flag and rejects the whole request; ask for the part it supports.
            return Set(ExecutionSpeed, 0) ? "full speed" : null;
        }

        /// <summary>Reads this process's current setting (to put it back later).</summary>
        public static bool TryGet(out uint controlMask, out uint stateMask)
        {
            var s = new State { Version = CurrentVersion };
            bool ok;
            try
            {
                ok = GetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref s, Marshal.SizeOf(typeof(State)));
            }
            catch (Exception)
            {
                ok = false; // older Windows or Wine: nothing to read
            }
            controlMask = ok ? s.ControlMask : 0;
            stateMask = ok ? s.StateMask : 0;
            return ok;
        }

        /// <summary>Puts back a setting read with <see cref="TryGet"/> (0, 0 hands the decision back to Windows).</summary>
        public static bool Set(uint controlMask, uint stateMask)
        {
            var s = new State { Version = CurrentVersion, ControlMask = controlMask, StateMask = stateMask };
            try
            {
                return SetProcessInformation(GetCurrentProcess(), ProcessPowerThrottling, ref s, Marshal.SizeOf(typeof(State)));
            }
            catch (Exception)
            {
                return false; // older Windows or Wine: nothing to do
            }
        }
    }
}
