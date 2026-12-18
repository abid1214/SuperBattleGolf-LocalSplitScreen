using System;
using System.IO;
using System.Reflection;
using System.Text;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using SbgSplitScreen.Session;
using Steamworks;
using UnityEngine;

// Every guest window runs on your Steam account and your save files. Only player 1 may write them;
// otherwise the windows overwrite each other (settings, controls, credits, cosmetics, achievements).
namespace SbgSplitScreen.Patches
{
    [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.SaveWithoutApplying))]
    internal static class GuestNoSettingsSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.ApplyAndSave))]
    internal static class GuestNoApplyAndSavePatch
    {
        private static bool Prefix()
        {
            if (!SessionInfo.IsGuest) return true;
            GameSettings.All?.Apply();
            return false;
        }
    }

    [HarmonyPatch(typeof(GameSettings), nameof(GameSettings.SaveInputBindings))]
    internal static class GuestNoBindingsSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(PlayerVoiceChat), nameof(PlayerVoiceChat.OnApplicationShuttingDown))]
    internal static class GuestNoVoiceSettingsSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>Its file read isn't exception-safe and would race player 1's write at quit; guests don't need it.</summary>
    [HarmonyPatch(typeof(PlayerVoiceChat), nameof(PlayerVoiceChat.InitializeStatics))]
    internal static class GuestNoVoiceSettingsLoadPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(CosmeticsUnlocksManager), "SavePlayerData")]
    internal static class GuestNoWalletSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(CosmeticsUnlocksManager), "RewardCreditsInternal")]
    internal static class GuestNoCreditsPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(CosmeticsUnlocksManager), "PurchaseCosmeticInternal")]
    internal static class GuestNoPurchasePatch
    {
        private static bool Prefix(ref bool __result)
        {
            if (!SessionInfo.IsGuest) return true;
            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(PlayerCustomizationMenu), "SavePersistentData")]
    internal static class GuestNoCustomizationSeenSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    [HarmonyPatch(typeof(MatchSetupMenu), "SaveAcknowledgedContent")]
    internal static class GuestNoPlayedSavePatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    // ---- Achievements & stats: reads keep working (achievement cosmetics stay visible), writes are skipped. ----

    [HarmonyPatch(typeof(SteamAchievementManager), "IsAchievementProgressAllowed")]
    internal static class GuestNoAchievementProgressPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (SessionInfo.IsGuest) __result = false;
        }
    }

    [HarmonyPatch]
    internal static class GuestNoAchievementWritesPatch
    {
        private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
        {
            foreach (var name in new[] { "ResetAchievement", "ResetAllAchievements", "EnsureStatsStored", "OnAchievementProgress" })
            {
                var m = AccessTools.Method(typeof(SteamAchievementManager), name);
                if (m != null) yield return m;
            }
        }

        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>Last line of defence at the Steam API: guests report success without writing anything.</summary>
    [HarmonyPatch]
    internal static class GuestSteamWriteBlockPatch
    {
        private static System.Collections.Generic.IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SteamRemoteStorage), nameof(SteamRemoteStorage.FileWrite));
            yield return AccessTools.Method(typeof(SteamRemoteStorage), nameof(SteamRemoteStorage.FileDelete));
            yield return AccessTools.Method(typeof(SteamUserStats), nameof(SteamUserStats.StoreStats));
            yield return AccessTools.Method(typeof(SteamUserStats), nameof(SteamUserStats.SetStat), new[] { typeof(string), typeof(int) });
            yield return AccessTools.Method(typeof(SteamUserStats), nameof(SteamUserStats.SetStat), new[] { typeof(string), typeof(float) });
            yield return AccessTools.Method(typeof(SteamFriends), nameof(SteamFriends.SetRichPresence));
        }

        // Report success: the game retries StoreStats forever while it returns false.
        private static bool Prefix(ref bool __result)
        {
            if (!SessionInfo.IsGuest) return true;
            __result = true;
            return false;
        }
    }

    // ---- Cosmetics: each guest player keeps its own outfit, saved in the r2modman profile. ----

    internal static class GuestCosmeticsFile
    {
        private const string FileName = "Cosmetics.json";

        public static string PathFor(int player) =>
            Path.Combine(Path.Combine(Path.Combine(BepInEx.Paths.ConfigPath, "SbgSplitScreen"), "P" + player), FileName);

        public static string Read()
        {
            var path = PathFor(SessionInfo.PlayerNumber);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        public static void Write(string json)
        {
            var path = PathFor(SessionInfo.PlayerNumber);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, json);
        }

        /// <summary>Player 1's saved outfits, read-only, as a starting point.</summary>
        public static string ReadPlayerOne()
        {
            if (!SteamRemoteStorage.FileExists(FileName)) return null;
            var bytes = SteamRemoteStorage.FileRead(FileName);
            return bytes == null ? null : Encoding.UTF8.GetString(bytes);
        }
    }

    [HarmonyPatch(typeof(PlayerCosmetics), nameof(PlayerCosmetics.LoadCosmetics))]
    internal static class GuestCosmeticsLoadPatch
    {
        internal static readonly FieldInfo SaveDataField = AccessTools.Field(typeof(PlayerCosmetics), "saveData");
        private static readonly MethodInfo DefaultLoadout = AccessTools.Method(typeof(PlayerCosmetics), "GetDefaultLoadout");

        private static bool Prepare() => SaveDataField != null && DefaultLoadout != null;

        private static bool Prefix(PlayerCosmetics __instance, ref bool __result)
        {
            if (!SessionInfo.IsGuest) return true;
            try
            {
                var defaultLoadout = (PlayerCosmetics.Loadout)DefaultLoadout.Invoke(__instance, null);
                string json = GuestCosmeticsFile.Read();
                bool firstTime = json == null;
                if (firstTime) json = GuestCosmeticsFile.ReadPlayerOne();

                PlayerCosmetics.SaveData data;
                if (json == null)
                {
                    // Nothing saved anywhere: the game's default outfit (as it would build it).
                    data = new PlayerCosmetics.SaveData(8, defaultLoadout);
                }
                else
                {
                    data = JsonUtility.FromJson<PlayerCosmetics.SaveData>(json);
                    data.EnsureCapacity(8, defaultLoadout);
                }
                if (firstTime)
                {
                    GiveDistinctSkinColor(ref data);
                    GuestCosmeticsFile.Write(JsonUtility.ToJson(data, true));
                }
                SaveDataField.SetValue(__instance, data);
                __instance.EquipLoadoutForTeam().Forget();
                __result = true;
                return false;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not load player {SessionInfo.PlayerNumber}'s outfit: {e.Message}");
                return true;
            }
        }

        /// <summary>
        /// First time only: start from player 1's outfit, but in a different skin colour so players can tell each other
        /// apart. In team games the colour must be one the team allows (each team has two shades, so players 1 and 3,
        /// or 2 and 4, can share one); if a team allows just one, use another outfit slot.
        /// </summary>
        private static void GiveDistinctSkinColor(ref PlayerCosmetics.SaveData data)
        {
            var colors = GameManager.PlayerCosmeticsSettings != null ? GameManager.PlayerCosmeticsSettings.skinColors : null;
            if (colors == null || colors.Length < 2) return;
            int offset = SessionInfo.PlayerNumber - 1;
            foreach (var team in new[] { Team.None, Team.Red, Team.Blue })
            {
                var loadouts = data.GetLoadoutArray(team);
                int index = data.GetEquippedLoadout(team);
                if (loadouts == null || index < 0 || index >= loadouts.Length) continue;

                var allowed = new System.Collections.Generic.List<int>();
                for (int i = 0; i < colors.Length; i++)
                    if (team == Team.None || PlayerCosmeticsSwitcher.AllowedForTeam(team, colors[i].allowedTeams, ffaAllowed: false))
                        allowed.Add(i);

                if (allowed.Count >= 2)
                {
                    var loadout = loadouts[index];
                    // Start from the colour player 1 actually shows: in a team game an untouched slot's colour is
                    // replaced by the team colour when it is equipped.
                    int raw = loadout.skinColorIndex;
                    int shown = team == Team.None ? raw
                        : raw >= 0 && raw < colors.Length ? PlayerCosmeticsSwitcher.ValidateSkinColorForTeam(raw, team)
                        : PlayerCosmeticsSwitcher.GetSkinColorIndexForTeam(team);
                    int at = Math.Max(0, allowed.IndexOf(shown));
                    int step = team == Team.None ? 2 : 1; // spread free-for-all colours out a little
                    loadout.skinColorIndex = allowed[(at + step * offset) % allowed.Count];
                    loadouts[index] = loadout;
                }
                else
                {
                    data.SetEquippedLoadout(team, (index + offset) % loadouts.Length);
                }
            }
        }
    }

    /// <summary>Players 2-4 can't spend player 1's credits; show items as unaffordable instead of a fake purchase.</summary>
    [HarmonyPatch(typeof(PlayerCustomizationMenu), "CanAfford")]
    internal static class GuestCannotAffordPatch
    {
        private static void Postfix(ref bool __result)
        {
            if (SessionInfo.IsGuest) __result = false;
        }
    }

    [HarmonyPatch(typeof(PlayerCosmetics), "SaveCosmeticsInternal")]
    internal static class GuestCosmeticsSavePatch
    {
        private static bool Prefix(PlayerCosmetics __instance)
        {
            if (!SessionInfo.IsGuest || GuestCosmeticsLoadPatch.SaveDataField == null) return true;
            try
            {
                GuestCosmeticsFile.Write(JsonUtility.ToJson(GuestCosmeticsLoadPatch.SaveDataField.GetValue(__instance), true));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not save player {SessionInfo.PlayerNumber}'s outfit: {e.Message}");
            }
            return false;
        }
    }
}
