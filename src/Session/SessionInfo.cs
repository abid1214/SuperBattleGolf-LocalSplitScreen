using System;
using System.Collections.Generic;
using SbgSplitScreen.Platform;

namespace SbgSplitScreen.Session
{
    public enum Role
    {
        /// <summary>Normal single-screen game; the mod stays out of the way.</summary>
        None,
        /// <summary>Player 1's instance: hosts the local match and owns the guest processes.</summary>
        Host,
        /// <summary>An extra instance spawned by the host for player 2-4.</summary>
        Guest,
    }

    /// <summary>Process-wide split-screen state. Guests get theirs from the command line; the host sets it when a session starts.</summary>
    internal static class SessionInfo
    {
        public const string ArgGuest = "--sbgss-guest";
        public const string ArgCount = "--sbgss-count";
        public const string ArgHostPid = "--sbgss-hostpid";
        public const string ArgPort = "--sbgss-port";
        public const string ArgRect = "--sbgss-rect";
        public const string ArgInput = "--sbgss-input";
        public const string ArgKeyboard = "--sbgss-kbm";
        public const string ArgSession = "--sbgss-session";
        public const string ArgPrefix = "--sbgss-";

        public const int MaxPlayers = 4;

        public static Role Role { get; private set; } = Role.None;

        /// <summary>True while this process takes part in a split-screen session (all patches key off this).</summary>
        public static bool Active => Role != Role.None;
        public static bool IsHost => Role == Role.Host;
        public static bool IsGuest => Role == Role.Guest;

        /// <summary>Host only: the user asked to stop; the role is cleared once networking has shut down.</summary>
        public static bool Stopping { get; set; }

        /// <summary>1-based player number of this instance (1 = host).</summary>
        public static int PlayerNumber { get; private set; } = 1;
        public static int PlayerCount { get; private set; } = 1;
        public static int HostProcessId { get; private set; }
        public static ushort Port { get; private set; }
        public static PixelRect Rect { get; set; }
        /// <summary>Key of the controller this instance listens to ("xi:N" for an XInput slot, "hid:..." for a native pad), or empty.</summary>
        public static string GamepadKey { get; private set; } = "";
        /// <summary>Whether this instance listens to the keyboard and mouse.</summary>
        public static bool UsesKeyboardMouse { get; private set; } = true;
        public static string SessionId { get; private set; } = "";

        /// <summary>Parses guest arguments. Returns true when this process is a guest.</summary>
        public static bool ParseCommandLine(string[] args)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith(ArgPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                map[args[i]] = i + 1 < args.Length ? args[i + 1] : "";
            }
            if (!map.TryGetValue(ArgGuest, out var num) || !int.TryParse(num, out var player) || player < 2 || player > MaxPlayers)
                return false;

            Role = Role.Guest;
            PlayerNumber = player;
            PlayerCount = map.TryGetValue(ArgCount, out var c) && int.TryParse(c, out var count) ? Math.Max(count, player) : player;
            HostProcessId = map.TryGetValue(ArgHostPid, out var p) && int.TryParse(p, out var pid) ? pid : 0;
            Port = map.TryGetValue(ArgPort, out var po) && ushort.TryParse(po, out var port) ? port : (ushort)0;
            if (map.TryGetValue(ArgRect, out var r) && PixelRect.TryParse(r, out var rect)) Rect = rect;
            GamepadKey = map.TryGetValue(ArgInput, out var input) && input != "none" ? input : "";
            UsesKeyboardMouse = map.TryGetValue(ArgKeyboard, out var kbm) && kbm == "1";
            SessionId = map.TryGetValue(ArgSession, out var s) ? s : "";
            return true;
        }

        public static void BeginHost(int playerCount, ushort port, PixelRect rect, string gamepadKey, bool keyboardMouse, string sessionId)
        {
            Role = Role.Host;
            Stopping = false;
            PlayerNumber = 1;
            PlayerCount = playerCount;
            HostProcessId = System.Diagnostics.Process.GetCurrentProcess().Id;
            Port = port;
            Rect = rect;
            GamepadKey = gamepadKey ?? "";
            UsesKeyboardMouse = keyboardMouse;
            SessionId = sessionId;
        }

        /// <summary>The host moved to another port (the first one became busy); guests follow it through the session channel.</summary>
        public static void SetPort(ushort port)
        {
            if (port != 0) Port = port;
        }

        public static void EndHost()
        {
            if (Role != Role.Host) return;
            Role = Role.None;
            Stopping = false;
            PlayerNumber = 1;
            PlayerCount = 1;
            GamepadKey = "";
            UsesKeyboardMouse = true;
        }

        public static string Describe() =>
            Active ? $"{Role} P{PlayerNumber}/{PlayerCount} port={Port} rect={Rect} pad='{GamepadKey}' kbm={UsesKeyboardMouse} session={SessionId}" : "inactive";
    }
}
