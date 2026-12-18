using System;
using BepInEx.Configuration;
using SbgSplitScreen.Session;
using UnityEngine;

namespace SbgSplitScreen
{
    public enum GuestAudioMode
    {
        /// <summary>Only player 1's window makes sound (no doubled sound effects or music).</summary>
        Muted,
        /// <summary>Players 2-4's windows also play game sound effects (from their own camera) and their personal announcer
        /// lines; music, ambience and shared announcer lines stay in player 1's window.</summary>
        SoundEffects,
        /// <summary>Every window plays everything.</summary>
        Everything,
    }

    public enum GuestGraphicsMode
    {
        /// <summary>Low, plus a lower render resolution, no decals (including the lightning-strike warning ring) and grass
        /// only close by (for weak PCs or 4 players).</summary>
        Lowest,
        /// <summary>Lighter textures, shadows, grass, lighting and effects in players 2-4's windows (recommended on laptops).</summary>
        Low,
        /// <summary>Use player 1's graphics settings everywhere.</summary>
        SameAsPlayer1,
    }

    public enum GuestFrameRateMode
    {
        /// <summary>Players 2-4 run at the display's refresh rate (60 fps on 60 Hz) whenever they can keep up.</summary>
        Full,
        /// <summary>Players 2-4 are locked to half the refresh rate (30 fps on 60 Hz): lower, but steady.</summary>
        Half,
    }

    internal sealed class ModConfig
    {
        private readonly ConfigFile file;

        public readonly ConfigEntry<KeyCode> MenuKey;
        public readonly ConfigEntry<int> Players;
        public readonly ConfigEntry<bool> AutoStart;
        public readonly ConfigEntry<bool> AutoHost;

        public readonly ConfigEntry<TwoPlayerLayout> TwoPlayers;
        public readonly ConfigEntry<ThreePlayerLayout> ThreePlayers;
        public readonly ConfigEntry<int> Monitor;
        public readonly ConfigEntry<bool> CoverTaskbar;
        public readonly ConfigEntry<bool> AlwaysOnTop;
        public readonly ConfigEntry<float> AspectFovCorrection;

        public readonly ConfigEntry<bool> Player1KeyboardMouse;
        public readonly ConfigEntry<bool> Player1AlsoGetsController;

        public readonly ConfigEntry<string> GuestNameFormat;
        public readonly ConfigEntry<GuestAudioMode> GuestAudio;
        public readonly ConfigEntry<GuestGraphicsMode> GuestGraphics;
        public readonly ConfigEntry<bool> RelaunchCrashedGuests;

        public readonly ConfigEntry<GuestFrameRateMode> GuestFrameRate;
        public readonly ConfigEntry<int> GuestWorkerThreads;
        public readonly ConfigEntry<int> Player1WorkerThreads;
        public readonly ConfigEntry<bool> ShowFrameRate;

        public readonly ConfigEntry<int> Port;

