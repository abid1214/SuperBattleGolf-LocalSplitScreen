using System.Collections.Generic;
using SbgSplitScreen.Devices;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SbgSplitScreen.UI
{
    /// <summary>Player 1's split-screen panel (F8 by default).</summary>
    internal sealed class Panel
    {
        private readonly HostSession host;
        private bool open;
        private bool cursorForced;
        private readonly List<InputDevice> hiddenFromGame = new List<InputDevice>();

        private int players;
        private bool player1KeyboardMouse;
        private SessionPlan plan;
        private List<GamepadRegistry.Pad> pads = new List<GamepadRegistry.Pad>();
        private float nextPadRefresh;
        private string padSignature = "";
        private readonly Dictionary<int, string> guestStatus = new Dictionary<int, string>();
        private float nextStatusRefresh;
        private bool wasActive;

        public Panel(HostSession host)
        {
            this.host = host;
            players = Mathf.Clamp(Plugin.Cfg.Players.Value, 2, SessionInfo.MaxPlayers);
            player1KeyboardMouse = Plugin.Cfg.Player1KeyboardMouse.Value;
        }

        public bool IsOpen => open;

        public void Toggle()
        {
            if (open) open = false;
            else Open();
        }

        public void Open()
        {
            if (open) return;
            open = true;
            nextPadRefresh = 0f;
            nextStatusRefresh = 0f;
            plan = null;
            if (!SessionInfo.Active) RefreshFromConfig();
        }

        /// <summary>
        /// Player 1's window came back to the front. Someone may have edited the config in r2modman meanwhile: pick it up
        /// (outside a session only; a running session keeps the settings it started with).
        /// </summary>
        public void OnFocusRegained()
        {
            if (SessionInfo.Active) return;
            if (open) RefreshFromConfig();
            else Plugin.Cfg.Reload(); // e.g. a new MenuKey works straight away
        }

        /// <summary>Re-reads the config file and the values the panel keeps its own copy of.</summary>
        private void RefreshFromConfig()
        {
            Plugin.Cfg.Reload();
            int count = Mathf.Clamp(Plugin.Cfg.Players.Value, 2, SessionInfo.MaxPlayers);
            bool kbm = Plugin.Cfg.Player1KeyboardMouse.Value;
            if (count == players && kbm == player1KeyboardMouse) return;
            players = count;
            player1KeyboardMouse = kbm;
            plan = null; // rebuilt for the new player count on the next update
            nextPadRefresh = 0f;
        }

        /// <summary>
        /// Writes one setting. The file is re-read first: BepInEx saves every setting it holds whenever one changes, so
        /// without this a click would write back old values over edits made in r2modman since the panel last read it.
        /// </summary>
        private static void Write<T>(BepInEx.Configuration.ConfigEntry<T> entry, T value)
        {
            Plugin.Cfg.Reload();
            entry.Value = value;
        }

        public void Update()
        {
            // A session ended with the panel still open: show the setup view with what the file says now.
            if (wasActive && !SessionInfo.Active && open)
            {
                RefreshFromConfig();
                plan = null;
            }
            wasActive = SessionInfo.Active;

            // Free the cursor while the panel is open, even mid-game.
            if (open != cursorForced)
            {
                CursorManager.SetCursorForceUnlocked(open);
                cursorForced = open;
            }
            HideKeyboardAndMouseFromGame(open);

            if (open && SessionInfo.Active && Time.unscaledTime >= nextStatusRefresh)
            {
                nextStatusRefresh = Time.unscaledTime + 0.5f;
                foreach (var g in host.Guests)
                    guestStatus[g.PlayerNumber] = SessionChannel.ReadGuest(SessionInfo.SessionId, g.PlayerNumber);
            }
            if (!open || SessionInfo.Active) return;
            if (Time.unscaledTime >= nextPadRefresh)
            {
                nextPadRefresh = Time.unscaledTime + 2f;
                pads = GamepadRegistry.GetPads();
                var signature = string.Join(",", pads.ConvertAll(p => p.Key).ToArray());
                if (plan == null || signature != padSignature)
                {
                    padSignature = signature;
                    plan = HostSession.AutoPlan(players, player1KeyboardMouse);
                }
            }
        }

        /// <summary>
        /// While the panel is open, clicks and mouse moves are meant for it, not the game (they'd swing the club or turn
        /// the camera). IMGUI reads Windows messages directly, so it keeps working with these devices disabled.
        /// </summary>
        private void HideKeyboardAndMouseFromGame(bool hide)
        {
            if (hide)
            {
                foreach (var device in new InputDevice[] { Mouse.current, Keyboard.current })
                {
                    if (device == null || !device.enabled) continue;
                    InputSystem.DisableDevice(device);
                    hiddenFromGame.Add(device);
                }
                return;
            }
            if (hiddenFromGame.Count == 0) return;
            foreach (var device in hiddenFromGame)
            {
                // Decide on whether isolation is in force (not on the session role): while split-screen is stopping
                // the role is still "host", but this window already owns all its devices again.
                if (device.added && !device.enabled && (!InputIsolation.Applied || InputIsolation.IsAllowed(device)))
                    InputSystem.EnableDevice(device);
            }
            hiddenFromGame.Clear();
        }

        public void OnGUI()
        {
            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == Plugin.Cfg.MenuKey.Value)
            {
                Toggle();
                e.Use();
            }
            if (!open) return;

            float s = Overlay.Scale;
            float w = 640 * s;
            var area = new Rect((Screen.width - w) / 2f, Mathf.Max(10f, Screen.height * 0.08f), w, Screen.height * 0.84f);
            GUILayout.BeginArea(area, Overlay.Box);
            GUILayout.Label("Split screen", Overlay.Title);
            GUILayout.Space(8 * s);
            if (SessionInfo.Active) DrawRunning(s);
            else DrawSetup(s);
            GUILayout.EndArea();
        }

        private void DrawSetup(float s)
        {
            if (plan == null)
            {
                GUILayout.Label("Looking for controllers...", Overlay.Body);
                return;
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Players", Overlay.Body, GUILayout.Width(160 * s));
            for (int n = 2; n <= SessionInfo.MaxPlayers; n++)
            {
                if (GUILayout.Toggle(players == n, n.ToString(), Overlay.Button) && players != n)
                {
                    players = n;
                    Write(Plugin.Cfg.Players, n);
                    plan = HostSession.AutoPlan(players, player1KeyboardMouse);
                }
            }
            GUILayout.EndHorizontal();

            if (players == 2) DrawChoice(s, "Layout", Plugin.Cfg.TwoPlayers, new[] { ("Side by side", TwoPlayerLayout.SideBySide), ("Top / bottom", TwoPlayerLayout.TopBottom) });
            if (players == 3) DrawChoice(s, "Layout", Plugin.Cfg.ThreePlayers, new[] { ("P1 on top", ThreePlayerLayout.WideTop), ("2x2 grid", ThreePlayerLayout.Grid) });

            bool kbm = GUILayout.Toggle(player1KeyboardMouse, " Player 1 uses keyboard and mouse", Overlay.Toggle);
            if (kbm != player1KeyboardMouse)
            {
                player1KeyboardMouse = kbm;
                Write(Plugin.Cfg.Player1KeyboardMouse, kbm);
                plan = HostSession.AutoPlan(players, player1KeyboardMouse);
            }

            // Players 2-4 read these when their windows start.
            GUILayout.Space(6 * s);
            GUILayout.Label("Players 2-4's windows", Overlay.Small);
            DrawChoice(s, "Graphics", Plugin.Cfg.GuestGraphics, new[]
            {
                ("Lowest", GuestGraphicsMode.Lowest), ("Low", GuestGraphicsMode.Low), ("Same as P1", GuestGraphicsMode.SameAsPlayer1),
            });
            int hz = Mathf.RoundToInt(Pacing.RefreshRate);
            DrawChoice(s, "Frame rate", Plugin.Cfg.GuestFrameRate, new[]
            {
                ($"Full ({hz} fps)", GuestFrameRateMode.Full), ($"Steady {hz / 2} fps", GuestFrameRateMode.Half),
            });

            GUILayout.Space(10 * s);
            GUILayout.Label(pads.Count == 0 ? "No controllers found. Connect Xbox-style controllers (XInput) and wait a moment."
                                            : $"Controllers found: {pads.Count}", Overlay.Small);

            bool everyoneHasInput = true;
            for (int p = 1; p <= players; p++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Player {p}", Overlay.Body, GUILayout.Width(120 * s));
                string key = plan.Pads[p - 1] ?? "";
                bool hasKeyboard = p == 1 && player1KeyboardMouse;
                string label = DescribeKey(key);
                if (hasKeyboard) label = string.IsNullOrEmpty(key) ? "Keyboard + mouse" : "Keyboard + mouse, " + label;
                if (!hasKeyboard && string.IsNullOrEmpty(key)) everyoneHasInput = false;
                if (GUILayout.Button("<", Overlay.Button, GUILayout.Width(44 * s))) Cycle(p, -1);
                GUILayout.Label(label, Overlay.Body);
                if (GUILayout.Button(">", Overlay.Button, GUILayout.Width(44 * s))) Cycle(p, +1);
                GUILayout.EndHorizontal();
            }

            if (!everyoneHasInput)
                GUILayout.Label("Some players have no controller. Connect more controllers, or they will only be able to watch.", Overlay.Small);

            GUILayout.Space(12 * s);
            bool canStart = host.CanStart(out var reason);
            GUI.enabled = canStart;
            if (GUILayout.Button("Start split-screen", Overlay.Button, GUILayout.Height(52 * s)))
            {
                host.Start(plan);
                open = false;
            }
            GUI.enabled = true;
            if (!canStart) GUILayout.Label(reason, Overlay.Small);
            if (!string.IsNullOrEmpty(host.LastMessage)) GUILayout.Label(host.LastMessage, Overlay.Small);

            GUILayout.FlexibleSpace();
            GUILayout.Label($"{Plugin.Cfg.MenuKey.Value} opens and closes this panel. Player 1 keeps the keyboard and mouse; " +
                            "keep the mouse in player 1's window.", Overlay.Small);
            if (GUILayout.Button("Close", Overlay.Button)) open = false;
        }

        private static void DrawChoice<T>(float s, string caption, BepInEx.Configuration.ConfigEntry<T> entry, (string label, T value)[] options)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(caption, Overlay.Body, GUILayout.Width(160 * s));
            foreach (var (label, value) in options)
            {
                bool selected = EqualityComparer<T>.Default.Equals(entry.Value, value);
                if (GUILayout.Toggle(selected, label, Overlay.Button) && !selected) Write(entry, value);
            }
            GUILayout.EndHorizontal();
        }

        private void DrawRunning(float s)
        {
            GUILayout.Label(SessionInfo.Stopping ? "Stopping..." : $"Running with {SessionInfo.PlayerCount} players.", Overlay.Body);
            string fps = host.FpsText.Length > 0 ? ", " + host.FpsText : "";
            GUILayout.Label(host.Hosting ? $"Player 1: hosting the game{fps}" : $"Player 1: in the menu (host a game to let the others join){fps}", Overlay.Small);
            foreach (var g in host.Guests)
            {
                guestStatus.TryGetValue(g.PlayerNumber, out var status);
                if (!g.Launched) status = g.LastError ?? "starting soon";
                else if (g.Process == null) status = g.LastError ?? "window closed";
                else if (string.IsNullOrEmpty(status)) status = "starting";
                GUILayout.Label($"Player {g.PlayerNumber}: {status}  ({DescribeKey(g.GamepadKey)})", Overlay.Small);
            }
            if (!string.IsNullOrEmpty(host.LastMessage)) GUILayout.Label(host.LastMessage, Overlay.Small);

            GUILayout.Space(12 * s);
            GUI.enabled = !SessionInfo.Stopping;
            if (GUILayout.Button("Stop split-screen (closes the other windows)", Overlay.Button, GUILayout.Height(52 * s)))
                host.Stop();
            GUI.enabled = true;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Close panel", Overlay.Button)) open = false;
        }

        private string DescribeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "no controller";
            foreach (var p in pads)
                if (p.Key == key) return p.DisplayName;
            return GamepadRegistry.IsXInputSlotKey(key, out int slot) ? $"Xbox-style controller {slot + 1}" : "controller";
        }

        /// <summary>Step this player's controller through "none" and every controller no one else has.</summary>
        private void Cycle(int player, int direction)
        {
            var options = new List<string> { "" };
            foreach (var p in pads) options.Add(p.Key);
            int index = Mathf.Max(0, options.IndexOf(plan.Pads[player - 1] ?? ""));
            for (int step = 0; step < options.Count; step++)
            {
                index = (index + direction + options.Count) % options.Count;
                string candidate = options[index];
                if (candidate.Length == 0 || !IsTakenByOther(candidate, player))
                {
                    plan.Pads[player - 1] = candidate;
                    return;
                }
            }
        }

        private bool IsTakenByOther(string key, int player)
        {
            for (int p = 1; p <= players; p++)
                if (p != player && plan.Pads[p - 1] == key) return true;
            return false;
        }
    }
}
