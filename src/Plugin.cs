using System;
using System.Linq;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using SbgSplitScreen.Game;
using SbgSplitScreen.Net;
using SbgSplitScreen.Session;
using UnityEngine;

namespace SbgSplitScreen
{
    [BepInPlugin(Guid, Name, Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.splitscreen.superbattlegolf";
        public const string Name = "Super Battle Golf Split Screen";
        public const string Version = "1.1.0";

        internal static ManualLogSource Log;
        internal static ModConfig Cfg;

        private void Awake()
        {
            Log = Logger;

            // Guests learn their role from the command line player 1 launched them with.
            bool guest = SessionInfo.ParseCommandLine(Environment.GetCommandLineArgs());
            if (guest)
            {
                // All windows share one config file; only player 1's window may write it.
                Config.SaveOnConfigSet = false;
                Application.runInBackground = true;
            }
            Cfg = new ModConfig(Config);
            // A guest window is part of the session from its first frame, loading included.
            if (guest)
            {
                try
                {
                    WindowPerformance.Begin(SessionInfo.PlayerCount, isHost: false);
                }
                catch (Exception e)
                {
                    Log.LogWarning($"Could not tune this window for sharing the PC: {e.Message}");
                }
            }

            try
            {
                SplitHello.RegisterSerializers();
            }
            catch (Exception e)
            {
                Log.LogError($"Could not register the split-screen network message: {e}");
            }
            ApplyPatches();

            var go = new GameObject("SbgSplitScreen");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<SplitScreenController>();

            Log.LogInfo(guest
                ? $"{Name} {Version}: this window is player {SessionInfo.PlayerNumber}."
                : $"{Name} {Version} loaded. Press {Cfg.MenuKey.Value} in the main menu to start split-screen.");
        }

        /// <summary>
        /// Each patch class is applied on its own, so a game update that breaks one (a renamed method, or even a
        /// renamed type in its attribute) doesn't take out the rest of the mod.
        /// </summary>
        private void ApplyPatches()
        {
            var harmony = new Harmony(Guid);
            Type[] types;
            try
            {
                types = typeof(Plugin).Assembly.GetTypes();
            }
            catch (ReflectionTypeLoadException e)
            {
                types = e.Types.Where(t => t != null).ToArray();
            }

            int ok = 0, failed = 0;
            foreach (var type in types)
            {
                if (type.Namespace != "SbgSplitScreen.Patches") continue;
                try
                {
                    if (type.GetCustomAttributes(typeof(HarmonyPatch), false).Length == 0) continue;
                    harmony.CreateClassProcessor(type).Patch();
                    ok++;
                }
                catch (Exception e)
                {
                    failed++;
                    Log.LogError($"Patch {type.Name} could not be applied (the game may have been updated): {e.InnerException?.Message ?? e.Message}");
                }
            }
            Log.LogInfo($"Applied {ok} patch groups" + (failed > 0 ? $", {failed} failed." : "."));
        }
    }
}
