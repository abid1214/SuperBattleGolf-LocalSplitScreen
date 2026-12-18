using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Mirror;
using SbgSplitScreen.Devices;
using SbgSplitScreen.Game;
using SbgSplitScreen.Patches;
using SbgSplitScreen.Platform;
using UnityEngine;

namespace SbgSplitScreen.Session
{
    /// <summary>What the panel (or AutoStart) asks for.</summary>
    internal sealed class SessionPlan
    {
        public int Players = 2;
        public bool Player1KeyboardMouse = true;
        /// <summary>Controller key per player (index 0 = player 1); empty = none.</summary>
        public readonly string[] Pads = new string[SessionInfo.MaxPlayers];
    }

    /// <summary>Player 1's side of a split-screen session.</summary>
    internal sealed class HostSession
    {
        private const float KillStragglersAfterSeconds = 8f;
        private const float AutoHostTimeoutSeconds = 30f;

        private readonly GuestManager guests = new GuestManager();
        private readonly FrameStats frameStats = new FrameStats("Player 1");
        private readonly List<Process> stragglers = new List<Process>();
        private readonly List<string> sessionsToDelete = new List<string>();
        private float killStragglersAt;

        private IntPtr hwnd;
        private GameWindow.SavedState savedWindow;
        private FullScreenMode savedMode;
        private int savedWidth, savedHeight;
        private bool placed;
        private bool resolutionSynced;
        private float windowedRequestedAt;
        private float nextWindowCheck;
        private int misplacedLogs;
        private float nextPublish;
        private float hostAt = -1f;
        private float autoHostPendingUntil = -1f;
        private bool autoStartDone;
        private bool hosting;

        public string LastMessage { get; private set; } = "";
        public IReadOnlyList<GuestManager.Guest> Guests => guests.Guests;
        public bool Hosting => hosting;
        /// <summary>This window's frame rate during a session, e.g. "60 fps" (empty until measured).</summary>
        public string FpsText => frameStats.FpsText;
        public bool GuestsGone => stragglers.Count == 0 || GuestManager.AllExited(stragglers);

        public HostSession()
        {
            SessionEvents.ServerStarted += OnServerStarted;
            SessionEvents.ServerStopped += OnServerStopped;
            SessionEvents.HostStartFailed += OnHostStartFailed;
            SessionEvents.MainMenuStarted += OnMainMenuStarted;
            guests.GuestExited += DropPlayerConnection;
        }

        public static bool InMainMenu =>
            SingletonBehaviour<MainMenu>.HasInstance && BNetworkManager.singleton != null && !NetworkServer.active && !NetworkClient.active;

        public bool CanStart(out string reason)
        {
            reason = null;
            if (SessionInfo.Active) reason = SessionInfo.Stopping ? "Split-screen is still stopping." : "Split-screen is already running.";
            else if (!InMainMenu) reason = "Go to the main menu first (split-screen starts its own local game).";
            else if (LoadingScreen.IsVisible) reason = "Wait for the loading screen to finish.";
            return reason == null;
        }

        public void Start(SessionPlan plan)
        {
            if (!CanStart(out var reason))
            {
                LastMessage = reason;
                return;
            }
            Plugin.Cfg.Reload(); // edits made in r2modman while the game ran (the other windows read the file themselves)

            hwnd = GameWindow.FindOwnWindow();
            var area = PickScreenArea();
            var rects = Layout.Compute(plan.Players, area, Plugin.Cfg.TwoPlayers.Value, Plugin.Cfg.ThreePlayers.Value, out var unused);
            ushort port = GameAccess.FindFreeUdpPort(Plugin.Cfg.Port.Value);
            string sessionId = $"{Process.GetCurrentProcess().Id}-{DateTime.UtcNow.Ticks:x}";

            savedMode = Screen.fullScreenMode;
            savedWidth = Screen.width;
            savedHeight = Screen.height;
            savedWindow = GameWindow.Save(hwnd);
            DisplayRecovery.Remember(savedWidth, savedHeight, savedMode);

            StartHostPatch.CancelNext = false;
            SessionInfo.BeginHost(plan.Players, port, rects[0], plan.Pads[0], plan.Player1KeyboardMouse, sessionId);
            Plugin.Log.LogInfo($"Starting split-screen: {SessionInfo.Describe()}");
            GameAccess.ConfigureKcp(BNetworkManager.singleton, port);
            Publish();
            WindowPerformance.Begin(plan.Players, isHost: true);
            frameStats.Reset();

            // Leave fullscreen once; UpdateWindow takes the window over when Unity has finished switching.
            Screen.SetResolution(rects[0].Width, rects[0].Height, FullScreenMode.Windowed);
            windowedRequestedAt = Time.unscaledTime;
            placed = false;
            resolutionSynced = false;
            misplacedLogs = 0;

            InputIsolation.Apply();
            if (SessionInfo.UsesKeyboardMouse && Cursor.lockState == CursorLockMode.None) Cursor.lockState = CursorLockMode.Confined;
            if (!unused.IsEmpty) FillerWindow.Show(unused, Plugin.Cfg.AlwaysOnTop.Value);

            for (int p = 2; p <= plan.Players; p++)
                guests.Add(p, rects[p - 1], plan.Pads[p - 1], keyboardMouse: false);

            hostAt = Plugin.Cfg.AutoHost.Value ? Time.unscaledTime + 1.5f : -1f;
            LastMessage = Plugin.Cfg.AutoHost.Value
                ? "Starting... the other windows join automatically once they have loaded."
                : "Host a game from the menu; the other windows join automatically.";
        }

