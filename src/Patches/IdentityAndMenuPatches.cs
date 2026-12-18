using HarmonyLib;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;
using Steamworks;

namespace SbgSplitScreen.Patches
{
    /// <summary>
    /// Every name in the game (name tags, scoreboard, menus, chat, feed) comes from this one method, which normally
    /// asks Steam about the player id. Split-screen ids aren't Steam ids, so name them here: same answer in every window.
    /// </summary>
    [HarmonyPatch(typeof(CourseManager), nameof(CourseManager.GetPlayerName), typeof(ulong))]
    internal static class PlayerNamePatch
    {
        private static bool Prefix(ulong guid, ref string __result)
        {
            if (!SessionInfo.Active || !NameService.TryGetName(guid, out var name)) return true;
            __result = name;
            return false;
        }
    }

    /// <summary>Show your own Steam avatar for every local player instead of looking up made-up Steam ids.</summary>
    [HarmonyPatch(typeof(PlayerIconManager), "GetPlayerIconInternal")]
    internal static class PlayerIconPatch
    {
        private static void Prefix(ref ulong __0)
        {
            if (!SessionInfo.Active || !NameService.IsSplitGuid(__0)) return;
            try
            {
                if (SteamClient.IsValid) __0 = SteamClient.SteamId.Value;
            }
            catch (System.Exception)
            {
                // Leave the id alone; the game falls back to its default icon.
            }
        }
    }

    /// <summary>
    /// Without a Steam lobby the game logs a "host is suspicious" warning (with stack trace) on every score change
    /// for every player. Treat local split-screen players as lobby members to keep logs quiet and frames smooth.
    /// </summary>
    [HarmonyPatch(typeof(BNetworkManager), nameof(BNetworkManager.TryGetPlayerInLobby))]
    internal static class LobbyMembershipPatch
    {
        private static void Postfix(ulong __0, ref Friend __1, ref bool __result)
        {
            if (__result || !SessionInfo.Active || !NameService.IsSplitGuid(__0)) return;
            try
            {
                if (!SteamClient.IsValid) return;
                __1 = new Friend(SteamClient.SteamId);
                __result = true;
            }
            catch (System.Exception)
            {
                // Keep the original answer.
            }
        }
    }

    /// <summary>Guests skip the intro (it locks input for several seconds); everyone reports the menu is up.</summary>
    [HarmonyPatch(typeof(MainMenu), "Start")]
    internal static class MainMenuStartPatch
    {
        private static void Prefix()
        {
            if (SessionInfo.IsGuest) GameAccess.SkipMainMenuIntro();
        }

        private static void Postfix() => SessionEvents.RaiseMainMenuStarted();
    }

    /// <summary>Guests never host (a second server on the same port would break that window's networking).</summary>
    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.StartHost))]
    internal static class GuestHostBlockPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>A guest pressing Y in the menu would open a browser and steal focus from player 1.</summary>
    [HarmonyPatch(typeof(MainMenu), nameof(MainMenu.OpenDiscord))]
    internal static class GuestDiscordBlockPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>Guests skip the message-of-the-day popup (and the settings save it triggers).</summary>
    [HarmonyPatch(typeof(MessageOfTheDay), nameof(MessageOfTheDay.Initialize))]
    internal static class GuestMessageOfTheDayPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }
}
