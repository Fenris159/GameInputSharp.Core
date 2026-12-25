namespace GameInputSharp.Devices;

/// <summary>Wrapper for a mouse.</summary>
/// <remarks>Dispose when done to release the native device reference.</remarks>
public sealed class MouseDevice : InputDevice
{
    internal MouseDevice(IntPtr devicePtr, string deviceId, string displayName)
        : base(devicePtr, deviceId, displayName)
    {
    }
}
