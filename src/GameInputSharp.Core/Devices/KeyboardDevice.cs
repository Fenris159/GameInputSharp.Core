namespace GameInputSharp.Devices;

/// <summary>Wrapper for a keyboard.</summary>
/// <remarks>Dispose when done to release the native device reference.</remarks>
public sealed class KeyboardDevice : InputDevice
{
    internal KeyboardDevice(IntPtr devicePtr, string deviceId, string displayName)
        : base(devicePtr, deviceId, displayName)
    {
    }
}
