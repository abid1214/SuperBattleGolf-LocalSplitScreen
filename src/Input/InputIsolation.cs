using System.Collections.Generic;
using SbgSplitScreen.Game;
using SbgSplitScreen.Session;
using UnityEngine;
using UnityEngine.InputSystem;

namespace SbgSplitScreen.Devices
{
    /// <summary>
    /// Makes this game window react only to its own player's devices. Devices are disabled inside this process only
    /// (other windows are unaffected), which also covers the game's many direct Keyboard/Mouse/Gamepad reads.
    /// Keyboard and mouse are disabled, never removed: some game code reads them without null checks.
    /// </summary>
    internal static class InputIsolation
    {
        private static readonly HashSet<int> DisabledByUs = new HashSet<int>();
        private static bool hooked;
        private static bool applied;
        private static InputSettings.BackgroundBehavior? originalBackgroundBehavior;

        public static bool Applied => applied;

        /// <summary>Call once the game's input manager exists (it creates the controls in GameManager.Awake).</summary>
        public static void Apply()
        {
            if (!SessionInfo.Active) return;

            Application.runInBackground = true;
            InputSystem.runInBackground = true;
            EnsureBackgroundInput();

            if (GamepadRegistry.IsXInputSlotKey(SessionInfo.GamepadKey, out int slot)) XInputBridge.Start(slot);
            else XInputBridge.Stop();

            if (!hooked)
            {
                InputSystem.onDeviceChange += OnDeviceChange;
                hooked = true;
            }
            ReconcileAll();
            applied = true;
            GameAccess.RefreshCurrentDevice(PrimaryDevice());
            Plugin.Log.LogInfo($"Input for player {SessionInfo.PlayerNumber}: {Describe()}");
        }

        /// <summary>
        /// Windows without the keyboard (guests) must keep reading their controller while unfocused. The keyboard
        /// window keeps the game's default so the mouse can't move its camera while you are alt-tabbed.
        /// </summary>
        public static void EnsureBackgroundInput()
        {
            if (!SessionInfo.Active || SessionInfo.UsesKeyboardMouse) return;
            var settings = InputSystem.settings;
            if (settings == null || settings.backgroundBehavior == InputSettings.BackgroundBehavior.IgnoreFocus) return;
            if (originalBackgroundBehavior == null) originalBackgroundBehavior = settings.backgroundBehavior;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            // Devices Unity switched off while this window was unfocused stay off under IgnoreFocus; turn ours back on.
            if (applied) ReconcileAll();
        }

        private static bool IgnoresFocus =>
            InputSystem.settings != null && InputSystem.settings.backgroundBehavior == InputSettings.BackgroundBehavior.IgnoreFocus;

        public static void Restore()
        {
            if (hooked)
            {
                InputSystem.onDeviceChange -= OnDeviceChange;
                hooked = false;
            }
            XInputBridge.Stop();
            foreach (var device in InputSystem.devices.ToArray())
            {
                if (DisabledByUs.Contains(device.deviceId) && !device.enabled)
                    InputSystem.EnableDevice(device);
            }
            DisabledByUs.Clear();
            if (originalBackgroundBehavior != null && InputSystem.settings != null)
            {
                InputSystem.settings.backgroundBehavior = originalBackgroundBehavior.Value;
                originalBackgroundBehavior = null;
            }
            applied = false;
            GameAccess.RefreshCurrentDevice(Keyboard.current);
        }

        /// <summary>The device the game should treat as "current" (drives button prompts and menu navigation).</summary>
        public static InputDevice PrimaryDevice()
        {
            if (SessionInfo.UsesKeyboardMouse && Keyboard.current != null) return Keyboard.current;
            if (XInputBridge.Device != null) return XInputBridge.Device;
            var native = string.IsNullOrEmpty(SessionInfo.GamepadKey) ? null : GamepadRegistry.FindNativePad(SessionInfo.GamepadKey);
            return native ?? (InputDevice)Keyboard.current;
        }

        public static bool IsAllowed(InputDevice device)
        {
            if (!SessionInfo.Active || !device.native) return true; // our virtual pad and other software devices
            if (device is Keyboard || device is Pointer) return SessionInfo.UsesKeyboardMouse;
            if (device is Gamepad)
            {
                if (GamepadRegistry.IsXInputDevice(device)) return false; // read through the XInput bridge instead
                return !string.IsNullOrEmpty(SessionInfo.GamepadKey) && GamepadRegistry.FindNativePad(SessionInfo.GamepadKey) == device;
            }
            if (device is Joystick) return false;
            return true;
        }

        private static void ReconcileAll()
        {
            foreach (var device in InputSystem.devices.ToArray())
                Reconcile(device);
        }

        private static void Reconcile(InputDevice device)
        {
            bool allowed = IsAllowed(device);
            if (!allowed)
            {
                // Take ownership even if it is already off (hidden by the F8 panel, or switched off by Unity while the
                // window was in the background), so Restore always turns it back on. Disabling an already-disabled
                // device is a no-op; it also turns Unity's "while in background" disable into a lasting one.
                if (DisabledByUs.Add(device.deviceId) || device.enabled) InputSystem.DisableDevice(device);
            }
            else if (!device.enabled &&
                     (DisabledByUs.Remove(device.deviceId) ||
                      // Unity disables pads that appear while the window is unfocused; this window ignores focus.
                      (device.native && device is Gamepad && !SessionInfo.UsesKeyboardMouse && IgnoresFocus)))
            {
                InputSystem.EnableDevice(device); // also clears Unity's "disabled while in background" flag
            }
        }

        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (!SessionInfo.Active) return;
            switch (change)
            {
                case InputDeviceChange.Added:
                case InputDeviceChange.Reconnected:
                    // Pad keys depend on every connected pad, and a reconnect re-enables a device we had disabled.
                    ReconcileAll();
                    FixCurrentDeviceAfterHotplug(device);
                    break;
                case InputDeviceChange.Enabled:
                    ReconcileAll();
                    break;
            }
        }

        /// <summary>
        /// Unity makes every newly added device "current", and the game forgets its current pad when one disconnects.
        /// Point the game back at this window's own device, but never force keyboard mode just because some other
        /// device arrived (that would switch player 1's camera to mouse sensitivity while they use a pad).
        /// </summary>
        private static void FixCurrentDeviceAfterHotplug(InputDevice device)
        {
            var primary = PrimaryDevice();
            if (primary == null) return;

            bool ownPad = device is Gamepad && device.enabled && IsAllowed(device);
            if (device == primary || (ownPad && global::InputManager.UsingGamepad && global::InputManager.CurrentGamepad == null))
            {
                GameAccess.RefreshCurrentDevice(device);
                return;
            }

            if (!device.enabled && device is Gamepad && Gamepad.current == device)
            {
                var own = XInputBridge.Device ?? GamepadRegistry.FindNativePad(SessionInfo.GamepadKey) as Gamepad;
                own?.MakeCurrent();
            }

            var current = global::InputManager.CurrentGamepad;
            bool unusable = global::InputManager.UsingGamepad
                ? current == null || !current.added || !current.enabled
                : !SessionInfo.UsesKeyboardMouse;
            if (unusable) GameAccess.RefreshCurrentDevice(primary);
        }

        public static string Describe()
        {
            var parts = new List<string>();
            foreach (var d in InputSystem.devices)
                parts.Add($"{d.name}{(d.native ? "" : "*")}[{(d.enabled ? "on" : "off")}]");
            return string.Join(", ", parts);
        }
    }
}