        public void Stop()
        {
            if (!SessionInfo.IsHost || SessionInfo.Stopping) return;
            Plugin.Log.LogInfo("Stopping split-screen.");
            SessionChannel.WriteHost(SessionInfo.SessionId, hosting: false, ended: true, SessionInfo.Port);
            stragglers.AddRange(guests.StopAll());
            killStragglersAt = Time.unscaledTime + KillStragglersAfterSeconds;
            sessionsToDelete.Add(SessionInfo.SessionId);
            hostAt = -1f;

            // Auto-host may be mid-fade (MainMenu.StartHost is async): make sure it doesn't go on to open a Steam lobby.
            if (autoHostPendingUntil > Time.unscaledTime && !NetworkServer.active) StartHostPatch.CancelNext = true;
            autoHostPendingUntil = -1f;

            FillerWindow.Hide();
            InputIsolation.Restore();
            RestoreWindow();
            WindowPerformance.End();

            if (NetworkServer.active || NetworkClient.active)
            {
                // Keep the split-screen names/ids valid until this local game ends.
                SessionInfo.Stopping = true;
                LastMessage = "Split-screen stopped. Leave to the main menu to play online again.";
            }
            else
            {
                Finish();
            }
        }

        private void Finish()
        {
            SessionInfo.EndHost();
            PopupCanvasScalePatch.RemoveAddedScaler();
            if (Cursor.lockState == CursorLockMode.Confined) Cursor.lockState = CursorLockMode.None;
            hosting = false;
            LastMessage = "Split-screen stopped.";
            DisplayRecovery.Forget();
        }

        public void Update()
        {
            UpdateStragglers();

            if (!SessionInfo.IsHost) return;
            // The log summary counts play only (hosting, not stopping); the panel's frame rate counts every frame.
            frameStats.Tick(summarize: hosting && !SessionInfo.Stopping);

            if (SessionInfo.Stopping)
            {
                if (!NetworkServer.active && !NetworkClient.active) Finish();
                return;
            }

            UpdateWindow();
            WindowPerformance.Update();
            guests.Update(Plugin.Cfg.RelaunchCrashedGuests.Value);

            if (Time.unscaledTime >= nextPublish) Publish();

            if (hostAt > 0f && Time.unscaledTime >= hostAt)
            {
                hostAt = -1f;
                if (InMainMenu)
                {
                    autoHostPendingUntil = Time.unscaledTime + AutoHostTimeoutSeconds;
                    SingletonBehaviour<MainMenu>.Instance.StartHost();
                }
            }
        }

        /// <summary>Republished every second so a write lost to a file-sharing conflict heals itself.</summary>
        private void Publish()
        {
            nextPublish = Time.unscaledTime + 1f;
            SessionChannel.WriteHost(SessionInfo.SessionId, hosting, ended: false, SessionInfo.Port);
        }

        private void UpdateStragglers()
        {
            if (stragglers.Count > 0)
            {
                if (GuestsGone || Time.unscaledTime >= killStragglersAt) GuestManager.KillAndDispose(stragglers);
                else return;
            }
            // Only remove a session's folder once its windows are gone (they read the 'ended' flag from it).
            if (sessionsToDelete.Count > 0)
            {
                foreach (var id in sessionsToDelete) SessionChannel.Delete(id);
                sessionsToDelete.Clear();
            }
        }

        /// <summary>When P1 quits: wait (briefly) for the other windows to close, then make sure this window is the last word.</summary>
        public void FinishQuit()
        {
            GuestManager.KillAndDispose(stragglers);
            foreach (var id in sessionsToDelete) SessionChannel.Delete(id);
            sessionsToDelete.Clear();
            if (savedWidth > 0 && savedHeight > 0) Screen.SetResolution(savedWidth, savedHeight, savedMode);
            DisplayRecovery.Forget();
            WindowPerformance.End();
        }

