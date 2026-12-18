using Steamworks;

namespace SbgSplitScreen.Session
{
    /// <summary>
    /// Player identity in a split-screen session. The host hands out deterministic player guids
    /// (player n gets guid n; if that guid is still held by a dropped connection, n + 100k), so every
    /// window can work out names locally from the guid alone, the way the game already does.
    /// </summary>
    internal static class NameService
    {
        public const ulong FallbackStride = 100;
        private const ulong MaxSplitGuid = FallbackStride * 16 + SessionInfo.MaxPlayers;

        private static string steamName;

        public static bool TryGetPlayerNumber(ulong guid, out int playerNumber)
        {
            playerNumber = 0;
            if (guid == 0 || guid > MaxSplitGuid) return false;
            ulong n = guid % FallbackStride;
            if (n < 1 || n > SessionInfo.MaxPlayers) return false;
            playerNumber = (int)n;
            return true;
        }

        public static bool IsSplitGuid(ulong guid) => TryGetPlayerNumber(guid, out _);

        public static string SteamName
        {
            get
            {
                if (string.IsNullOrEmpty(steamName))
                {
                    try
                    {
                        if (SteamClient.IsValid) steamName = SteamClient.Name;
                    }
                    catch (System.Exception)
                    {
                        // Steam not ready yet; fall through to the placeholder.
                    }
                }
                return string.IsNullOrEmpty(steamName) ? "Player" : steamName;
            }
        }

        public static string NameFor(int playerNumber) =>
            playerNumber <= 1 ? SteamName : Plugin.Cfg.GuestName(SteamName, playerNumber);

        public static bool TryGetName(ulong guid, out string name)
        {
            name = null;
            if (!TryGetPlayerNumber(guid, out int n)) return false;
            name = NameFor(n);
            return true;
        }
    }
}
