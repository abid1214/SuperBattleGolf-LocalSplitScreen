using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using ProximityChat;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;

namespace SbgSplitScreen.Patches
{
    /// <summary>Mute guest windows as soon as FMOD has loaded its banks, before the menu music can start.</summary>
    [HarmonyPatch(typeof(FMODUnity.RuntimeManager), "Initialize")]
    internal static class GuestAudioOnFmodInitPatch
    {
        private static void Postfix() => AudioPolicy.ApplyToGuest();
    }

    [HarmonyPatch(typeof(GameSettings.AudioSettings), nameof(GameSettings.AudioSettings.Initialize))]
    internal static class GuestAudioOnSettingsInitPatch
    {
        private static void Postfix() => AudioPolicy.ApplyToGuest();
    }

    // ---- Voice chat is off during split-screen: one PC, one microphone, everyone in the same room. ----

    [HarmonyPatch(typeof(VoiceRecorder), nameof(VoiceRecorder.StartRecording))]
    internal static class NoMicrophonePatch
    {
        private static bool Prefix() => !SessionInfo.Active;
    }

    [HarmonyPatch(typeof(PlayerVoiceChat), "Update")]
    internal static class NoVoiceUpdatePatch
    {
        private static bool Prefix(PlayerVoiceChat __instance)
        {
            if (!SessionInfo.Active) return true;
            var networker = __instance.voiceNetworker;
            if (networker != null && networker.IsRecording) networker.StopRecording();
            return false;
        }
    }

    [HarmonyPatch(typeof(VoiceNetworker), nameof(VoiceNetworker.CmdSendEncodedVoiceServer))]
    internal static class NoVoiceSendPatch
    {
        private static bool Prefix() => !SessionInfo.Active;
    }

    /// <summary>Mirror-generated bodies; their IL names contain a backtick, so find them by prefix.</summary>
    [HarmonyPatch]
    internal static class NoVoiceRelayPatch
    {
        private static IEnumerable<MethodBase> TargetMethods() =>
            AccessTools.GetDeclaredMethods(typeof(VoiceNetworker))
                .Where(m => m.Name.StartsWith("UserCode_CmdSendEncodedVoiceServer") || m.Name.StartsWith("UserCode_RpcSendEncodedVoiceClient"))
                .Cast<MethodBase>();

        private static bool Prepare() => TargetMethods().Any();

        private static bool Prefix() => !SessionInfo.Active;
    }

    // ---- "SoundEffects" guest audio mode: keep each player's own cues, drop the shared ones player 1 already plays. ----

    [HarmonyPatch(typeof(CourseManager), "PlayAnnouncerLineLocalOnlyInternal")]
    internal static class GuestSharedAnnouncerPatch
    {
        private static bool Prefix(AnnouncerLine __0)
        {
            if (!SessionInfo.IsGuest || Plugin.Cfg.GuestAudio.Value != GuestAudioMode.SoundEffects) return true;
            switch (__0)
            {
                case AnnouncerLine.NiceShot:
                case AnnouncerLine.FirstPlace:
                case AnnouncerLine.ChipIn:
                case AnnouncerLine.Par:
                case AnnouncerLine.Birdie:
                case AnnouncerLine.Eagle:
                case AnnouncerLine.Albatross:
                case AnnouncerLine.Condor:
                case AnnouncerLine.Speedrun:
                    return true;
                default:
                    return false;
            }
        }
    }

    [HarmonyPatch]
    internal static class GuestSharedCountdownPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(TeeOffCountdown)).FirstOrDefault(m => m.Name.StartsWith("UserCode_RpcPlayAnnouncerLine"));

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix() => !(SessionInfo.IsGuest && Plugin.Cfg.GuestAudio.Value == GuestAudioMode.SoundEffects);
    }
}
