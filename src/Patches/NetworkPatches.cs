using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using kcp2k;
using Mirror;
using SbgSplitScreen.Game;
using SbgSplitScreen.Net;
using SbgSplitScreen.Session;
using UnityEngine;

namespace SbgSplitScreen.Patches
{
    /// <summary>
    /// Every host start during a split-screen session switches the game to its built-in KCP transport on the
    /// session's local port. (Steam networking can't connect an account to itself, and all windows share yours.)
    /// </summary>
    [HarmonyPatch(typeof(NetworkManager), nameof(NetworkManager.StartHost))]
    internal static class StartHostPatch
    {
        private static float cancelUntil = -1f;

        /// <summary>
        /// Set when split-screen was stopped while an automatic host start was still fading in: the next host start
        /// (that one, within a few seconds) is cancelled. It expires so it can never block a later, unrelated host.
        /// </summary>
        public static bool CancelNext
        {
            get => cancelUntil > Time.unscaledTime;
            set => cancelUntil = value ? Time.unscaledTime + 15f : -1f;
        }

        private static void Prefix(NetworkManager __instance)
        {
            if (!(__instance is BNetworkManager manager)) return;
            if (CancelNext)
            {
                CancelNext = false;
                // MainMenu.StartHost catches this and hides its loading screen; no Steam lobby gets opened.
                throw new OperationCanceledException("[Split screen] Stopped before the local game started.");
            }
            if (SessionInfo.IsGuest)
                throw new InvalidOperationException("[Split screen] Only player 1's window can host a game.");
            if (!SessionInfo.IsHost || SessionInfo.Stopping || NetworkServer.active || NetworkClient.active) return;

            // A failed bind inside Mirror leaves the network manager half-started, so make sure the port is free first.
            // If another program took it, move to a free one; guests pick the new port up from the session channel.
            if (!GameAccess.IsUdpPortFree(SessionInfo.Port))
            {
                ushort port = GameAccess.FindFreeUdpPort(SessionInfo.Port + 1);
                if (!GameAccess.IsUdpPortFree(port))
                    throw new InvalidOperationException($"[Split screen] no free UDP port near {SessionInfo.Port}");
                Plugin.Log.LogWarning($"UDP port {SessionInfo.Port} is in use; using {port} instead.");
                SessionInfo.SetPort(port);
            }

            GameAccess.ConfigureKcp(manager, SessionInfo.Port);
            GameAccess.SetTransport(manager, TransportType.Kcp);
            Plugin.Log.LogInfo($"Hosting the split-screen game on 127.0.0.1:{SessionInfo.Port}.");
        }

        private static Exception Finalizer(NetworkManager __instance, Exception __exception)
        {
            if (__exception != null && __instance is BNetworkManager && SessionInfo.IsHost && !(__exception is OperationCanceledException))
                SessionEvents.RaiseHostStartFailed(__exception.Message.Replace("[Split screen] ", ""));
            return __exception;
        }
    }

    /// <summary>The game recreates its network manager on every return to the main menu; re-apply port and timeout.</summary>
    [HarmonyPatch(typeof(BNetworkManager), "Awake")]
    internal static class NetworkManagerAwakePatch
    {
        private static void Postfix(BNetworkManager __instance)
        {
            if (SessionInfo.Active) GameAccess.ConfigureKcp(__instance, SessionInfo.Port);
        }
    }

    /// <summary>
    /// Bind the split-screen server to 127.0.0.1 only: no Windows Firewall prompt (which would steal focus), and
    /// nobody on the network can join. The stock code binds every interface over IPv6 dual-stack.
    /// </summary>
    [HarmonyPatch(typeof(KcpServer), nameof(KcpServer.Start))]
    internal static class KcpServerLoopbackPatch
    {
        private const int SioUdpConnReset = -1744830452;

        private static readonly FieldInfo SocketField = AccessTools.Field(typeof(KcpServer), "socket");
        private static readonly FieldInfo ConfigField = AccessTools.Field(typeof(KcpServer), "config");
        private static readonly FieldInfo NewClientEndPointField = AccessTools.Field(typeof(KcpServer), "newClientEP");

        private static bool Prefix(KcpServer __instance, ushort port)
        {
            if (!SessionInfo.IsHost || SocketField == null || ConfigField == null || NewClientEndPointField == null) return true;
            if (SocketField.GetValue(__instance) != null) return true;

            var config = (KcpConfig)ConfigField.GetValue(__instance);
            var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            try
            {
                socket.IOControl(SioUdpConnReset, new byte[1], null);
            }
            catch (Exception)
            {
                // Not fatal: only affects ICMP noise handling.
            }
            try
            {
                socket.Bind(new IPEndPoint(IPAddress.Loopback, port));
                socket.Blocking = false;
                Common.ConfigureSocketBuffers(socket, config.RecvBufferSize, config.SendBufferSize);
            }
            catch (Exception)
            {
                socket.Dispose();
                throw;
            }

            SocketField.SetValue(__instance, socket);
            // The receive endpoint must match the socket's address family (the stock one is IPv6).
            NewClientEndPointField.SetValue(__instance, new IPEndPoint(IPAddress.Any, 0));
            return false;
        }
    }

