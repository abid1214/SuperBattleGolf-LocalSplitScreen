using System;
using System.Diagnostics;
using Mirror;
using SbgSplitScreen.Devices;
using SbgSplitScreen.Game;
using SbgSplitScreen.Platform;
using SbgSplitScreen.UI;
using Steamworks;
using UnityEngine;

namespace SbgSplitScreen.Session
{
    /// <summary>A guest window's side of the session: place the window, keep input to its own controller, join player 1.</summary>
    internal sealed class GuestSession
    {
        private enum NetState { WaitingForMenu, WaitingForHost, Connecting, InGame }

        private const string HostAddress = "127.0.0.1";
        private const float RetryDelay = 3f;
        private const float StartClientTimeout = 25f;

        private NetState state = NetState.WaitingForMenu;
        private float menuReadySince = -1f;
        private float nextAttemptAt;
        private float attemptStartedAt;
        private bool clientStarted;
        private bool hostHosting;
        private bool channelSeen;
        private float nextChannelPoll;
        private float nextStatusPublish;
        private string channelStatus = "loading";
        private bool exiting;

        private readonly Process hostProcess;
        private readonly FrameStats frameStats = new FrameStats($"Player {SessionInfo.PlayerNumber}");
        private IntPtr hwnd;
        private bool windowInitialized;
        private bool placed;
        private bool resolutionSynced;
        private float windowedRequestedAt;
        private float nextWindowCheck;
        private int misplacedLogs;
        private float nextFocusCheck;
        private float inGameSince = -1f;

        public GuestSession()
        {
            SessionEvents.ClientStarted += () => clientStarted = true;
            SessionEvents.ClientConnected += OnClientConnected;
            SessionEvents.ClientStopped += OnClientStopped;
            SessionChannel.WriteGuest(SessionInfo.SessionId, SessionInfo.PlayerNumber, channelStatus);
            Plugin.Log.LogInfo($"Guest window started: {SessionInfo.Describe()}");

            // Hold player 1's process open: an open handle can't be confused with a later process that reuses its id.
            try
            {
                hostProcess = SessionInfo.HostProcessId > 0 ? Process.GetProcessById(SessionInfo.HostProcessId) : null;
                if (hostProcess != null && StartedAfterUs(hostProcess))
                {
                    // Player 1 died while this window was loading and Windows gave its id to a newer program.
                    hostProcess.Dispose();
                    hostProcess = null;
                    throw new InvalidOperationException("player 1's process id now belongs to another program");
                }
            }
            catch (Exception)
            {
                Plugin.Log.LogWarning("Player 1's game isn't running; closing.");
                HardExit();
            }

            // The window already exists by now: stop it taking (or keeping) player 1's keyboard as early as possible.
            hwnd = GameWindow.FindOwnWindow();
            if (hwnd != IntPtr.Zero)
            {
                GameWindow.SetNoActivate(hwnd, !SessionInfo.UsesKeyboardMouse);
                HandFocusBack();
            }
        }

        public string Status { get; private set; } = "Loading...";
        /// <summary>This window's frame rate, e.g. "57 fps" (empty until measured).</summary>
        public string FpsText => frameStats.FpsText;

        public void Update()
        {
            UpdateWindow();
            // The log summary counts play only (in player 1's game); the panel's frame rate counts every frame.
            frameStats.Tick(summarize: state == NetState.InGame);
            GuestRendering.UpdateFrameRate();
            WindowPerformance.Update();

            if (!InputIsolation.Applied)
            {
                if (global::InputManager.Controls != null) InputIsolation.Apply();
            }
            else
            {
                InputIsolation.EnsureBackgroundInput();
            }

            if (WatchHost()) return;
            UpdateNetwork();

            if (Time.unscaledTime >= nextStatusPublish)
            {
                // Republish so a status write lost to a file-sharing conflict heals itself.
                nextStatusPublish = Time.unscaledTime + 2f;
                // Player 1's panel shows this text as it is (it is the only reader).
                string fps = frameStats.FpsText;
                SessionChannel.WriteGuest(SessionInfo.SessionId, SessionInfo.PlayerNumber,
                    fps.Length > 0 ? $"{channelStatus}, {fps}" : channelStatus);
            }
        }

        // ---------------------------------------------------------------- window

