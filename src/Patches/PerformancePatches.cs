using HarmonyLib;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;

namespace SbgSplitScreen.Patches
{
    /// <summary>Guests: re-apply the lighter rendering and the frame rate after the game applies its graphics settings.</summary>
    [HarmonyPatch(typeof(GameSettings.GraphicsSettings), nameof(GameSettings.GraphicsSettings.Apply))]
    internal static class GuestRenderingPatch
    {
        private static void Postfix(GameSettings.GraphicsSettings __instance)
        {
            if (SessionInfo.IsGuest) GuestRendering.AfterGraphicsApply(__instance);
        }
    }

    /// <summary>Guests: thin the grass before each grass renderer builds its meshes.</summary>
    [HarmonyPatch(typeof(TerrainGrassRenderer), "Start")]
    internal static class GuestGrassPatch
    {
        private static void Prefix(TerrainGrassRenderer __instance)
        {
            if (GuestRendering.Reduced) GuestRendering.ThinGrass(__instance.Settings);
        }
    }

    /// <summary>Guests: no ambient particles (butterflies, falling leaves, spores). They are local decoration only.</summary>
    [HarmonyPatch(typeof(AmbientVfx), nameof(AmbientVfx.PlayLocal))]
    internal static class GuestAmbientVfxPatch
    {
        private static bool Prefix() => !GuestRendering.Reduced;
    }
}