    /// <summary>Player 1 accepts its own guest windows without a password, lobby-size or Steam online checks.</summary>
    [HarmonyPatch]
    internal static class LoopbackAuthenticationPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(BClientAuthenticator), "OnServerAuthenticationRequestMessage");

        private static bool Prefix(BClientAuthenticator __instance, NetworkConnectionToClient __0)
        {
            if (!SessionInfo.IsHost || __0 == null || !GameAccess.IsLoopback(__0.address)) return true;
            GameAccess.ServerAcceptRequest(__instance, __0);
            return false;
        }
    }

    /// <summary>Tell local guests no password is needed, even if player 1's saved lobby settings have one.</summary>
    [HarmonyPatch]
    internal static class LoopbackPasswordPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.Method(typeof(BClientAuthenticator), "OnServerIsPasswordRequiredRequestMessage");

        private static void Prefix(NetworkConnectionToClient __0, out string __state)
        {
            __state = null;
            if (!SessionInfo.IsHost || __0 == null || !GameAccess.IsLoopback(__0.address)) return;
            __state = BClientAuthenticator.serverPassword;
            BClientAuthenticator.serverPassword = string.Empty;
        }

        private static void Finalizer(string __state)
        {
            if (__state != null) BClientAuthenticator.serverPassword = __state;
        }
    }

    /// <summary>Host: start listening for guests' hello messages (runs inside SetupServer, before Listen).</summary>
    [HarmonyPatch(typeof(BClientAuthenticator), nameof(BClientAuthenticator.OnStartServer))]
    internal static class HelloServerRegistrationPatch
    {
        private static void Postfix()
        {
            if (SessionInfo.IsHost) SplitHello.RegisterServerHandler();
        }
    }

    /// <summary>Guest: say which player this window is, ahead of the game's own authentication messages.</summary>
    [HarmonyPatch(typeof(BClientAuthenticator), nameof(BClientAuthenticator.OnClientAuthenticate))]
    internal static class HelloClientSendPatch
    {
        private static void Prefix()
        {
            if (SessionInfo.IsGuest && !NetworkServer.active) SplitHello.SendFromGuest();
        }
    }

    /// <summary>
    /// Stable player ids: player 1 = 1, player n = n. The stock KCP scheme uses an endpoint hash that changes on
    /// every reconnect (so a reconnecting window would lose its score) and that can't be mapped to a name.
    /// </summary>
    [HarmonyPatch(typeof(BNetworkManager), "ServerGetPlayerGuid")]
    internal static class PlayerGuidPatch
    {
        private static bool Prefix(BNetworkManager __instance, NetworkConnectionToClient connection, ref ulong __result)
        {
            if (!SessionInfo.IsHost || connection == null || !(__instance.transport is KcpTransport)) return true;

            if (__instance.playerGuidPerConnectionId.TryGetValue(connection.connectionId, out var known))
            {
                __result = known;
                return false;
            }
            if (connection == NetworkServer.localConnection)
            {
                __result = 1;
                return false;
            }

            int player = SplitHello.GetPlayerNumber(connection.connectionId);
            if (player >= 2) DropStaleConnection(__instance, player, connection);
            if (player < 2) player = LowestFreePlayer(__instance);
            __result = FreeGuidFor(__instance, player, connection.connectionId);
            return false;
        }

        /// <summary>
        /// A re-launched guest window replaces one that crashed, whose old connection still holds the player's id until
        /// it times out. Dropping it here lets the player keep their score. This runs inside OnServerConnect, after the
        /// newcomer was accepted, so the "player left" broadcast it causes reaches an authenticated client.
        /// </summary>
        private static void DropStaleConnection(BNetworkManager manager, int player, NetworkConnectionToClient newcomer)
        {
            if (!manager.connectionIdPerPlayerGuid.TryGetValue((ulong)player, out var holderId) || holderId == newcomer.connectionId)
                return;
            if (!NetworkServer.connections.TryGetValue(holderId, out var stale) || stale == NetworkServer.localConnection)
                return;
            try
            {
                Plugin.Log.LogInfo($"Player {player} reconnected; dropping its old connection {holderId}.");
                stale.Disconnect();
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not drop player {player}'s old connection: {e.Message}");
            }
        }

        private static int LowestFreePlayer(BNetworkManager manager)
        {
            for (int n = 2; n <= SessionInfo.MaxPlayers; n++)
                if (!manager.connectionIdPerPlayerGuid.ContainsKey((ulong)n)) return n;
            return SessionInfo.MaxPlayers;
        }

        /// <summary>Guid n, or n + 100k if a dropped connection still holds it (the game throws on duplicate guids).</summary>
        private static ulong FreeGuidFor(BNetworkManager manager, int player, int connectionId)
        {
            for (ulong k = 0; k <= 16; k++)
            {
                ulong guid = (ulong)player + NameService.FallbackStride * k;
                if (!manager.connectionIdPerPlayerGuid.TryGetValue(guid, out var holder) || holder == connectionId)
                    return guid;
            }
            return (ulong)(uint)connectionId + 1000;
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnStartServer))]
    internal static class ServerStartedPatch
    {
        private static void Postfix()
        {
            if (SessionInfo.IsHost) SessionEvents.RaiseServerStarted();
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnStopServer))]
    internal static class ServerStoppedPatch
    {
        private static void Postfix()
        {
            SplitHello.Clear();
            if (SessionInfo.IsHost) SessionEvents.RaiseServerStopped();
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnServerDisconnect))]
    internal static class ServerDisconnectPatch
    {
        private static void Postfix(NetworkConnectionToClient connection)
        {
            if (connection != null) SplitHello.Forget(connection.connectionId);
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnStartClient))]
    internal static class ClientStartedPatch
    {
        private static void Postfix()
        {
            if (SessionInfo.IsGuest && !NetworkServer.active) SessionEvents.RaiseClientStarted();
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnClientConnect))]
    internal static class ClientConnectedPatch
    {
        private static void Postfix()
        {
            if (SessionInfo.IsGuest && !NetworkServer.active) SessionEvents.RaiseClientConnected();
        }
    }

    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnStopClient))]
    internal static class ClientStoppedPatch
    {
        private static void Postfix()
        {
            if (SessionInfo.IsGuest && !NetworkServer.active) SessionEvents.RaiseClientStopped();
        }
    }

    /// <summary>
    /// Guests would disconnect themselves after 10 s without a pong, and pongs pause whenever any window is loading a
    /// scene (slow with several game windows). The transport's own (raised) timeout still catches a dead host.
    /// </summary>
    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.OnBUpdate))]
    internal static class GuestPongTimeoutPatch
    {
        private static bool Prefix() => !(SessionInfo.IsGuest && !NetworkServer.active);
    }

    /// <summary>
    /// A hole starts once every player has loaded in, or 10 s after the first. With several game windows loading at
    /// once, a slower window often misses that and tees off late. Give the slower windows a little longer to arrive so
    /// everyone tees off together, but always hand out tees before any waiting player hits the game's own 20 s limit
    /// (after which it would make that player spectate). Anyone later still joins through the game's late-join path.
    /// </summary>
    [HarmonyPatch(typeof(CourseManager), nameof(CourseManager.OnBUpdate))]
    internal static class HoleStartWaitPatch
    {
        private const double ReserveBeforeOldestWaitedSeconds = 15.0; // game drops a waiting player at 20 s
        private const double GameWindowSeconds = 10.0;

        private static readonly FieldInfo TimestampField = AccessTools.Field(typeof(CourseManager), "matchInitializationTimestamp");
        private static readonly FieldInfo ReservedField = AccessTools.Field(typeof(CourseManager), "reservedTeeingSpotsForInitialPlayers");
        private static readonly FieldInfo AwaitingField = AccessTools.Field(typeof(CourseManager), "initialPlayersInMatchAwaitingSpawningConnectionIds");
        private static readonly FieldInfo ParticipantsField = AccessTools.Field(typeof(CourseManager), "initialPlayersInMatchParticipantConnectionIds");

        private static readonly Dictionary<int, double> AwaitingSince = new Dictionary<int, double>();
        private static CourseManager current;

        private static bool Prepare() =>
            TimestampField != null && ReservedField != null && AwaitingField != null && ParticipantsField != null;

        private static void Prefix(CourseManager __instance)
        {
            if (!SessionInfo.IsHost || !NetworkServer.active) return;
            if (CourseManager.MatchState != MatchState.Initializing || SingletonBehaviour<DrivingRangeManager>.HasInstance) return;

            double now = Time.timeAsDouble;
            if (current != __instance)
            {
                current = __instance;
                AwaitingSince.Clear();
            }

            // Tees are reserved once; after that, waiting longer only delays the hole.
            if ((bool)ReservedField.GetValue(__instance)) return;
            if (!(AwaitingField.GetValue(__instance) is List<int> awaiting) ||
                !(ParticipantsField.GetValue(__instance) is HashSet<int> participants))
                return;
            if (awaiting.Count == 0 || awaiting.Count >= participants.Count) return; // nobody to protect / game reserves now

            double oldest = now;
            foreach (int id in awaiting)
            {
                if (!AwaitingSince.TryGetValue(id, out var since)) AwaitingSince[id] = since = now;
                if (since < oldest) oldest = since;
            }

            if (now - oldest >= ReserveBeforeOldestWaitedSeconds)
                TimestampField.SetValue(__instance, now - GameWindowSeconds - 1.0); // game's own check reserves this frame
            else
                TimestampField.SetValue(__instance, now); // keep the game's 10 s window open a little longer
        }
    }
}