        private void UpdateWindow()
        {
            if (hwnd == IntPtr.Zero)
            {
                hwnd = GameWindow.FindOwnWindow();
                if (hwnd == IntPtr.Zero) return;
            }
            if (!windowInitialized)
            {
                windowInitialized = true;
                GameWindow.SetTitle(hwnd, $"Super Battle Golf - Player {SessionInfo.PlayerNumber}");
            }

            float now = Time.unscaledTime;
            if (now >= nextFocusCheck)
            {
                nextFocusCheck = now + 0.25f;
                HandFocusBack();
            }

            var rect = SessionInfo.Rect;
            if (rect.IsEmpty) return;
            bool noActivate = !SessionInfo.UsesKeyboardMouse;

            if (!placed)
            {
                // Guests start as borderless windows of the right size, so they can be taken over straight away.
                placed = true;
                WindowPin.Pin(hwnd, rect);
                GameWindow.ApplyBorderless(hwnd, rect, Plugin.Cfg.AlwaysOnTop.Value, noActivate);
                nextWindowCheck = now + 1f;
                return;
            }

            if (now < nextWindowCheck) return;
            nextWindowCheck = now + 1f;

            if (Screen.fullScreenMode != FullScreenMode.Windowed)
            {
                if (now - windowedRequestedAt > 5f)
                {
                    windowedRequestedAt = now;
                    Screen.SetResolution(rect.Width, rect.Height, FullScreenMode.Windowed);
                }
                return;
            }
            if (!GameWindow.IsPlaced(hwnd, rect))
            {
                if (misplacedLogs++ < 5) Plugin.Log.LogInfo($"Player {SessionInfo.PlayerNumber} window left its tile, putting it back: {GameWindow.Describe(hwnd, rect)}");
                GameWindow.ApplyBorderless(hwnd, rect, Plugin.Cfg.AlwaysOnTop.Value, noActivate);
            }
            if (!resolutionSynced)
            {
                resolutionSynced = true;
                Plugin.Log.LogInfo($"Player {SessionInfo.PlayerNumber} {GameWindow.Describe(hwnd, rect)}");
                if (Screen.width != rect.Width || Screen.height != rect.Height)
                    Screen.SetResolution(rect.Width, rect.Height, FullScreenMode.Windowed);
            }
        }

        /// <summary>If this (controller-only) window has the keyboard focus, give it back to player 1.</summary>
        private void HandFocusBack()
        {
            if (SessionInfo.UsesKeyboardMouse || !GameWindow.IsForeground(hwnd)) return;
            var host = GameWindow.FindMainWindow(SessionInfo.HostProcessId);
            if (host != IntPtr.Zero) GameWindow.Focus(host);
        }

        // ---------------------------------------------------------------- host watchdog

        /// <summary>Returns true while this window is shutting down.</summary>
        private bool WatchHost()
        {
            if (exiting) return true;
            if (Time.unscaledTime < nextChannelPoll) return false;
            nextChannelPoll = Time.unscaledTime + 0.5f;

            bool hostAlive = IsHostAlive();
            bool folderExists = SessionChannel.Exists(SessionInfo.SessionId);
            if (folderExists) channelSeen = true;
            bool hasState = SessionChannel.TryReadHost(SessionInfo.SessionId, out var host);
            // Player 1 removes the session folder only after ending the session.
            bool ended = (hasState && host.Ended) || (channelSeen && !folderExists);
            if (!hostAlive || ended)
            {
                Plugin.Log.LogInfo(hostAlive ? "Player 1 ended split-screen; closing." : "Player 1's game closed; closing.");
                HardExit();
                return true;
            }
            if (hasState)
            {
                hostHosting = host.Hosting;
                if (host.Port != 0 && host.Port != SessionInfo.Port) SessionInfo.SetPort(host.Port); // player 1 moved port
            }
            return false;
        }