        public ModConfig(ConfigFile cfg)
        {
            file = cfg;
            MenuKey = cfg.Bind("General", "MenuKey", KeyCode.F8,
                "Opens the split-screen panel in player 1's window.");
            Players = cfg.Bind("General", "Players", 2,
                new ConfigDescription("Number of local players the panel starts with.", new AcceptableValueRange<int>(2, 4)));
            AutoStart = cfg.Bind("General", "AutoStart", false,
                "Start split-screen automatically (with the settings below) the first time the main menu appears.");
            AutoHost = cfg.Bind("General", "AutoHost", true,
                "After starting split-screen, immediately host a local game that the other windows join.");

            TwoPlayers = cfg.Bind("Layout", "TwoPlayerLayout", TwoPlayerLayout.SideBySide,
                "SideBySide = two tall views next to each other (recommended). TopBottom = one very wide view above the other.");
            ThreePlayers = cfg.Bind("Layout", "ThreePlayerLayout", ThreePlayerLayout.WideTop,
                "WideTop = player 1 gets the top half. Grid = 2x2 grid with the fourth quarter left black.");
            Monitor = cfg.Bind("Layout", "Monitor", 0,
                new ConfigDescription("0 = the monitor the game is on. 1, 2, ... = a specific monitor (1 is the primary).",
                    new AcceptableValueRange<int>(0, 8)));
            CoverTaskbar = cfg.Bind("Layout", "CoverTaskbar", true,
                "Use the whole monitor (true) or only the part not covered by the Windows taskbar (false).");
            AlwaysOnTop = cfg.Bind("Layout", "AlwaysOnTop", true,
                "Keep the split-screen windows above other windows (and the taskbar) while the session runs.");
            AspectFovCorrection = cfg.Bind("Layout", "AspectFovCorrection", 0.5f,
                new ConfigDescription("How much to correct the camera's field of view for very tall or very wide views. " +
                                      "0 = the game's normal behaviour, 1 = keep the same sideways view as a 16:9 screen.",
                    new AcceptableValueRange<float>(0f, 1f)));

            Player1KeyboardMouse = cfg.Bind("Input", "Player1UsesKeyboardMouse", true,
                "Player 1 plays with the keyboard and mouse. If false, every player uses a controller.");
            Player1AlsoGetsController = cfg.Bind("Input", "Player1AlsoGetsController", false,
                "When there are enough controllers for everyone, player 1 also gets one (in addition to keyboard and mouse).");

            GuestNameFormat = cfg.Bind("Guests", "NameFormat", "{name} (P{n})",
                "Display name for players 2-4. {name} = your Steam name, {n} = player number.");
            GuestAudio = cfg.Bind("Guests", "Audio", GuestAudioMode.Muted,
                "Muted = only player 1's window makes sound (recommended). SoundEffects = players 2-4's windows also play " +
                "sound effects (so effects are heard more than once) and their personal announcer lines, but no music. " +
                "Everything = every window plays everything.");
            GuestGraphics = cfg.Bind("Guests", "Graphics", GuestGraphicsMode.Low,
                "Graphics in players 2-4's windows. All windows share one graphics chip, so lighter guests also help player 1. " +
                "Low = lower-resolution textures and shadows, shadows and grass drawn less far, less grass, and no reflections, " +
                "anti-aliasing, headlight lighting or ambient particles (recommended on laptops). " +
                "Lowest = Low, plus 75% render resolution, grass only close by, and no decals: no scorch marks, and no " +
                "lightning-strike warning ring on the ground (the warning sparks still show). " +
                "SameAsPlayer1 = no change. Takes effect the next time the windows start.");
            RelaunchCrashedGuests = cfg.Bind("Guests", "RelaunchIfClosed", true,
                "If one of the other windows closes or crashes during a session, start it again.");

            GuestFrameRate = cfg.Bind("Performance", "GuestFrameRate", GuestFrameRateMode.Full,
                "Frame rate of players 2-4's windows, with any Graphics setting. Full = the display's refresh rate (60 fps on a " +
                "60 Hz screen) whenever they can keep up. Half = locked to half of it (30 fps on 60 Hz): lower, but steady, and " +
                "it leaves more power for the other windows. Try Half if their windows still stutter. Loading screens run at the " +
                "full rate. If the game's own settings have vsync off with a lower FPS limit, that limit is kept instead.");
            GuestWorkerThreads = cfg.Bind("Performance", "GuestWorkerThreads", 0,
                new ConfigDescription("Unity worker threads each of players 2-4's windows may use. 0 = automatic: the processor's " +
                                      "threads are shared out between the windows so they don't fight over it. A higher number " +
                                      "gives them more (up to the game's normal number).",
                    new AcceptableValueRange<int>(0, 64)));
            Player1WorkerThreads = cfg.Bind("Performance", "Player1WorkerThreads", 0,
                new ConfigDescription("Unity worker threads player 1's window may use during split-screen. 0 = automatic: half " +
                                      "of the processor's threads. A higher number gives player 1 more (up to the game's normal " +
                                      "number); outside split-screen it always has the normal number.",
                    new AcceptableValueRange<int>(0, 64)));
            ShowFrameRate = cfg.Bind("Performance", "ShowFrameRate", false,
                "Show each window's frame rate in its top-right corner during split-screen. (The F8 panel always shows them.)");

            Port = cfg.Bind("Network", "Port", 7787,
                new ConfigDescription("Local UDP port the windows use to talk to each other (only reachable from this PC). " +
                                      "If it is busy, the next free port is used.",
                    new AcceptableValueRange<int>(1024, 65000)));
        }

        /// <summary>
        /// Player 1, outside a session: re-read the file, to pick up edits made in r2modman's config editor while the game
        /// was running (BepInEx doesn't watch the file, and the next change from the panel would write the old values back).
        /// </summary>
        public void Reload()
        {
            try
            {
                file.Reload();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not re-read the config file: {e.Message}");
            }
        }

        public string GuestName(string steamName, int playerNumber)
        {
            var fmt = string.IsNullOrEmpty(GuestNameFormat.Value) ? "{name} (P{n})" : GuestNameFormat.Value;
            return fmt.Replace("{name}", string.IsNullOrEmpty(steamName) ? "Player" : steamName)
                      .Replace("{n}", playerNumber.ToString());
        }
    }
}
