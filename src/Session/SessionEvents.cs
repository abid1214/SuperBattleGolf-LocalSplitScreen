using System;

namespace SbgSplitScreen.Session
{
    /// <summary>Game lifecycle moments, raised by the Harmony patches and consumed by the session logic.</summary>
    internal static class SessionEvents
    {
        /// <summary>The game created its input controls (GameManager.Awake).</summary>
        public static event Action GameInputReady;
        /// <summary>MainMenu.Start ran (first launch or after returning to the menu).</summary>
        public static event Action MainMenuStarted;
        /// <summary>Host: the server finished starting and accepts players.</summary>
        public static event Action ServerStarted;
        /// <summary>Host: the server stopped.</summary>
        public static event Action ServerStopped;
        /// <summary>Host: starting the local game threw (the message is the reason).</summary>
        public static event Action<string> HostStartFailed;
        /// <summary>Guest: StartClient actually ran (after the game's loading-screen fade).</summary>
        public static event Action ClientStarted;
        /// <summary>Guest: authenticated and in the game.</summary>
        public static event Action ClientConnected;
        /// <summary>Guest: the client stopped (failed to connect, kicked, host left...).</summary>
        public static event Action ClientStopped;

        public static void RaiseGameInputReady() => Raise(GameInputReady, nameof(GameInputReady));
        public static void RaiseMainMenuStarted() => Raise(MainMenuStarted, nameof(MainMenuStarted));
        public static void RaiseServerStarted() => Raise(ServerStarted, nameof(ServerStarted));
        public static void RaiseServerStopped() => Raise(ServerStopped, nameof(ServerStopped));
        public static void RaiseClientStarted() => Raise(ClientStarted, nameof(ClientStarted));

        public static void RaiseHostStartFailed(string reason)
        {
            var handler = HostStartFailed;
            if (handler == null) return;
            try
            {
                handler(reason);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError($"Split-screen handler for {nameof(HostStartFailed)} failed: {e}");
            }
        }
        public static void RaiseClientConnected() => Raise(ClientConnected, nameof(ClientConnected));
        public static void RaiseClientStopped() => Raise(ClientStopped, nameof(ClientStopped));

        private static void Raise(Action handler, string name)
        {
            if (handler == null) return;
            try
            {
                handler();
            }
            catch (Exception e)
            {
                // Never let our bookkeeping break the game method we were called from.
                Plugin.Log.LogError($"Split-screen handler for {name} failed: {e}");
            }
        }
    }
}
