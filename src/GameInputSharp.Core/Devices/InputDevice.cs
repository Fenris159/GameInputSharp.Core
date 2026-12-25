using GameInputSharp.Abstractions;
using GameInputSharp.Core;

namespace GameInputSharp.Devices;

/// <summary>Common base of the device wrappers. Owns one reference to the native IGameInputDevice.</summary>
/// <remarks>Dispose when done to release the native device reference. After disposal, methods return empty or default values.</remarks>
public abstract class InputDevice : IInputDevice
{
    private IntPtr _devicePtr;

    private protected InputDevice(IntPtr devicePtr, string deviceId, string displayName)
    {
        _devicePtr = devicePtr;
        DeviceId = deviceId;
        DisplayName = displayName;
    }

    /// <inheritdoc />
    public string DeviceId { get; }

    /// <inheritdoc />
    public string DisplayName { get; }

    /// <inheritdoc />
    public bool IsConnected => (GetDeviceStatus() & GameInputDeviceStatus.Connected) != 0;

    /// <inheritdoc />
    public IntPtr GetDevicePointer() => _devicePtr;

    /// <inheritdoc />
    public DeviceInfo? GetDeviceInfo() => WithDevice(GameInputInterop.GetFullDeviceInfo);

    /// <summary>Gets the current device status flags (<see cref="GameInputDeviceStatus"/>).</summary>
    public uint GetDeviceStatus() => WithDevice(GameInputInterop.GetDeviceStatus);

    /// <summary>Gets the number of extra axes for an input kind. Use <see cref="GameInputKinds"/> for inputKind.</summary>
    public uint GetExtraAxisCount(uint inputKind) => WithDevice(d => GameInputInterop.GetExtraAxisCount(d, inputKind));

    /// <summary>Gets the number of extra buttons for an input kind.</summary>
    public uint GetExtraButtonCount(uint inputKind) => WithDevice(d => GameInputInterop.GetExtraButtonCount(d, inputKind));

    /// <summary>Gets the extra axis indexes for an input kind.</summary>
    public uint[] GetExtraAxisIndexes(uint inputKind) => WithDevice(d => GameInputInterop.GetExtraAxisIndexes(d, inputKind));

    /// <summary>Gets the extra button indexes for an input kind.</summary>
    public uint[] GetExtraButtonIndexes(uint inputKind) => WithDevice(d => GameInputInterop.GetExtraButtonIndexes(d, inputKind));

    /// <summary>DirectInput escape: send a command to the device. Returns (success, bytesWritten).</summary>
    public (bool Success, uint BytesWritten) DirectInputEscape(uint command, byte[]? bufferIn, byte[]? bufferOut) =>
        WithDevice(d => GameInputInterop.DirectInputEscape(d, command, bufferIn, bufferOut));

    /// <summary>Creates an input mapper to query axis/button mapping. Dispose the returned instance when done.</summary>
    public InputMapper? CreateInputMapper()
    {
        IntPtr ptr = WithDevice(GameInputInterop.CreateInputMapper);
        return ptr != IntPtr.Zero ? new InputMapper(ptr) : null;
    }

    /// <summary>Creates a raw device report. Dispose the returned report when done.</summary>
    public RawDeviceReport? CreateRawDeviceReport(uint reportId, int reportKind)
    {
        IntPtr ptr = WithDevice(d => GameInputInterop.CreateRawDeviceReport(d, reportId, reportKind));
        return ptr != IntPtr.Zero ? new RawDeviceReport(ptr) : null;
    }

    /// <summary>Sends a raw device output report. The report is not disposed by this call.</summary>
    public bool SendRawDeviceOutput(RawDeviceReport? report) => report != null && SendRawDeviceOutput(report.UnsafePointer);

    /// <summary>Sends a raw device output report by pointer. The report pointer is not released by this call.</summary>
    public bool SendRawDeviceOutput(IntPtr reportPtr) => WithDevice(d => GameInputInterop.SendRawDeviceOutput(d, reportPtr));

    /// <summary>Runs a native call and keeps this wrapper alive until it returns, so the finalizer cannot release the device during the call.</summary>
    private protected T WithDevice<T>(Func<IntPtr, T> call)
    {
        T result = call(_devicePtr);
        GC.KeepAlive(this);
        return result;
    }

    /// <summary>Releases the native device reference.</summary>
    public void Dispose()
    {
        ReleaseReference();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases the native device reference if the wrapper was not disposed.</summary>
    ~InputDevice() => ReleaseReference();

    private void ReleaseReference() => GameInputInterop.ReleaseDevice(Interlocked.Exchange(ref _devicePtr, IntPtr.Zero));
}
