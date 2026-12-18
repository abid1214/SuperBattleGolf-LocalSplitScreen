using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using SbgSplitScreen.Platform;
using UnityEngine;

namespace SbgSplitScreen.Session
{
    /// <summary>Host side: starts, watches and stops the guest game processes.</summary>
    internal sealed class GuestManager
    {
        public sealed class Guest
        {
            public int PlayerNumber;
            public PixelRect Rect;
            public string GamepadKey;
            public bool KeyboardMouse;
            /// <summary>Held open for as long as we track the guest, so its process id can't be reused by another program.</summary>
            public Process Process;
            public bool Launched;
            public int Restarts;
            public int FailedLaunches;
            public string LastError;

            public bool IsRunning
            {
                get
                {
                    try
                    {
                        return Process != null && !Process.HasExited;
                    }
                    catch (Exception)
                    {
                        return false;
                    }
                }
            }
        }

        private const int MaxRestarts = 3;
        private const int MaxFailedLaunches = 3;
        private const float StaggerSeconds = 3f;

        private readonly List<Guest> guests = new List<Guest>();
        private float nextLaunchAt;
        private float nextHealthCheck;

        public IReadOnlyList<Guest> Guests => guests;

        /// <summary>Raised when a guest window that was running has gone away: (player number, will it be relaunched).</summary>
        public event Action<int, bool> GuestExited;

        public void Add(int playerNumber, PixelRect rect, string gamepadKey, bool keyboardMouse)
        {
            guests.Add(new Guest { PlayerNumber = playerNumber, Rect = rect, GamepadKey = gamepadKey ?? "", KeyboardMouse = keyboardMouse });
        }

        /// <summary>
        /// Launches guests one at a time (they share BepInEx's files and the disk) and restarts ones that died.
        /// Restarts go through the same queue, so they are staggered too.
        /// </summary>
        public void Update(bool relaunchCrashed)
        {
            float now = Time.unscaledTime;
            if (now >= nextHealthCheck)
            {
                nextHealthCheck = now + 2f;
                foreach (var g in guests)
                {
                    if (!g.Launched || g.Process == null || g.IsRunning) continue;
                    DisposeProcess(g);
                    bool relaunch = relaunchCrashed && g.Restarts < MaxRestarts;
                    GuestExited?.Invoke(g.PlayerNumber, relaunch);
                    if (relaunch)
                    {
                        g.Restarts++;
                        g.Launched = false; // back in the launch queue
                        Plugin.Log.LogWarning($"Player {g.PlayerNumber}'s window closed; starting it again ({g.Restarts}/{MaxRestarts}).");
                    }
                    else if (g.LastError == null)
                    {
                        g.LastError = "window closed";
                    }
                }
            }

            if (now < nextLaunchAt) return;
            foreach (var g in guests)
            {
                if (g.Launched) continue;
                Launch(g);
                nextLaunchAt = now + StaggerSeconds;
                break;
            }
        }

        private static void Launch(Guest g)
        {
            g.Launched = true;
            try
            {
                if (g.Restarts > 0) KeepCrashLog(g);
                var args = BuildArguments(g);
                string exe = BepInEx.Paths.ExecutablePath;
                g.Process = ProcessLauncher.Start(exe, args, Path.GetDirectoryName(exe),
                    name => name.StartsWith("DOORSTOP_", StringComparison.OrdinalIgnoreCase));
                g.LastError = null;
                Plugin.Log.LogInfo($"Started player {g.PlayerNumber}'s window (pid {g.Process.Id}).");
                Plugin.Log.LogDebug($"Command line: \"{exe}\" {string.Join(" ", args)}");
            }
            catch (Exception e)
            {
                g.Process = null;
                g.LastError = "could not start: " + e.Message;
                Plugin.Log.LogError($"Could not start player {g.PlayerNumber}'s window: {e}");
                // Try again on a later pass rather than giving up on the first hiccup.
                if (++g.FailedLaunches < MaxFailedLaunches) g.Launched = false;
            }
        }

        /// <summary>Unity truncates -logFile at startup; keep the crashed window's log for bug reports.</summary>
        private static void KeepCrashLog(Guest g)
        {
            try
            {
                var log = LogPath(g.PlayerNumber);
                if (!File.Exists(log)) return;
                var kept = Path.Combine(Application.persistentDataPath, $"Player-splitscreen-P{g.PlayerNumber}-crash{g.Restarts}.log");
                if (File.Exists(kept)) File.Delete(kept);
                File.Move(log, kept);
                Plugin.Log.LogInfo($"Saved player {g.PlayerNumber}'s previous log as {kept}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Could not keep player {g.PlayerNumber}'s crash log: {e.Message}");
            }
        }

