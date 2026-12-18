using System;
using FMODUnity;
using SbgSplitScreen.Session;

namespace SbgSplitScreen.Game
{
    /// <summary>
    /// Silences guest windows with FMOD mute flags. The game never touches mute flags and never saves them,
    /// unlike its volume settings, which end up in the shared Config.json.
    /// </summary>
    internal static class AudioPolicy
    {
        private static readonly string[] SoundEffectsModeMutedBuses = { "bus:/Music", "bus:/Ambience", "bus:/Voice" };

        /// <summary>Safe to call repeatedly; never throws (an exception during FMOD init would kill audio for the session).</summary>
        public static void ApplyToGuest()
        {
            if (!SessionInfo.IsGuest) return;
            try
            {
                switch (Plugin.Cfg.GuestAudio.Value)
                {
                    case GuestAudioMode.Muted:
                        RuntimeManager.MuteAllEvents(true);
                        break;
                    case GuestAudioMode.SoundEffects:
                        foreach (var path in SoundEffectsModeMutedBuses) MuteBus(path);
                        break;
                    case GuestAudioMode.Everything:
                        MuteBus("bus:/Voice");
                        break;
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"Could not apply guest audio settings: {e.Message}");
            }
        }

        private static void MuteBus(string path)
        {
            if (RuntimeManager.StudioSystem.getBus(path, out var bus) == FMOD.RESULT.OK) bus.setMute(true);
        }
    }
}
