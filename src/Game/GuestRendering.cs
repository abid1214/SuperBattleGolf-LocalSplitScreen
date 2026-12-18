using System;
using System.Runtime.CompilerServices;
using SbgSplitScreen.Session;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace SbgSplitScreen.Game
{
    /// <summary>
    /// Lighter rendering for players 2-4, on top of the game settings <see cref="Patches.GuestGraphicsPatch"/> lowers.
    /// All windows share one graphics chip, so every bit a guest saves also helps the others. Everything here is in
    /// memory and only affects the guest's own process; none of it is networked or touches gameplay.
    /// </summary>
    internal static class GuestRendering
    {
        private const float NearShadowMeters = 12f;
        private const float GrassDensity = 0.7f;

        private static readonly ConditionalWeakTable<TerrainGrassRendererSettings, float[]> grassOriginals =
            new ConditionalWeakTable<TerrainGrassRendererSettings, float[]>();

        private static bool loggedRendering;
        private static bool loggedGrass;
        private static float lastError = -100f;
        private static bool frameRateSet;
        private static bool keepGameCap;

        /// <summary>This window is a guest using the Low or Lowest preset.</summary>
        public static bool Reduced => SessionInfo.IsGuest && Plugin.Cfg.GuestGraphics.Value != GuestGraphicsMode.SameAsPlayer1;

        private static bool Lowest => Plugin.Cfg.GuestGraphics.Value == GuestGraphicsMode.Lowest;

        /// <summary>
        /// Runs after every GraphicsSettings.Apply. Apply picks a quality level, which switches the render pipeline asset
        /// and resets per-level settings, so the tweaks go on whichever asset is now active, every time.
        /// </summary>
        public static void AfterGraphicsApply(GameSettings.GraphicsSettings settings)
        {
            if (!SessionInfo.IsGuest) return;
            try
            {
                ApplyFrameRate(settings);
                if (!Reduced) return;

                var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (asset != null)
                {
                    ApplyShadows(asset);
                    if (Lowest)
                    {
                        asset.upscalingFilter = UpscalingFilterSelection.Linear;
                        asset.renderScale = 0.75f;
                    }
                    ApplyRendererFeatures(asset);
                }

                float lodBias = Lowest ? 0.5f : 0.7f;
                if (QualitySettings.lodBias > lodBias) QualitySettings.lodBias = lodBias;
                if (QualitySettings.anisotropicFiltering == AnisotropicFiltering.ForceEnable)
                    QualitySettings.anisotropicFiltering = AnisotropicFiltering.Enable;
                QualitySettings.terrainQualityOverrides |= TerrainQualityOverrides.PixelError;
                QualitySettings.terrainPixelError = Lowest ? 15f : 10f;

                if (!loggedRendering)
                {
                    loggedRendering = true;
                    Plugin.Log.LogInfo($"{Plugin.Cfg.GuestGraphics.Value} graphics in this window: " +
                                       (asset == null ? "no render pipeline asset; " :
                                           $"shadows to {asset.shadowDistance:0} m in {asset.shadowCascadeCount} cascades, render scale {asset.renderScale:0.##}, ") +
                                       $"LOD bias {QualitySettings.lodBias:0.##}, vsync every {QualitySettings.vSyncCount} refresh(es).");
                }
            }
            catch (Exception e)
            {
                LogError("graphics", e);
            }
        }

        /// <summary>
        /// Vsync keeps a window's frames in step with the display. Half the refresh rate (30 fps on 60 Hz) is lower but
        /// steady, where a window that can't quite keep up with 60 keeps jumping between 60 and 30. A software frame cap
        /// (the game's FPS limit) isn't as even, so this uses vsync - unless the game's own settings already ask for a
        /// lower frame rate (vsync off plus an FPS limit, e.g. to save power), which is then left as it is.
        /// </summary>
        private static void ApplyFrameRate(GameSettings.GraphicsSettings settings)
        {
            bool half = Plugin.Cfg.GuestFrameRate.Value == GuestFrameRateMode.Half;
            keepGameCap = settings != null && !settings.VSync && settings.FpsLimit <= 300 &&
                          settings.FpsLimit < Pacing.RefreshRate / (half ? 2f : 1f) - 0.5f;
            frameRateSet = true;
            if (keepGameCap) return;
            QualitySettings.vSyncCount = VSyncInterval();
            Application.targetFrameRate = -1;
        }

        /// <summary>
        /// Guests, every frame. Unity loads a scene a slice per frame, so at half rate every hole would load more slowly
        /// (and this window would tee off late): run at the full rate while loading, and at the chosen rate otherwise.
        /// </summary>
        public static void UpdateFrameRate()
        {
            if (!frameRateSet || keepGameCap) return;
            int interval = VSyncInterval();
            if (QualitySettings.vSyncCount != interval) QualitySettings.vSyncCount = interval;
        }

        private static int VSyncInterval() =>
            Plugin.Cfg.GuestFrameRate.Value == GuestFrameRateMode.Half && !Pacing.Loading ? 2 : 1;

        /// <summary>
        /// Every quality level draws the sun's shadows out to 150 m in 4 cascades, so everything that casts a shadow is
        /// drawn 4 extra times per frame. Two cascades over a shorter distance halve that. The near cascade keeps about
        /// the same size as before, so the ball's and players' shadows stay as sharp.
        /// </summary>
        private static void ApplyShadows(UniversalRenderPipelineAsset asset)
        {
            float distance = Lowest ? 60f : 80f;
            if (asset.shadowDistance > distance) asset.shadowDistance = distance;
            if (asset.shadowCascadeCount > 2) asset.shadowCascadeCount = 2;
            if (asset.shadowCascadeCount == 2)
                asset.cascade2Split = Mathf.Clamp(NearShadowMeters / Mathf.Max(1f, asset.shadowDistance), 0.05f, 0.5f);
        }

        /// <summary>
        /// The render effects are shared by every quality level, and stay off once turned off.
        /// <list type="bullet">
        /// <item>HTrace ambient occlusion: only used on the snow course.</item>
        /// <item>Decals (Lowest only): scorch marks and ground rings. Having them on makes every frame draw the whole scene
        /// one extra time, whether or not a decal is on screen.</item>
        /// </list>
        /// </summary>
        private static void ApplyRendererFeatures(UniversalRenderPipelineAsset asset)
        {
            foreach (var data in asset.rendererDataList)
            {
                if (data == null) continue;
                foreach (var feature in data.rendererFeatures)
                {
                    if (feature == null || !feature.isActive) continue;
                    bool ambientOcclusion = feature.GetType().Name == "HTraceAORendererFeature";
                    if (!ambientOcclusion && !(Lowest && feature is DecalRendererFeature)) continue;
                    feature.SetActive(false);
                    // The effect only clears its shader switch while it runs; lit shaders would keep sampling it.
                    if (ambientOcclusion) Shader.DisableKeyword("_SCREEN_SPACE_OCCLUSION");
                    Plugin.Log.LogInfo($"Turned off the {feature.name} effect in this window.");
                }
            }
        }

        /// <summary>
        /// The game draws grass itself, in square tiles around the camera: 3600 blades per tile up close, out to 48 m.
        /// Guests get fewer, slightly wider blades (about the same coverage) over a shorter distance. Called before each
        /// grass renderer builds its meshes. The settings asset is shared, so the values are always worked out from the
        /// originals rather than from what is there now.
        /// </summary>
        public static void ThinGrass(TerrainGrassRendererSettings settings)
        {
            try
            {
                var lods = settings != null ? settings.lodData : null;
                if (lods == null || lods.Length == 0) return;
                var original = grassOriginals.GetValue(settings, CaptureGrass);
                if (original.Length != lods.Length * 4) return; // the asset changed shape; leave it alone

                float reach = Lowest ? 0.5f : 0.75f;
                for (int i = 0; i < lods.Length; i++)
                {
                    var lod = lods[i];
                    if (lod == null) continue;
                    lod.bladeDensity = Mathf.Max(1, Mathf.RoundToInt(original[i * 4] * GrassDensity));
                    lod.thicknessScale = original[i * 4 + 1] * original[i * 4] / lod.bladeDensity;
                    // Only ever shorter than the game's distances: it collects each band's tiles into fixed-size
                    // buffers with no room for more.
                    lod.nearDist = original[i * 4 + 2] * reach;
                    lod.farDist = original[i * 4 + 3] * reach;
                }

                if (!loggedGrass)
                {
                    loggedGrass = true;
                    var first = lods[0];
                    var last = lods[lods.Length - 1];
                    Plugin.Log.LogInfo($"Grass in this window: {first?.bladeDensity * first?.bladeDensity} blades per tile up close " +
                                       $"(was {original[0] * original[0]:0}), drawn to {last?.farDist:0} m (was {original[original.Length - 1]:0} m).");
                }
            }
            catch (Exception e)
            {
                LogError("grass", e);
            }
        }

        private static float[] CaptureGrass(TerrainGrassRendererSettings settings)
        {
            var lods = settings.lodData;
            var values = new float[lods.Length * 4];
            for (int i = 0; i < lods.Length; i++)
            {
                var lod = lods[i];
                if (lod == null) continue;
                values[i * 4] = lod.bladeDensity;
                values[i * 4 + 1] = lod.thicknessScale;
                values[i * 4 + 2] = lod.nearDist;
                values[i * 4 + 3] = lod.farDist;
            }
            return values;
        }

        private static void LogError(string what, Exception e)
        {
            if (Time.unscaledTime - lastError < 10f) return;
            lastError = Time.unscaledTime;
            Plugin.Log.LogWarning($"Could not lighten the {what} in this window: {e.Message}");
        }
    }
}
