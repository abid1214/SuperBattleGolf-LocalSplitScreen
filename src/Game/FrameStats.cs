using UnityEngine;

namespace SbgSplitScreen.Game
{
    /// <summary>
    /// Frame-rate meter for one window: a short average for the panel and the on-screen counter, and a summary of each
    /// minute of play in the log (average, share of late frames, slowest frame) to compare settings with.
    /// </summary>
    internal sealed class FrameStats
    {
        private const float ShortWindow = 2f;
        private const float LogWindow = 60f;
        private const float SettleSeconds = 5f;

        private readonly string who;
        private int frames;
        private float time;
        private int logFrames, logLate;
        private float logTime, logWorst;
        private float quietUntil;
        private float refreshHz;
        private float lateAfter;
        private int lateForVSync = -1, lateForCap;

        public FrameStats(string who)
        {
            this.who = who;
        }

        /// <summary>Frames per second over the last two seconds (0 until measured).</summary>
        public float Fps { get; private set; }

        public string FpsText => Fps > 0f ? $"{Fps:0} fps" : "";

        /// <param name="summarize">False outside play (starting up, joining, waiting in the menu): count the frame for
        /// the panel's frame rate only.</param>
        public void Tick(bool summarize = true)
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f) return;
            float now = Time.unscaledTime;
            if (refreshHz <= 0f)
            {
                // First frame (of a session): the window is still settling in, e.g. player 1 leaving fullscreen.
                refreshHz = Pacing.RefreshRate;
                quietUntil = now + SettleSeconds;
            }

            frames++;
            time += dt;
            if (time >= ShortWindow)
            {
                Fps = frames / time;
                frames = 0;
                time = 0f;
                refreshHz = Pacing.RefreshRate;
                lateForVSync = -1; // recompute with the new refresh rate
            }

            // The cut-off follows the frame-rate settings, which change with every load at the 'Half' frame rate.
            int vsync = QualitySettings.vSyncCount, cap = Application.targetFrameRate;
            if (vsync != lateForVSync || cap != lateForCap)
            {
                lateForVSync = vsync;
                lateForCap = cap;
                lateAfter = LateThreshold(vsync, cap, refreshHz);
            }

            // Loading screens and scene changes stall for up to a second at a time and say nothing about how smoothly
            // the game plays. Keep them, and the second after (Unity reports a stall on the frame that follows it),
            // out of the summary. Longer freezes than 5 s are something else (a breakpoint, a moved window).
            if (!summarize || Pacing.Loading)
            {
                if (now + 1f > quietUntil) quietUntil = now + 1f;
                return;
            }
            if (now < quietUntil || dt > 5f) return;

            logFrames++;
            logTime += dt;
            if (dt > logWorst) logWorst = dt;
            if (dt > lateAfter) logLate++;
            if (logTime >= LogWindow)
            {
                Plugin.Log.LogInfo($"{who}: {logFrames / logTime:0} fps over the last minute of play, {100f * logLate / logFrames:0}% of frames " +
                                   $"late (over {lateAfter * 1000f:0} ms), slowest {logWorst * 1000f:0} ms.");
                logFrames = logLate = 0;
                logTime = logWorst = 0f;
            }
        }

        public void Reset()
        {
            Fps = 0f;
            frames = logFrames = logLate = 0;
            time = logTime = logWorst = 0f;
            refreshHz = 0f;
            lateForVSync = -1;
        }

        /// <summary>
        /// When a frame counts as late. With vsync, a frame that misses its refresh is shown one refresh later, so the cut-off
        /// sits half a refresh after the target (25 ms at 60 fps, 42 ms at a steady 30 on 60 Hz). Without vsync, half a
        /// frame after the frame cap, or after the refresh rate if there's no cap or it is higher than the display can show.
        /// </summary>
        private static float LateThreshold(int vsync, int cap, float refreshHz)
        {
            if (vsync > 0) return (vsync + 0.5f) / refreshHz;
            float target = cap > 0 ? Mathf.Min(cap, refreshHz) : refreshHz;
            return 1.5f / target;
        }
    }

    /// <summary>Small facts about the display and the game's loading state, shared by the frame-rate code.</summary>
    internal static class Pacing
    {
        /// <summary>The display's refresh rate in Hz (60 if Windows doesn't say).</summary>
        public static float RefreshRate
        {
            get
            {
                double hz = Screen.currentResolution.refreshRateRatio.value;
                return hz > 1.0 ? (float)hz : 60f;
            }
        }

        /// <summary>A loading screen is up, fading, or a scene change is under way.</summary>
        public static bool Loading =>
            LoadingScreen.IsVisible || LoadingScreen.IsFadingScreenIn || LoadingScreen.IsFadingScreenOut || BNetworkManager.IsChangingScene;
    }
}
