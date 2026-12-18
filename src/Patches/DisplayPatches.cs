using HarmonyLib;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;
using UnityEngine;

namespace SbgSplitScreen.Patches
{
    /// <summary>
    /// The game re-applies your saved resolution and fullscreen mode at startup and whenever settings are saved,
    /// which would snap a split-screen window back to fullscreen. During a session, skip just that part of Apply
    /// (quality, vsync and the rest still apply) without touching the saved values.
    /// </summary>
    [HarmonyPatch(typeof(GameSettings.GraphicsSettings), nameof(GameSettings.GraphicsSettings.Apply))]
    internal static class KeepWindowLayoutPatch
    {
        private static readonly System.Reflection.FieldInfo WidthField =
            AccessTools.Field(typeof(GameSettings.GraphicsSettings), "screenWidth");

        private static bool Prepare() => WidthField != null;

        private static void Prefix(GameSettings.GraphicsSettings __instance, out int __state)
        {
            __state = int.MinValue;
            if (!SessionInfo.Active) return;
            __state = (int)WidthField.GetValue(__instance);
            WidthField.SetValue(__instance, -1);
        }

        // A finalizer, so the real value comes back even if Apply throws (player 1 still saves its settings).
        private static void Finalizer(GameSettings.GraphicsSettings __instance, int __state)
        {
            if (__state != int.MinValue) WidthField.SetValue(__instance, __state);
        }
    }

    /// <summary>
    /// Guests: lighter graphics, in memory only (guests never save settings). These are the game's own settings, so
    /// every later Apply keeps them; the rest of the Low and Lowest presets is in <see cref="GuestRendering"/>.
    /// </summary>
    [HarmonyPatch(typeof(GameSettings.GraphicsSettings), nameof(GameSettings.GraphicsSettings.Initialize))]
    internal static class GuestGraphicsPatch
    {
        private static void Prefix(GameSettings.GraphicsSettings __instance)
        {
            if (!GuestRendering.Reduced) return;
            __instance.TextureQuality = Mathf.Max(__instance.TextureQuality, 1);
            __instance.MSAA = 0;
            if (__instance.ShadowQuality > ShadowResolution.Low) __instance.ShadowQuality = ShadowResolution.Low;
            __instance.ScreenSpaceReflectionsQuality = GameSettings.GraphicsSettings.Quality.Off;
            // Headlights and effect lights light up their surroundings per pixel; their glowing lamps still show.
            __instance.DynamicLighting = false;
        }
    }

    /// <summary>Resolution and fullscreen do nothing during split-screen, so hide them in the settings menu.</summary>
    [HarmonyPatch]
    internal static class SettingsMenuDisplayRowsPatch
    {
        private static System.Collections.Generic.IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(SettingsMenu), "Start");
            yield return AccessTools.Method(typeof(SettingsMenu), "OnEnable");
        }

        private static void Postfix(SettingsMenu __instance)
        {
            bool show = !SessionInfo.Active;
            bool changed = false;
            if (__instance.resolutions != null && __instance.resolutions.gameObject.activeSelf != show)
            {
                __instance.resolutions.gameObject.SetActive(show);
                changed = true;
            }
            if (__instance.fullscreen != null && __instance.fullscreen.gameObject.activeSelf != show)
            {
                __instance.fullscreen.gameObject.SetActive(show);
                changed = true;
            }
            if (changed && __instance.graphicsNavigationGroup != null) __instance.graphicsNavigationGroup.UpdateNavigation();
        }
    }

    /// <summary>
    /// The popup-message canvas scales by width only, so in a very wide window (32:9) it would be twice too big.
    /// Give it the same aspect-aware scaler the game's other canvases use.
    /// </summary>
    [HarmonyPatch(typeof(FullScreenMessage), nameof(FullScreenMessage.Instance), MethodType.Getter)]
    internal static class PopupCanvasScalePatch
    {
        private static CanvasAspectWidthScaler added;

        private static void Postfix(FullScreenMessage __result)
        {
            if (!SessionInfo.Active || __result == null || added != null || __result.GetComponent<CanvasAspectWidthScaler>() != null) return;
            added = __result.gameObject.AddComponent<CanvasAspectWidthScaler>();
            added.minAspectScaleHeight = 1.6f;
            added.belowAspectWidthValue = 0.3f;
        }

        /// <summary>After the session, popups go back to the game's own scaling (and its canvas's original match setting).</summary>
        public static void RemoveAddedScaler()
        {
            if (added == null) return;
            var scaler = added.GetComponent<UnityEngine.UI.CanvasScaler>();
            UnityEngine.Object.Destroy(added);
            added = null;
            if (scaler != null) scaler.matchWidthOrHeight = 0f; // the popup canvas matches width
        }
    }

    /// <summary>
    /// The game keeps a fixed vertical field of view, so a tall half-screen sees very little sideways and a wide
    /// half-screen sees a stretched 130 degrees. Blend toward 16:9 framing by <c>AspectFovCorrection</c>.
    /// </summary>
    [HarmonyPatch(typeof(CameraModuleController), nameof(CameraModuleController.OnPreLateBUpdate))]
    internal static class AspectFovPatch
    {
        private const float ReferenceAspect = 16f / 9f;

        private static readonly System.Reflection.FieldInfo CameraField = AccessTools.Field(typeof(CameraModuleController), "camera");

        private static Camera lastCamera;
        private static float lastWritten = -1f;
        private static float lastGameFov;

        private static bool Prepare() => CameraField != null;

        private static void Postfix(CameraModuleController __instance)
        {
            if (!SessionInfo.Active) return;
            float k = Plugin.Cfg.AspectFovCorrection.Value;
            if (k <= 0f || !(CameraField.GetValue(__instance) is Camera cam) || cam == null) return;

            float aspect = cam.aspect;
            if (aspect <= 0f || Mathf.Abs(aspect - ReferenceAspect) < 0.01f) return;

            // If the game didn't set the FOV this frame, the camera still holds our value from last frame.
            float gameFov = cam.fieldOfView;
            if (cam == lastCamera && Mathf.Abs(gameFov - lastWritten) < 0.0001f) gameFov = lastGameFov;
            lastCamera = cam;
            lastGameFov = gameFov;

            float t = Mathf.Tan(gameFov * 0.5f * Mathf.Deg2Rad) * Mathf.Pow(ReferenceAspect / aspect, k);
            float fov = Mathf.Clamp(2f * Mathf.Atan(t) * Mathf.Rad2Deg, 20f, 120f);
            cam.fieldOfView = fov;
            lastWritten = fov;
        }
    }
}