        private void UpdateWindow()
        {
            if (hwnd == IntPtr.Zero) hwnd = GameWindow.FindOwnWindow();
            if (hwnd == IntPtr.Zero) return;
            var rect = SessionInfo.Rect;
            float now = Time.unscaledTime;

            if (!placed)
            {
                // Unity leaves fullscreen over several frames; taking the window over earlier would be undone.
                if (Screen.fullScreenMode != FullScreenMode.Windowed && now - windowedRequestedAt < 3f) return;
                placed = true;
                WindowPin.Pin(hwnd, rect);
                GameWindow.ApplyBorderless(hwnd, rect, Plugin.Cfg.AlwaysOnTop.Value, noActivate: false);
                GameWindow.SetTitle(hwnd, "Super Battle Golf - Player 1");
                nextWindowCheck = now + 1f;
                return;
            }

            if (now < nextWindowCheck) return;
            nextWindowCheck = now + 1f;

            if (Screen.fullScreenMode != FullScreenMode.Windowed)
            {
                // Shouldn't happen (Alt+Enter is blocked), but if something went fullscreen, ask again - rarely.
                if (now - windowedRequestedAt > 5f)
                {
                    windowedRequestedAt = now;
                    Screen.SetResolution(rect.Width, rect.Height, FullScreenMode.Windowed);
                }
                return;
            }
            if (!GameWindow.IsPlaced(hwnd, rect))
            {
                if (misplacedLogs++ < 5) Plugin.Log.LogInfo($"Player 1 window left its tile, putting it back: {GameWindow.Describe(hwnd, rect)}");
                GameWindow.ApplyBorderless(hwnd, rect, Plugin.Cfg.AlwaysOnTop.Value, noActivate: false);
            }

            // Unity may still be rendering at the size it chose for its own (framed) window; tell it the tile size
            // once. The pin keeps the window itself where it belongs while Unity applies this.
            if (!resolutionSynced)
            {
                resolutionSynced = true;
                Plugin.Log.LogInfo($"Player 1 {GameWindow.Describe(hwnd, rect)}");
                if (Screen.width != rect.Width || Screen.height != rect.Height)
                    Screen.SetResolution(rect.Width, rect.Height, FullScreenMode.Windowed);
            }
        }

        private void RestoreWindow()
        {
            if (hwnd == IntPtr.Zero) hwnd = GameWindow.FindOwnWindow();
            WindowPin.Release();
            GameWindow.Restore(hwnd, savedWindow);
            GameWindow.SetTitle(hwnd, "Super Battle Golf");
            if (savedWidth > 0 && savedHeight > 0) Screen.SetResolution(savedWidth, savedHeight, savedMode);
        }

        private PixelRect PickScreenArea()
        {
            GameWindow.MonitorInfo monitor;
            var monitors = GameWindow.GetMonitors();
            int choice = Plugin.Cfg.Monitor.Value;
            if (choice >= 1 && choice <= monitors.Count) monitor = monitors[choice - 1];
            else if (!GameWindow.TryGetMonitorForWindow(hwnd, out monitor))
                monitor = monitors.Count > 0 ? monitors[0] : new GameWindow.MonitorInfo { Bounds = new PixelRect(0, 0, Display.main.systemWidth, Display.main.systemHeight) };
            var area = Plugin.Cfg.CoverTaskbar.Value ? monitor.Bounds : monitor.WorkArea;
            return area.IsEmpty ? monitor.Bounds : area;
        }

        /// <summary>A guest window died: drop its player now instead of waiting out the network timeout.</summary>
        private static void DropPlayerConnection(int player, bool willRelaunch)
        {
            var manager = BNetworkManager.singleton;
            if (!NetworkServer.active || manager == null) return;

            // In a team match the game ends the course, or takes the player off their team after 20 s, as soon as they
            // are marked disconnected. If the window is coming back, keep the dead connection: the relaunched window's
            // hello swaps it out in one step, and the network timeout still removes it if the window never returns.
            if (willRelaunch && MatchSetupMenu.CurrentGameMode == GameMode.Teams && !SingletonBehaviour<DrivingRangeManager>.HasInstance)
                return;
            foreach (var pair in new List<KeyValuePair<ulong, int>>(manager.connectionIdPerPlayerGuid))
            {
                if (!NameService.TryGetPlayerNumber(pair.Key, out int n) || n != player) continue;
                if (!NetworkServer.connections.TryGetValue(pair.Value, out var conn) || conn == NetworkServer.localConnection) continue;
                try
                {
                    Plugin.Log.LogInfo($"Player {player}'s window closed; removing its player.");
                    conn.Disconnect();
                }
                catch (Exception e)
                {
                    Plugin.Log.LogWarning($"Could not remove player {player}: {e.Message}");
                }
            }
        }

