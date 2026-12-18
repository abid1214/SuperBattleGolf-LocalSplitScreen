using System;
using System.Collections.Generic;
using Mirror;
using SbgSplitScreen.Session;

namespace SbgSplitScreen.Net
{
    /// <summary>Sent by a guest right after connecting, before authentication, so the host knows which window it is.</summary>
    public struct SbgSplitScreenHello : NetworkMessage
    {
        public int playerNumber;
    }

    internal static class SplitHello
    {
        private static readonly Dictionary<int, int> PlayerByConnection = new Dictionary<int, int>();
        private static bool? usable;

        /// <summary>
        /// Mirror identifies messages by a 16-bit hash of the type name. If ours collided with one of the game's,
        /// the host would misread it, so both sides check once and skip the hello (falling back to join order).
        /// Host and guests run identical assemblies, so they always agree.
        /// </summary>
        public static bool Usable
        {
            get
            {
                if (usable == null)
                {
                    try
                    {
                        usable = !CollidesWithGameMessage();
                    }
                    catch (Exception e)
                    {
                        // Can't tell: stay safe on both sides (they run the same code, so they agree).
                        Plugin.Log.LogWarning($"Could not check the hello message id ({e.Message}); players will be numbered by join order.");
                        usable = false;
                    }
                }
                return usable.Value;
            }
        }

        public static void RegisterSerializers()
        {
            Writer<SbgSplitScreenHello>.write = (writer, msg) => writer.WriteInt(msg.playerNumber);
            Reader<SbgSplitScreenHello>.read = reader => new SbgSplitScreenHello { playerNumber = reader.ReadInt() };
        }

        /// <summary>Host: call before the server starts listening.</summary>
        public static void RegisterServerHandler()
        {
            PlayerByConnection.Clear();
            if (!Usable) return;
            NetworkServer.RegisterHandler<SbgSplitScreenHello>(OnHello, false);
        }

        private static void OnHello(NetworkConnectionToClient conn, SbgSplitScreenHello msg)
        {
            if (msg.playerNumber < 2 || msg.playerNumber > SessionInfo.MaxPlayers) return;
            PlayerByConnection[conn.connectionId] = msg.playerNumber;
            Plugin.Log.LogInfo($"Connection {conn.connectionId} is player {msg.playerNumber}.");
        }

        /// <summary>Guest: call when the client starts authenticating.</summary>
        public static void SendFromGuest()
        {
            if (!Usable || !NetworkClient.active) return;
            NetworkClient.Send(new SbgSplitScreenHello { playerNumber = SessionInfo.PlayerNumber });
        }

        public static int GetPlayerNumber(int connectionId) =>
            PlayerByConnection.TryGetValue(connectionId, out var n) ? n : 0;

        public static void Forget(int connectionId) => PlayerByConnection.Remove(connectionId);

        public static void Clear() => PlayerByConnection.Clear();

        private static bool CollidesWithGameMessage()
        {
            ushort ours = typeof(SbgSplitScreenHello).FullName.GetStableHashCode16();
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (System.Reflection.ReflectionTypeLoadException e)
                {
                    types = e.Types;
                }
                catch (Exception)
                {
                    continue;
                }
                foreach (var t in types)
                {
                    if (t == null || t == typeof(SbgSplitScreenHello) || !t.IsValueType) continue;
                    if (!typeof(NetworkMessage).IsAssignableFrom(t) || t.FullName == null) continue;
                    if (t.FullName.GetStableHashCode16() == ours)
                    {
                        Plugin.Log.LogWarning($"Split-screen hello message id collides with {t.FullName}; players will be numbered by join order.");
                        return true;
                    }
                }
            }
            return false;
        }
    }
}