        private static string LogPath(int player) =>
            Path.Combine(Application.persistentDataPath, $"Player-splitscreen-P{player}.log");

        /// <summary>This process's own arguments (they carry r2modman's BepInEx/Doorstop switches) minus window and session switches, plus the guest's.</summary>
        private static List<string> BuildArguments(Guest g)
        {
            var src = Environment.GetCommandLineArgs();
            var args = new List<string>();
            for (int i = 1; i < src.Length; i++)
            {
                string a = src[i];
                if (a.StartsWith("+"))
                {
                    // Dev-console / Steam connect commands (e.g. +connect_lobby <id>) take every following plain token.
                    while (i + 1 < src.Length && !LooksLikeSwitch(src[i + 1])) i++;
                    continue;
                }
                if (TakesValue(a, out int values))
                {
                    for (int v = 0; v < values && i + 1 < src.Length && !LooksLikeSwitch(src[i + 1]); v++) i++;
                    continue;
                }
                if (IsDroppedFlag(a)) continue;
                args.Add(a);
            }

            args.AddRange(new[]
            {
                SessionInfo.ArgGuest, g.PlayerNumber.ToString(),
                SessionInfo.ArgCount, SessionInfo.PlayerCount.ToString(),
                SessionInfo.ArgHostPid, SessionInfo.HostProcessId.ToString(),
                SessionInfo.ArgPort, SessionInfo.Port.ToString(),
                SessionInfo.ArgRect, g.Rect.ToString(),
                SessionInfo.ArgInput, string.IsNullOrEmpty(g.GamepadKey) ? "none" : g.GamepadKey,
                SessionInfo.ArgKeyboard, g.KeyboardMouse ? "1" : "0",
                SessionInfo.ArgSession, SessionInfo.SessionId,
                "--enable-console", "false",
                "-screen-fullscreen", "0",
                "-screen-width", g.Rect.Width.ToString(),
                "-screen-height", g.Rect.Height.ToString(),
                "-popupwindow",
                "-logFile", LogPath(g.PlayerNumber),
            });
            return args;
        }

        private static bool LooksLikeSwitch(string a) => a.StartsWith("-") || a.StartsWith("+");

        /// <summary>Switches guests must not inherit, with how many value tokens follow them.</summary>
        private static bool TakesValue(string a, out int values)
        {
            values = 1;
            if (a.StartsWith(SessionInfo.ArgPrefix, StringComparison.OrdinalIgnoreCase)) return true;
            switch (a.ToLowerInvariant())
            {
                case "-screen-fullscreen":
                case "-screen-width":
                case "-screen-height":
                case "-window-mode":
                case "-monitor":
                case "-logfile":
                case "--enable-console":
                    return true;
                case "-parenthwnd":
                    values = 2; // <hwnd> [delayed]
                    return true;
            }
            return false;
        }

        private static bool IsDroppedFlag(string a)
        {
            switch (a.ToLowerInvariant())
            {
                case "-popupwindow":
                case "-fullscreen":
                case "-single-instance": // would make every guest close itself straight away
                case "-nolog":
                    return true;
            }
            return false;
        }

        /// <summary>Asks every guest window to close; returns their processes so the caller can kill stragglers later.</summary>
        public List<Process> StopAll()
        {
            var processes = new List<Process>();
            foreach (var g in guests)
            {
                if (g.Process == null) continue;
                if (g.IsRunning)
                {
                    var hwnd = GameWindow.FindMainWindow(g.Process.Id);
                    if (hwnd != IntPtr.Zero) Win32.PostMessage(hwnd, Win32.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    processes.Add(g.Process);
                }
                else
                {
                    g.Process.Dispose();
                }
                g.Process = null;
            }
            guests.Clear();
            return processes;
        }

        public static bool AllExited(List<Process> processes)
        {
            foreach (var p in processes)
            {
                try
                {
                    if (!p.HasExited) return false;
                }
                catch (Exception)
                {
                    // Treat an unreadable process as gone.
                }
            }
            return true;
        }

        public static void KillAndDispose(List<Process> processes)
        {
            foreach (var p in processes)
            {
                try
                {
                    if (!p.HasExited) p.Kill();
                }
                catch (Exception)
                {
                    // Already gone.
                }
                finally
                {
                    p.Dispose();
                }
            }
            processes.Clear();
        }

        private static void DisposeProcess(Guest g)
        {
            try
            {
                g.Process?.Dispose();
            }
            catch (Exception)
            {
                // Ignore.
            }
            g.Process = null;
        }
    }
}