        private void OnServerStarted()
        {
            autoHostPendingUntil = -1f;
            if (SessionInfo.Stopping) return;
            hosting = true;
            Publish();
            LastMessage = "Hosting. The other windows are joining.";
        }

        private void OnServerStopped()
        {
            hosting = false;
            if (SessionInfo.Stopping) return;
            Publish();
            LastMessage = "Back in the menu. Host a game and the other windows will join.";
        }

        private void OnHostStartFailed(string reason)
        {
            autoHostPendingUntil = -1f;
            if (!SessionInfo.IsHost || SessionInfo.Stopping) return;
            LastMessage = $"Couldn't host the local game: {reason}. Host again from the menu.";
            SplitScreenController.Instance?.OpenPanel();
        }

        private void OnMainMenuStarted()
        {
            DisplayRecovery.RestoreAfterCrash();
            // Only the first main menu after launch counts, even if AutoStart was off then: the config is re-read during
            // a run, and switching it on must not start split-screen at some later return to the menu (e.g. right
            // after stopping it).
            if (autoStartDone || SessionInfo.Active) return;
            autoStartDone = true;
            Plugin.Cfg.Reload(); // an edit saved while the game was loading
            if (Plugin.Cfg.AutoStart.Value) SplitScreenController.Instance?.StartAfterMenuSettles();
        }

        /// <summary>Default controller assignment: the keyboard player takes no controller unless there are enough for everyone.</summary>
        public static SessionPlan AutoPlan(int players, bool player1KeyboardMouse)
        {
            var plan = new SessionPlan { Players = Mathf.Clamp(players, 2, SessionInfo.MaxPlayers), Player1KeyboardMouse = player1KeyboardMouse };
            var pads = GamepadRegistry.GetPads();
            bool p1Pad = !player1KeyboardMouse || (Plugin.Cfg.Player1AlsoGetsController.Value && pads.Count >= plan.Players);
            int next = 0;
            for (int p = 1; p <= plan.Players; p++)
            {
                bool wants = p > 1 || p1Pad;
                plan.Pads[p - 1] = wants && next < pads.Count ? pads[next++].Key : "";
            }
            return plan;
        }

        /// <summary>
        /// Called when the app wants to quit: put the window back first so Unity saves normal window settings, and end
        /// the other windows right away. They save nothing, and one that is still loading couldn't react to a polite
        /// close anyway (player 1 would just sit there waiting for it).
        /// </summary>
        public void OnQuitRequested()
        {
            if (SessionInfo.IsHost && !SessionInfo.Stopping) Stop();
            GuestManager.KillAndDispose(stragglers);
        }
    }

    /// <summary>
    /// If player 1's game dies mid-session, Unity's saved window settings can be left at the tile size. Remember the
    /// original display mode while a session runs and put it back on the next start.
    /// </summary>
    internal static class DisplayRecovery
    {
        private static string FilePath => Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "SbgSplitScreen"), "restore-display.txt");

        public static void Remember(int width, int height, FullScreenMode mode)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, $"{Process.GetCurrentProcess().Id}|{width}|{height}|{(int)mode}");
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Could not write display recovery file: {e.Message}");
            }
        }

        public static void Forget()
        {
            try
            {
                if (File.Exists(FilePath)) File.Delete(FilePath);
            }
            catch (Exception)
            {
                // Harmless; it only restores the display mode you already have.
            }
        }

        public static void RestoreAfterCrash()
        {
            try
            {
                if (SessionInfo.Active || !File.Exists(FilePath)) return;
                var parts = File.ReadAllText(FilePath).Split('|');
                Forget();
                if (parts.Length < 4 || !int.TryParse(parts[0], out var pid) || pid == Process.GetCurrentProcess().Id) return;
                if (!int.TryParse(parts[1], out var w) || !int.TryParse(parts[2], out var h) || !int.TryParse(parts[3], out var m)) return;
                if (w <= 0 || h <= 0 || !Enum.IsDefined(typeof(FullScreenMode), m)) return;
                Plugin.Log.LogInfo($"The last split-screen session didn't end cleanly; restoring {w}x{h} {(FullScreenMode)m}.");
                Screen.SetResolution(w, h, (FullScreenMode)m);
            }
            catch (Exception e)
            {
                Plugin.Log.LogDebug($"Display recovery failed: {e.Message}");
            }
        }
    }
}
