using System.Reflection;
using HarmonyLib;
using SbgSplitScreen.Session;
using UnityEngine;
using UnityEngine.InputSystem.UI;

namespace SbgSplitScreen.Patches
{
    /// <summary>The game just created its input controls: the right moment to give this window its own devices.</summary>
    [HarmonyPatch(typeof(global::InputManager), nameof(global::InputManager.Initialize))]
    internal static class InputReadyPatch
    {
        private static void Postfix() => SessionEvents.RaiseGameInputReady();
    }

    /// <summary>
    /// The mouse cursor is shared by every window. Guests must never lock, confine, hide or move it; player 1's
    /// window keeps it inside itself so stray clicks can't land in another player's window.
    /// </summary>
    [HarmonyPatch(typeof(CursorManager), "ApplyCursorLock")]
    internal static class SharedCursorPatch
    {
        // Guests leave the cursor completely alone: even setting "unlocked" could release player 1's confinement,
        // because the OS cursor clip is shared by every window.
        private static bool Prefix() => !SessionInfo.IsGuest;

        private static void Postfix()
        {
            if (SessionInfo.IsHost && !SessionInfo.Stopping && SessionInfo.UsesKeyboardMouse && Cursor.lockState == CursorLockMode.None)
                Cursor.lockState = CursorLockMode.Confined;
        }
    }

    [HarmonyPatch(typeof(MouseUtility), "SetMouseScreenPositionInternal")]
    internal static class GuestNoCursorWarpPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>Defensive: a virtual-mouse component in hardware-cursor mode would grab the shared cursor.</summary>
    [HarmonyPatch]
    internal static class GuestNoVirtualMousePatch
    {
        private static MethodBase TargetMethod() => AccessTools.Method(typeof(VirtualMouseInput), "TryEnableHardwareCursor");

        private static bool Prepare() => TargetMethod() != null;

        private static bool Prefix() => !SessionInfo.IsGuest;
    }

    /// <summary>Guests are never focused; their focus-loss handler would just keep re-saving Steam stats.</summary>
    [HarmonyPatch(typeof(GameManager), "OnApplicationFocus")]
    internal static class GuestFocusEventsPatch
    {
        private static bool Prefix() => !SessionInfo.IsGuest;
    }
}