        /// <summary>Player 1 started this window, so a genuine player 1 is always older. If the times can't be read, trust the id.</summary>
        private static bool StartedAfterUs(Process candidate)
        {
            try
            {
                return candidate.StartTime > Process.GetCurrentProcess().StartTime;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private bool IsHostAlive()
        {
            if (hostProcess == null) return SessionInfo.HostProcessId <= 0;
            try
            {
                return !hostProcess.HasExited;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Guests save nothing, so they leave without Unity's normal shutdown. That shutdown would write this window's
        /// tile size into the window settings all copies of the game share (which player 1's next launch would read).
        /// </summary>
        public void HardExit()
        {
            if (exiting) return;
            exiting = true;
            try
            {
                if (NetworkClient.active && NetworkManager.singleton != null) NetworkManager.singleton.StopClient();
            }
            catch (Exception)
            {
                // Player 1 notices the dropped connection anyway.
            }
            try
            {
                SteamClient.Shutdown();
            }
            catch (Exception)
            {
                // Steam cleans up after dead processes.
            }
            Process.GetCurrentProcess().Kill();
        }

        // ---------------------------------------------------------------- joining player 1

        private void UpdateNetwork()
        {
            float now = Time.unscaledTime;
            switch (state)
            {
                case NetState.WaitingForMenu:
                    if (!MenuIsIdle())
                    {
                        menuReadySince = -1f;
                        SetStatus("Loading...", "loading");
                        return;
                    }
                    if (menuReadySince < 0f) menuReadySince = now;
                    LockMenu();
                    if (now - menuReadySince >= 1f) state = NetState.WaitingForHost;
                    break;

                case NetState.WaitingForHost:
                    if (!MenuIsIdle())
                    {
                        state = NetState.WaitingForMenu;
                        return;
                    }
                    LockMenu();
                    if (!hostHosting)
                    {
                        SetStatus("Waiting for player 1 to start a game...", "waiting");
                        return;
                    }
                    if (now < nextAttemptAt) return;
                    Connect();
                    break;

                case NetState.Connecting:
                    SetStatus("Joining player 1's game...", "joining");
                    if (!clientStarted && now - attemptStartedAt > StartClientTimeout)
                    {
                        Plugin.Log.LogWarning("Connection attempt never started; retrying.");
                        FullScreenMessage.Hide();
                        Retry();
                    }
                    break;

                case NetState.InGame:
                    SetStatus("In game", "in game");
                    break;
            }
        }

        private static bool MenuIsIdle() =>
            SingletonBehaviour<MainMenu>.HasInstance && BNetworkManager.singleton != null && GameSettings.All != null &&
            SteamClient.IsValid && !LoadingScreen.IsFadingScreenIn && !LoadingScreen.IsFadingScreenOut &&
            !NetworkClient.active && !NetworkServer.active && !BNetworkManager.IsChangingScene;

        private void Connect()
        {
            // Clear leftovers such as "Connection failed" or "Host left the lobby" so they don't block the menu.
            if (FullScreenMessage.IsDisplayingAnyMessage) FullScreenMessage.Hide();
            GameAccess.ConfigureKcp(BNetworkManager.singleton, SessionInfo.Port);
            clientStarted = false;
            attemptStartedAt = Time.unscaledTime;
            state = NetState.Connecting;
            Plugin.Log.LogInfo($"Joining player 1 at {HostAddress}:{SessionInfo.Port}.");
            BNetworkManager.ConnectKcp(HostAddress);
        }

        private void Retry()
        {
            state = NetState.WaitingForMenu;
            menuReadySince = -1f;
            nextAttemptAt = Time.unscaledTime + RetryDelay;
        }

        private void OnClientConnected()
        {
            state = NetState.InGame;
            inGameSince = Time.unscaledTime;
            Plugin.Log.LogInfo("Joined player 1's game.");
        }

        private void OnClientStopped()
        {
            if (state == NetState.InGame) Plugin.Log.LogInfo("Left player 1's game; will rejoin when it is hosting again.");
            Retry();
        }

        /// <summary>Guests wait in the main menu; don't let their controller wander into the lobby browser and friends.</summary>
        private static void LockMenu()
        {
            if (!global::InputManager.CurrentModeMask.HasMode(InputMode.ForceDisabled))
                global::InputManager.EnableMode(InputMode.ForceDisabled);
        }

        private void SetStatus(string text, string status)
        {
            if (Status == text) return;
            Status = text;
            channelStatus = status;
            nextStatusPublish = 0f; // publish now
        }

        // ---------------------------------------------------------------- overlay

        private float nextControllerText;
        private string controllerText = "";
        private bool controllerOk;

        public void OnGUI()
        {
            bool inGame = state == NetState.InGame;
            if (Event.current.type == EventType.Layout && Time.unscaledTime >= nextControllerText)
            {
                // Probing an empty XInput slot is slow; refresh the description about once a second.
                nextControllerText = Time.unscaledTime + 1f;
                controllerText = DescribeController(out controllerOk);
            }
            if (inGame && Time.unscaledTime - inGameSince > 6f && controllerOk) return;

            if (inGame)
            {
                Overlay.Banner($"Player {SessionInfo.PlayerNumber}  -  {controllerText}", small: true);
                return;
            }
            Overlay.FullPanel($"Player {SessionInfo.PlayerNumber}", controllerText, Status);
        }

        private static string DescribeController(out bool ok)
        {
            ok = true;
            if (GamepadRegistry.IsXInputSlotKey(SessionInfo.GamepadKey, out int slot))
            {
                if (XInputBridge.ControllerConnected || XInput.IsConnected(slot)) return $"Xbox-style controller {slot + 1}";
                ok = false;
                return $"Controller {slot + 1} is not connected - plug it in";
            }
            if (!string.IsNullOrEmpty(SessionInfo.GamepadKey))
            {
                var device = GamepadRegistry.FindNativePad(SessionInfo.GamepadKey);
                ok = device != null && device.enabled;
                if (device == null) return "Controller not found - plug it in";
                return device.enabled ? device.displayName : device.displayName + " (not responding)";
            }
            ok = false;
            return "No controller assigned (choose one in player 1's F8 panel)";
        }
    }
}
