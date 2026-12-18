using System;
using System.Collections;
using SbgSplitScreen.Devices;
using SbgSplitScreen.Game;
using SbgSplitScreen.Platform;
using SbgSplitScreen.Session;
using SbgSplitScreen.UI;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace SbgSplitScreen
{
    /// <summary>Persistent object that drives the host or guest session every frame.</summary>
    internal sealed class SplitScreenController : MonoBehaviour
    {
        public static SplitScreenController Instance { get; private set; }

        private HostSession host;
        private GuestSession guest;
        private Panel panel;
        private bool quitting;
        private float lastErrorLog;

        private void Awake()
        {
            Instance = this;
            if (SessionInfo.IsGuest)
            {
                guest = new GuestSession();
                // Guests leave without Unity's normal shutdown (see GuestSession.HardExit).
                Application.quitting += guest.HardExit;
            }
            else
            {
                host = new HostSession();
                panel = new Panel(host);
            }

            SessionEvents.GameInputReady += () =>
            {
                if (SessionInfo.Active) InputIsolation.Apply();
            };
            SceneManager.sceneLoaded += (scene, mode) => AudioPolicy.ApplyToGuest();
            Application.wantsToQuit += WantsToQuit;
            // Never leave our window hook installed while Unity tears the window down.
            Application.quitting += WindowPin.Release;
        }

        private void Update()
        {
            // Each part is isolated so one failing every frame can't starve the others (e.g. the host watchdog).
            if (guest != null) Run(guest.Update, "guest");
            if (host != null) Run(host.Update, "host");
            if (panel != null) Run(panel.Update, "panel");
        }

        private void OnGUI()
        {
            if (guest != null) Run(guest.OnGUI, "guest overlay");
            if (panel != null) Run(panel.OnGUI, "panel");
            if (SessionInfo.Active && Plugin.Cfg.ShowFrameRate.Value) Run(DrawFrameRate, "frame rate");
        }

        private void DrawFrameRate() => Overlay.Corner(guest != null ? guest.FpsText : host?.FpsText);

        private void Run(Action step, string name)
        {
            try
            {
                step();
            }
            catch (Exception e)
            {
                if (Time.unscaledTime - lastErrorLog > 5f)
                {
                    lastErrorLog = Time.unscaledTime;
                    Plugin.Log.LogError($"Split-screen {name} update failed: {e}");
                }
            }
        }

        public void OpenPanel() => panel?.Open();

        private void OnApplicationFocus(bool focus)
        {
            if (focus && panel != null) Run(panel.OnFocusRegained, "config refresh");
        }

        /// <summary>Player 1 quitting mid-session: close the other windows and restore this one first.</summary>
        private bool WantsToQuit()
        {
            if (host == null || !SessionInfo.IsHost || quitting) return true;
            quitting = true;
            host.OnQuitRequested();
            StartCoroutine(QuitAfterGuestsClose());
            return false;
        }

        /// <summary>Wait (briefly) for the other windows to close, so this window is the last to save Unity's window settings.</summary>
        private IEnumerator QuitAfterGuestsClose()
        {
            yield return null;
            float until = Time.realtimeSinceStartup + 6f;
            while (!host.GuestsGone && Time.realtimeSinceStartup < until)
                yield return new WaitForSecondsRealtime(0.1f);
            host.FinishQuit();
            yield return null;
            yield return null;
            yield return new WaitForSecondsRealtime(0.3f);
            Application.Quit();
        }

        /// <summary>AutoStart: wait until the main menu has settled, then start.</summary>
        public void StartAfterMenuSettles()
        {
            StartCoroutine(StartWhenReady());
        }

        private IEnumerator StartWhenReady()
        {
            float readySince = -1f;
            for (float waited = 0f; waited < 60f; waited += Time.unscaledDeltaTime)
            {
                // Started by hand in the meantime: that session wins, and this never fires later on its own.
                if (SessionInfo.Active) yield break;
                // Opening the panel means the player is setting things up themselves (e.g. picking controllers).
                if (panel.IsOpen)
                {
                    Plugin.Log.LogInfo("AutoStart: the F8 panel was opened, so starting is left to you.");
                    yield break;
                }
                bool ready = host.CanStart(out _) && !FullScreenMessage.IsDisplayingAnyMessage;
                if (!ready) readySince = -1f;
                else if (readySince < 0f) readySince = Time.unscaledTime;
                else if (Time.unscaledTime - readySince > 2f)
                {
                    // Use the settings as they are now (they may have been edited in r2modman while the game loaded).
                    Plugin.Cfg.Reload();
                    if (Plugin.Cfg.AutoStart.Value)
                        host.Start(HostSession.AutoPlan(Plugin.Cfg.Players.Value, Plugin.Cfg.Player1KeyboardMouse.Value));
                    yield break;
                }
                yield return null;
            }
            Plugin.Log.LogWarning("AutoStart gave up: the main menu wasn't ready within a minute (still loading, or a message was on screen).");
        }
    }
}
