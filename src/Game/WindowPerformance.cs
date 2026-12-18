using System;
using SbgSplitScreen.Platform;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace SbgSplitScreen.Game
{
    /// <summary>
    /// Process-wide settings that let several copies of the game share one PC:
    /// <list type="bullet">
    /// <item>Windows treats a window that is visible but not focused as less important work (on hybrid Intel CPUs its
    /// threads drift to the efficiency cores). Every split-screen window opts out of that.</item>
    /// <item>Each copy of the game starts about one Unity worker thread per processor thread, so three windows run
    /// three times more workers than the processor has threads, and they all fight over it. Each window gets a share.</item>
    /// </list>
    /// Guests use this for their whole life; player 1 only while a session runs.
    /// </summary>
    internal static class WindowPerformance
    {
        private const float CheckInterval = 5f;

        private static bool active;
        private static int originalWorkers = -1;
        private static int targetWorkers = -1;
        private static bool qosRead;
        private static uint savedControl, savedState;
        private static float nextCheck;
        private static bool loggedDrift;

        /// <summary>Called by guests at startup and by player 1 when a session starts.</summary>
        public static void Begin(int players, bool isHost)
        {
            if (active) return;
            active = true;
            loggedDrift = false;

            if (isHost) qosRead = PowerThrottling.TryGet(out savedControl, out savedState);
            string qos = PowerThrottling.Disable();

            string workers;
            try
            {
                originalWorkers = JobsUtility.JobWorkerCount;
                int wanted = WorkersFor(players, isHost, JobsUtility.JobWorkerMaximumCount);
                if (wanted < originalWorkers)
                {
                    JobsUtility.JobWorkerCount = wanted;
                    targetWorkers = wanted;
                    workers = $"{wanted} of {originalWorkers} worker threads";
                }
                else
                {
                    targetWorkers = -1;
                    workers = $"all {originalWorkers} worker threads";
                }
            }
            catch (Exception e)
            {
                targetWorkers = -1;
                workers = $"worker threads unchanged ({e.Message})";
            }

            Plugin.Log.LogInfo($"Sharing the PC with the other windows: {workers}, Windows power throttling " +
                               (qos != null ? $"off ({qos})." : "unchanged (not supported here)."));
        }

        /// <summary>Unity could in principle reset the worker count; check now and then and set it again.</summary>
        public static void Update()
        {
            if (!active || targetWorkers < 0 || Time.unscaledTime < nextCheck) return;
            nextCheck = Time.unscaledTime + CheckInterval;
            try
            {
                if (JobsUtility.JobWorkerCount == targetWorkers) return;
                if (!loggedDrift)
                {
                    loggedDrift = true;
                    Plugin.Log.LogInfo($"Worker threads went back to {JobsUtility.JobWorkerCount}; setting {targetWorkers} again.");
                }
                JobsUtility.JobWorkerCount = targetWorkers;
            }
            catch (Exception)
            {
                targetWorkers = -1; // stop trying
            }
        }

        /// <summary>Player 1, when the session ends: give this window the whole PC back.</summary>
        public static void End()
        {
            if (!active) return;
            active = false;
            if (targetWorkers >= 0 && originalWorkers > 0)
            {
                try
                {
                    JobsUtility.JobWorkerCount = originalWorkers;
                }
                catch (Exception)
                {
                    // Out of range would mean Unity changed its pool; its own value stays.
                }
            }
            targetWorkers = -1;
            if (qosRead) PowerThrottling.Set(savedControl, savedState);
            else PowerThrottling.Set(0, 0);
        }

        /// <summary>
        /// Players 2-4 get an equal share of the processor's threads (one per window is left for its main thread). Player 1
        /// keeps at least half of them: its main thread is the busiest (it also runs the game server, at player 1's own
        /// graphics settings), and more workers mean it has to run fewer of its jobs itself. 12 threads, 3 players: 6, 3, 3.
        /// </summary>
        internal static int WorkersFor(int players, bool isHost, int max)
        {
            players = Mathf.Max(1, players);
            int threads = Mathf.Max(1, SystemInfo.processorCount);
            int share = Mathf.Max(2, (threads - players) / players);
            int configured = isHost ? Plugin.Cfg.Player1WorkerThreads.Value : Plugin.Cfg.GuestWorkerThreads.Value;
            int n = configured > 0 ? configured : isHost ? Mathf.Max(share + 1, threads / 2) : share;
            return Mathf.Clamp(n, 1, Mathf.Max(1, max));
        }
    }
}
