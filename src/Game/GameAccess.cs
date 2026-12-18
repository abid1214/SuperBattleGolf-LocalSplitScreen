using System;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using HarmonyLib;
using kcp2k;
using Mirror;
using UnityEngine.InputSystem;

namespace SbgSplitScreen.Game
{
    /// <summary>Reflection access to the game's private members, resolved once.</summary>
    internal static class GameAccess
    {
        private static readonly MethodInfo SetTransportMethod =
            AccessTools.Method(typeof(BNetworkManager), "SetTransport", new[] { typeof(TransportType) });

        private static readonly MethodInfo ServerAcceptRequestMethod =
            AccessTools.Method(typeof(BClientAuthenticator), "ServerAcceptRequest", new[] { typeof(NetworkConnectionToClient) });

        private static readonly MethodInfo RefreshCurrentDeviceTypeMethod =
            AccessTools.Method(typeof(global::InputManager), "RefreshCurrentDeviceType", new[] { typeof(InputDevice), typeof(bool) });

        private static readonly FieldInfo KcpConfigField = AccessTools.Field(typeof(KcpTransport), "config");

        private static readonly FieldInfo ShowedMenuOnStartupField = AccessTools.Field(typeof(MainMenu), "showedMenuOnStartup");

        public const int SplitScreenKcpTimeoutMs = 45000;

        /// <summary>Switches the network manager between Steam and KCP. Only valid while no server/client is running.</summary>
        public static void SetTransport(BNetworkManager manager, TransportType type)
        {
            SetTransportMethod.Invoke(manager, new object[] { type });
        }

        /// <summary>Sets the KCP port and a long timeout (several game windows loading at once can stall for a while).</summary>
        public static void ConfigureKcp(BNetworkManager manager, ushort port)
        {
            if (manager == null) return;
            var kcp = manager.GetComponent<KcpTransport>();
            if (kcp == null) return;
            if (port != 0) kcp.Port = port;
            // The transport copies its Timeout into a shared config object in its own Awake; set both, in case that
            // Awake runs after ours.
            if (kcp.Timeout < SplitScreenKcpTimeoutMs) kcp.Timeout = SplitScreenKcpTimeoutMs;
            if (KcpConfigField?.GetValue(kcp) is KcpConfig config && config.Timeout < SplitScreenKcpTimeoutMs)
                config.Timeout = SplitScreenKcpTimeoutMs;
        }

        public static void ServerAcceptRequest(BClientAuthenticator authenticator, NetworkConnectionToClient connection)
        {
            ServerAcceptRequestMethod.Invoke(authenticator, new object[] { connection });
        }

        /// <summary>Makes the game's UI prompts and menu navigation follow <paramref name="device"/>.</summary>
        public static void RefreshCurrentDevice(InputDevice device)
        {
            if (device == null || global::InputManager.Controls == null) return;
            try
            {
                device.MakeCurrent();
                RefreshCurrentDeviceTypeMethod.Invoke(null, new object[] { device, true });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not switch the game's current input device: {e.Message}");
            }
        }

        public static void SkipMainMenuIntro()
        {
            ShowedMenuOnStartupField?.SetValue(null, true);
        }

        public static bool IsLoopback(string address)
        {
            return IPAddress.TryParse(address ?? "", out var ip) && IPAddress.IsLoopback(ip);
        }

        /// <summary>True if nothing on this PC is using the UDP port on the loopback address.</summary>
        public static bool IsUdpPortFree(ushort port)
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.ExclusiveAddressUse = true;
                    s.Bind(new IPEndPoint(IPAddress.Loopback, port));
                }
                return true;
            }
            catch (SocketException)
            {
                return false;
            }
        }

        public static ushort FindFreeUdpPort(int start)
        {
            for (int p = start; p < start + 200 && p <= 65000; p++)
                if (IsUdpPortFree((ushort)p)) return (ushort)p;
            return (ushort)start;
        }
    }
}
