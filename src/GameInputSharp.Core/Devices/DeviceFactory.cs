using System.Runtime.InteropServices;
using GameInputSharp.Abstractions;
using GameInputSharp.Core;
using GameInputSharp.Core.Native;

namespace GameInputSharp.Devices;

/// <summary>
/// Factory for creating high-level device wrappers (keyboard, mouse, gamepad) from native device pointers.
/// </summary>
/// <remarks>
/// Typically used by <see cref="Abstractions.GameInputManager.GetDevices"/>; call <see cref="CreateFromNative"/> only when you have a native device pointer from another source. Caller must dispose the returned device to release the native reference.
/// </remarks>
public static class DeviceFactory
{
    private const uint GamepadClassKinds = GameInputNative.GameInputKindGamepad | GameInputNative.GameInputKindArcadeStick
        | GameInputNative.GameInputKindFlightStick | GameInputNative.GameInputKindRacingWheel;

    /// <summary>Creates an IInputDevice wrapper from a native IGameInputDevice pointer and takes ownership of the caller's reference (released on Dispose).</summary>
    /// <param name="devicePtr">Native device pointer from enumeration.</param>
    /// <returns>Typed device, or null if the pointer is not a GameInput v3 device or its kind is unsupported. When null is returned the caller still owns the reference.</returns>
    public static IInputDevice? CreateFromNative(IntPtr devicePtr)
    {
        if (devicePtr == IntPtr.Zero || Marshal.QueryInterface(devicePtr, in IGameInputDevice.Iid, out IntPtr device) != 0)
            return null;

        var (supportedInput, displayName) = GameInputInterop.GetDeviceInfoFromPtr(device);
        string deviceId = GameInputInterop.GetDeviceIdFromPtr(device);

        // Order matters: keyboards and mice with extra keys can also report controller buttons, and most gamepads report
        // controller axes and buttons in addition to the gamepad kind.
        IInputDevice? wrapper =
            (supportedInput & GamepadClassKinds) != 0 ? new GamepadDevice(device, deviceId, displayName)
            : (supportedInput & GameInputNative.GameInputKindKeyboard) != 0 ? new KeyboardDevice(device, deviceId, displayName)
            : (supportedInput & GameInputNative.GameInputKindMouse) != 0 ? new MouseDevice(device, deviceId, displayName)
            : (supportedInput & (GameInputNative.GameInputKindController | GameInputNative.GameInputKindSensors)) != 0 ? new GamepadDevice(device, deviceId, displayName)
            : null;

        // The wrapper owns the reference from QueryInterface, so give up either the caller's or that one.
        Marshal.Release(wrapper != null ? devicePtr : device);
        return wrapper;
    }
}
