using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XInput;

namespace SbgSplitScreen.Devices
{
    /// <summary>
    /// Lists controllers with keys that mean the same thing in every game window on this PC:
    /// "xi:N" is XInput slot N (Xbox-style pads, read through <see cref="XInputBridge"/>);
    /// "hid:..." is a PlayStation/Switch-style pad the game reads natively, keyed by product/serial + ordinal.
    /// </summary>
    internal static class GamepadRegistry
    {
        public struct Pad
        {
            public string Key;
            public string DisplayName;
        }

        public static bool IsXInputSlotKey(string key, out int slot)
        {
            slot = -1;
            return key != null && key.StartsWith("xi:") && int.TryParse(key.Substring(3), out slot) && slot >= 0 && slot < XInput.MaxSlots;
        }

        /// <summary>Xbox-style pads reach Unity as interface "XInput" (also when Windows.Gaming.Input backs them).</summary>
        public static bool IsXInputDevice(InputDevice d) => d is XInputController || d.description.interfaceName == "XInput";

        public static List<Pad> GetPads()
        {
            var pads = new List<Pad>();
            for (int i = 0; i < XInput.MaxSlots; i++)
            {
                if (XInput.IsConnected(i))
                    pads.Add(new Pad { Key = "xi:" + i, DisplayName = $"Xbox-style controller {i + 1}" });
            }
            foreach (var (key, device) in NativeNonXInputPads())
            {
                var product = string.IsNullOrEmpty(device.description.product) ? device.displayName : device.description.product;
                pads.Add(new Pad { Key = key, DisplayName = product });
            }
            return pads;
        }

        /// <summary>Native pads that are not Xbox-style, with their cross-process keys.</summary>
        public static List<(string key, InputDevice device)> NativeNonXInputPads()
        {
            var result = new List<(string, InputDevice)>();
            var others = InputSystem.devices.Where(d => d.native && d is Gamepad && !IsXInputDevice(d));
            foreach (var group in others.GroupBy(BaseKey).OrderBy(g => g.Key, System.StringComparer.Ordinal))
            {
                int ordinal = 0;
                foreach (var device in group.OrderBy(d => d.deviceId))
                    result.Add((group.Key + "|" + ordinal++, device));
            }
            return result;
        }

        public static InputDevice FindNativePad(string key)
        {
            foreach (var (k, d) in NativeNonXInputPads())
                if (k == key) return d;
            return null;
        }

        private static string BaseKey(InputDevice d)
        {
            var desc = d.description;
            return $"hid:{desc.manufacturer}:{desc.product}:{desc.serial}";
        }
    }
}
