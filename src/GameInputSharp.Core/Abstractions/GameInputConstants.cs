// Public constants for GameInput API (input kinds, focus policy). Match Microsoft GameInput v3.

namespace GameInputSharp.Abstractions;

/// <summary>Input kind flags for GetCurrentReading, CreateAggregateDevice, etc. Match GameInputKind in the native API.</summary>
public static class GameInputKinds
{
    /// <summary>Unknown.</summary>
    public const uint Unknown = 0x00000000;
    /// <summary>Raw device reports.</summary>
    public const uint RawDeviceReport = 0x00000001;
    /// <summary>Generic controller axes.</summary>
    public const uint ControllerAxis = 0x00000002;
    /// <summary>Generic controller buttons.</summary>
    public const uint ControllerButton = 0x00000004;
    /// <summary>Generic controller switches.</summary>
    public const uint ControllerSwitch = 0x00000008;
    /// <summary>Generic controller (axis, button, switch).</summary>
    public const uint Controller = 0x0000000E;
    /// <summary>Keyboard.</summary>
    public const uint Keyboard = 0x00000010;
    /// <summary>Mouse.</summary>
    public const uint Mouse = 0x00000020;
    /// <summary>Sensors (motion, gyro, orientation).</summary>
    public const uint Sensors = 0x00000040;
    /// <summary>Arcade stick.</summary>
    public const uint ArcadeStick = 0x00010000;
    /// <summary>Flight stick.</summary>
    public const uint FlightStick = 0x00020000;
    /// <summary>Gamepad.</summary>
    public const uint Gamepad = 0x00040000;
    /// <summary>Racing wheel.</summary>
    public const uint RacingWheel = 0x00080000;
    /// <summary>UI navigation. Not part of the GameInput v3 API that this library uses; kept for the bit that some runtimes still report in <see cref="DeviceInfo.SupportedInput"/>.</summary>
    public const uint UiNavigation = 0x01000000;
}

/// <summary>Focus policy flags for SetFocusPolicy; combine with bitwise OR. Match GameInputFocusPolicy in the native API.</summary>
public static class GameInputFocusPolicy
{
    /// <summary>Default: the application receives input only while it is in the foreground.</summary>
    public const uint Default = 0x00000000;
    /// <summary>While in the foreground, stop other processes from receiving input.</summary>
    public const uint Exclusive = 0x00000002;
    /// <summary>While in the foreground, stop other processes from receiving the Guide button.</summary>
    public const uint ExclusiveForegroundGuideButton = 0x00000008;
    /// <summary>While in the foreground, stop other processes from receiving the Share button.</summary>
    public const uint ExclusiveForegroundShareButton = 0x00000020;
    /// <summary>Receive input while the application is in the background.</summary>
    public const uint Background = 0x00000040;
    /// <summary>Receive the Guide button while the application is in the background.</summary>
    public const uint EnableBackgroundGuideButton = 0x00000080;
    /// <summary>Receive the Share button while the application is in the background.</summary>
    public const uint EnableBackgroundShareButton = 0x00000100;
}

/// <summary>System button flags for RegisterSystemButtonCallback and <see cref="SystemButtonEventArgs"/>. Match GameInputSystemButtons in the native API.</summary>
public static class GameInputSystemButtons
{
    /// <summary>No button.</summary>
    public const uint None = 0x00000000;
    /// <summary>Guide (Xbox) button.</summary>
    public const uint Guide = 0x00000001;
    /// <summary>Share button.</summary>
    public const uint Share = 0x00000002;
}

/// <summary>Device status flags returned by GetDeviceStatus() and in DeviceCallbackEventArgs. Match GameInputDeviceStatus in the native API.</summary>
public static class GameInputDeviceStatus
{
    /// <summary>No status / disconnected.</summary>
    public const uint NoStatus = 0x00000000;
    /// <summary>Device is connected.</summary>
    public const uint Connected = 0x00000001;
    /// <summary>Haptic info is available from <see cref="Devices.GamepadDevice.GetHapticInfo"/>.</summary>
    public const uint HapticInfoReady = 0x00200000;
    /// <summary>Match any status (e.g. for callback registration filter).</summary>
    public const uint AnyStatus = 0xFFFFFFFF;
}
