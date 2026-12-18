using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SbgSplitScreen.Devices
{
    internal static class XInput
    {
        public const int MaxSlots = 4;
        private const uint ErrorSuccess = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct Gamepad
        {
            public ushort wButtons;
            public byte bLeftTrigger;
            public byte bRightTrigger;
            public short sThumbLX;
            public short sThumbLY;
            public short sThumbRX;
            public short sThumbRY;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct State
        {
            public uint dwPacketNumber;
            public Gamepad Gamepad;
        }

        [DllImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState14(uint userIndex, out State state);

        [DllImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
        private static extern uint XInputGetState910(uint userIndex, out State state);

        private static bool useLegacyDll;
        private static bool unavailable;

        public static bool TryGetState(int slot, out State state)
        {
            state = default;
            if (unavailable || slot < 0 || slot >= MaxSlots) return false;
            try
            {
                return (useLegacyDll ? XInputGetState910((uint)slot, out state) : XInputGetState14((uint)slot, out state)) == ErrorSuccess;
            }
            catch (System.DllNotFoundException)
            {
                if (useLegacyDll)
                {
                    unavailable = true;
                    return false;
                }
                useLegacyDll = true;
                return TryGetState(slot, out state);
            }
            catch (System.EntryPointNotFoundException)
            {
                unavailable = true;
                return false;
            }
        }

        public static bool IsConnected(int slot) => TryGetState(slot, out _);
    }

    /// <summary>
    /// The game reads controllers through Windows.Gaming.Input, which delivers nothing to a window without focus.
    /// So each split-screen window polls its own controller through XInput (which works in the background) and
    /// feeds it to the game as a virtual gamepad; the native gamepads are switched off in that window.
    /// </summary>
    internal static class XInputBridge
    {
        private const ushort BtnDpadUp = 0x0001, BtnDpadDown = 0x0002, BtnDpadLeft = 0x0004, BtnDpadRight = 0x0008;
        private const ushort BtnStart = 0x0010, BtnBack = 0x0020, BtnLeftThumb = 0x0040, BtnRightThumb = 0x0080;
        private const ushort BtnLeftShoulder = 0x0100, BtnRightShoulder = 0x0200, BtnA = 0x1000, BtnB = 0x2000, BtnX = 0x4000, BtnY = 0x8000;

        private static UnityEngine.InputSystem.Gamepad pad;
        private static int slot = -1;
        private static bool hooked;
        private static bool connected;
        private static uint lastPacket;
        private static bool sendNext;
        private static float nextReconnectProbe;

        public static UnityEngine.InputSystem.Gamepad Device => pad != null && pad.added ? pad : null;
        public static int Slot => slot;
        public static bool ControllerConnected => connected;

        public static void Start(int xinputSlot)
        {
            slot = xinputSlot;
            if (pad == null || !pad.added)
                pad = InputSystem.AddDevice<UnityEngine.InputSystem.Gamepad>("SplitScreenGamepad");
            if (!hooked)
            {
                InputSystem.onBeforeUpdate += Poll;
                InputSystem.onDeviceChange += OnDeviceChange;
                hooked = true;
            }
            connected = false;
            sendNext = true;
            nextReconnectProbe = 0f;
        }

        /// <summary>Unity resets a device's state when it re-enables it (e.g. after focus loss); resend what's held now.</summary>
        private static void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device != pad) return;
            if (change == InputDeviceChange.Enabled || change == InputDeviceChange.SoftReset || change == InputDeviceChange.HardReset)
                sendNext = true;
        }

        public static void Stop()
        {
            if (hooked)
            {
                InputSystem.onBeforeUpdate -= Poll;
                InputSystem.onDeviceChange -= OnDeviceChange;
                hooked = false;
            }
            if (pad != null && pad.added) InputSystem.RemoveDevice(pad);
            pad = null;
            slot = -1;
            connected = false;
        }

        private static void Poll()
        {
            if (pad == null || slot < 0) return;

            // Polling an empty XInput slot is slow, so only probe for a reconnect about once a second.
            if (!connected && Time.unscaledTime < nextReconnectProbe) return;

            if (!XInput.TryGetState(slot, out var state))
            {
                if (connected)
                {
                    InputSystem.QueueStateEvent(pad, default(GamepadState));
                    connected = false;
                }
                nextReconnectProbe = Time.unscaledTime + 1f;
                return;
            }

            if (connected && !sendNext && state.dwPacketNumber == lastPacket) return;
            connected = true;
            sendNext = false;
            lastPacket = state.dwPacketNumber;
            InputSystem.QueueStateEvent(pad, ToGamepadState(state.Gamepad));
        }

        private static GamepadState ToGamepadState(XInput.Gamepad g)
        {
            var s = new GamepadState
            {
                leftStick = new Vector2(Axis(g.sThumbLX), Axis(g.sThumbLY)),
                rightStick = new Vector2(Axis(g.sThumbRX), Axis(g.sThumbRY)),
                leftTrigger = g.bLeftTrigger / 255f,
                rightTrigger = g.bRightTrigger / 255f,
            };
            ushort b = g.wButtons;
            return s.WithButton(GamepadButton.DpadUp, (b & BtnDpadUp) != 0)
                    .WithButton(GamepadButton.DpadDown, (b & BtnDpadDown) != 0)
                    .WithButton(GamepadButton.DpadLeft, (b & BtnDpadLeft) != 0)
                    .WithButton(GamepadButton.DpadRight, (b & BtnDpadRight) != 0)
                    .WithButton(GamepadButton.Start, (b & BtnStart) != 0)
                    .WithButton(GamepadButton.Select, (b & BtnBack) != 0)
                    .WithButton(GamepadButton.LeftStick, (b & BtnLeftThumb) != 0)
                    .WithButton(GamepadButton.RightStick, (b & BtnRightThumb) != 0)
                    .WithButton(GamepadButton.LeftShoulder, (b & BtnLeftShoulder) != 0)
                    .WithButton(GamepadButton.RightShoulder, (b & BtnRightShoulder) != 0)
                    .WithButton(GamepadButton.South, (b & BtnA) != 0)
                    .WithButton(GamepadButton.East, (b & BtnB) != 0)
                    .WithButton(GamepadButton.West, (b & BtnX) != 0)
                    .WithButton(GamepadButton.North, (b & BtnY) != 0);
        }

        private static float Axis(short v) => v < 0 ? v / 32768f : v / 32767f;
    }
}
