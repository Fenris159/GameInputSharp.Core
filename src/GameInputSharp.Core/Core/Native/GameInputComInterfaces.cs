// Native interface and struct definitions for GameInput v3 (GameInput.h, namespace GameInput::v3).
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.
//
// The interfaces are called directly through their vtables instead of through [ComImport] runtime callable wrappers:
//  - RCWs hold their own reference until the GC finalizes them, which delays the release of every polled reading.
//  - GameInput registers no proxy/stub, so an RCW created on one COM apartment cannot be used from another
//    (for example a callback thread and a WPF UI thread).
//  - C++ bool is one byte; the RCW default (4-byte BOOL) can read garbage from the upper bytes.
//  - Built-in COM interop is not available in trimmed or NativeAOT applications.
//
// The types have the names of the native interfaces (hence the I), but they are wrappers around a pointer.
//
// Slot numbers are the position in the native interface, counting the three IUnknown methods. Struct layouts must match
// the header exactly. VtableTests.cs and NativeLayoutTests.cs in tests/GameInputSharp.Tests pin both to the header.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace GameInputSharp.Core.Native;

/// <summary>IGameInput. Unlike the other interface types here, this one owns its reference and releases it on dispose.</summary>
internal sealed unsafe class IGameInput : IDisposable
{
    private IntPtr _ptr;

    /// <param name="ownedPtr">IGameInput (v3) pointer; ownership of one reference is transferred to this instance.</param>
    public IGameInput(IntPtr ownedPtr) => _ptr = ownedPtr;

    private void* Slot(int index) => (*(void***)_ptr)[index];

    public ulong GetCurrentTimestamp()
    {
        ulong result = ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)Slot(3))(_ptr);
        GC.KeepAlive(this);
        return result;
    }

    public int GetCurrentReading(uint inputKind, IntPtr device, out IntPtr reading)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)Slot(4))(_ptr, inputKind, device, &p);
        reading = p;
        GC.KeepAlive(this);
        return hr;
    }

    public int GetNextReading(IntPtr referenceReading, uint inputKind, IntPtr device, out IntPtr reading)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr*, int>)Slot(5))(_ptr, referenceReading, inputKind, device, &p);
        reading = p;
        GC.KeepAlive(this);
        return hr;
    }

    public int GetPreviousReading(IntPtr referenceReading, uint inputKind, IntPtr device, out IntPtr reading)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr*, int>)Slot(6))(_ptr, referenceReading, inputKind, device, &p);
        reading = p;
        GC.KeepAlive(this);
        return hr;
    }

    public int RegisterReadingCallback(IntPtr device, uint inputKind, IntPtr context, delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, void> callback, out ulong callbackToken)
    {
        ulong token = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, void*, ulong*, int>)Slot(7))(_ptr, device, inputKind, context, callback, &token);
        callbackToken = token;
        GC.KeepAlive(this);
        return hr;
    }

    public int RegisterDeviceCallback(IntPtr device, uint inputKind, uint statusFilter, int enumerationKind, IntPtr context, delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, ulong, uint, uint, void> callback, out ulong callbackToken)
    {
        ulong token = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, int, IntPtr, void*, ulong*, int>)Slot(8))(_ptr, device, inputKind, statusFilter, enumerationKind, context, callback, &token);
        callbackToken = token;
        GC.KeepAlive(this);
        return hr;
    }

    public int RegisterSystemButtonCallback(IntPtr device, uint buttonFilter, IntPtr context, delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, ulong, uint, uint, void> callback, out ulong callbackToken)
    {
        ulong token = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, void*, ulong*, int>)Slot(9))(_ptr, device, buttonFilter, context, callback, &token);
        callbackToken = token;
        GC.KeepAlive(this);
        return hr;
    }

    public int RegisterKeyboardLayoutCallback(IntPtr device, IntPtr context, delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, ulong, uint, uint, void> callback, out ulong callbackToken)
    {
        ulong token = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, void*, ulong*, int>)Slot(10))(_ptr, device, context, callback, &token);
        callbackToken = token;
        GC.KeepAlive(this);
        return hr;
    }

    public void StopCallback(ulong callbackToken)
    {
        ((delegate* unmanaged[Stdcall]<IntPtr, ulong, void>)Slot(11))(_ptr, callbackToken);
        GC.KeepAlive(this);
    }

    public bool UnregisterCallback(ulong callbackToken)
    {
        byte result = ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)Slot(12))(_ptr, callbackToken);
        GC.KeepAlive(this);
        return result != 0;
    }

    public int CreateDispatcher(out IntPtr dispatcher)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(13))(_ptr, &p);
        dispatcher = p;
        GC.KeepAlive(this);
        return hr;
    }

    public int FindDeviceFromId(in AppLocalDeviceId value, out IntPtr device)
    {
        IntPtr p = IntPtr.Zero;
        int hr;
        fixed (AppLocalDeviceId* id = &value)
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, AppLocalDeviceId*, IntPtr*, int>)Slot(14))(_ptr, id, &p);
        device = p;
        GC.KeepAlive(this);
        return hr;
    }

    public int FindDeviceFromPlatformString(string value, out IntPtr device)
    {
        IntPtr p = IntPtr.Zero;
        int hr;
        fixed (char* str = value)
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, char*, IntPtr*, int>)Slot(15))(_ptr, str, &p);
        device = p;
        GC.KeepAlive(this);
        return hr;
    }

    public void SetFocusPolicy(uint policy)
    {
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, void>)Slot(16))(_ptr, policy);
        GC.KeepAlive(this);
    }

    public int CreateAggregateDevice(uint inputKind, out AppLocalDeviceId deviceId)
    {
        AppLocalDeviceId id = default;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, AppLocalDeviceId*, int>)Slot(17))(_ptr, inputKind, &id);
        deviceId = id;
        GC.KeepAlive(this);
        return hr;
    }

    public int DisableAggregateDevice(in AppLocalDeviceId deviceId)
    {
        int hr;
        fixed (AppLocalDeviceId* id = &deviceId)
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, AppLocalDeviceId*, int>)Slot(18))(_ptr, id);
        GC.KeepAlive(this);
        return hr;
    }

    public void Dispose()
    {
        ReleaseReference();
        GC.SuppressFinalize(this);
    }

    ~IGameInput() => ReleaseReference();

    private void ReleaseReference()
    {
        IntPtr p = Interlocked.Exchange(ref _ptr, IntPtr.Zero);
        if (p != IntPtr.Zero)
            Marshal.Release(p);
    }
}

/// <summary>Non-owning view of an IGameInputDevice pointer.</summary>
internal readonly unsafe struct IGameInputDevice(IntPtr ptr)
{
    public static readonly Guid Iid = new("63E2F38B-A399-4275-8AE7-D4C6E524D12A");

    private void* Slot(int index) => (*(void***)ptr)[index];

    /// <summary>The returned struct is owned by the device and stays valid while a reference to the device is held.</summary>
    public int GetDeviceInfo(out GameInputDeviceInfo* info)
    {
        GameInputDeviceInfo* p = null;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, GameInputDeviceInfo**, int>)Slot(3))(ptr, &p);
        info = p;
        return hr;
    }

    public int GetHapticInfo(out GameInputHapticInfo info)
    {
        info = default;
        fixed (GameInputHapticInfo* p = &info)
            return ((delegate* unmanaged[Stdcall]<IntPtr, GameInputHapticInfo*, int>)Slot(4))(ptr, p);
    }

    public uint GetDeviceStatus() => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(5))(ptr);

    public int CreateForceFeedbackEffect(uint motorIndex, in GameInputForceFeedbackParamsUnion parameters, out IntPtr effect)
    {
        IntPtr e = IntPtr.Zero;
        int hr;
        fixed (GameInputForceFeedbackParamsUnion* p = &parameters)
            hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, GameInputForceFeedbackParamsUnion*, IntPtr*, int>)Slot(6))(ptr, motorIndex, p, &e);
        effect = e;
        return hr;
    }

    public bool IsForceFeedbackMotorPoweredOn(uint motorIndex) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, byte>)Slot(7))(ptr, motorIndex) != 0;

    public void SetForceFeedbackMotorGain(uint motorIndex, float masterGain) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, float, void>)Slot(8))(ptr, motorIndex, masterGain);

    public void SetRumbleState(in GameInputRumbleParams rumbleParams)
    {
        fixed (GameInputRumbleParams* p = &rumbleParams)
            ((delegate* unmanaged[Stdcall]<IntPtr, GameInputRumbleParams*, void>)Slot(9))(ptr, p);
    }

    public int DirectInputEscape(uint command, IntPtr bufferIn, uint bufferInSize, IntPtr bufferOut, uint bufferOutSize, out uint bufferOutSizeWritten)
    {
        uint written = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint, IntPtr, uint, uint*, int>)Slot(10))(ptr, command, bufferIn, bufferInSize, bufferOut, bufferOutSize, &written);
        bufferOutSizeWritten = written;
        return hr;
    }

    public int CreateInputMapper(out IntPtr inputMapper)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(11))(ptr, &p);
        inputMapper = p;
        return hr;
    }

    public int GetExtraAxisCount(uint inputKind, out uint extraAxisCount) => GetCount(12, inputKind, out extraAxisCount);

    public int GetExtraButtonCount(uint inputKind, out uint extraButtonCount) => GetCount(13, inputKind, out extraButtonCount);

    /// <param name="inputKind">Input kind.</param>
    /// <param name="extraAxisCount">Number of entries in <paramref name="extraAxisIndexes"/>.</param>
    /// <param name="extraAxisIndexes">Receives one byte per index (uint8_t*).</param>
    public int GetExtraAxisIndexes(uint inputKind, uint extraAxisCount, IntPtr extraAxisIndexes) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, int>)Slot(14))(ptr, inputKind, extraAxisCount, extraAxisIndexes);

    /// <param name="inputKind">Input kind.</param>
    /// <param name="extraButtonCount">Number of entries in <paramref name="extraButtonIndexes"/>.</param>
    /// <param name="extraButtonIndexes">Receives one byte per index (uint8_t*).</param>
    public int GetExtraButtonIndexes(uint inputKind, uint extraButtonCount, IntPtr extraButtonIndexes) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint, IntPtr, int>)Slot(15))(ptr, inputKind, extraButtonCount, extraButtonIndexes);

    public int CreateRawDeviceReport(uint reportId, int reportKind, out IntPtr report)
    {
        IntPtr p = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, int, IntPtr*, int>)Slot(16))(ptr, reportId, reportKind, &p);
        report = p;
        return hr;
    }

    public int SendRawDeviceOutput(IntPtr report) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, int>)Slot(17))(ptr, report);

    private int GetCount(int slot, uint inputKind, out uint count)
    {
        uint value = 0;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, int>)Slot(slot))(ptr, inputKind, &value);
        count = value;
        return hr;
    }
}

/// <summary>Non-owning view of an IGameInputDispatcher pointer.</summary>
internal readonly unsafe struct IGameInputDispatcher(IntPtr ptr)
{
    private void* Slot(int index) => (*(void***)ptr)[index];

    /// <summary>Returns true if more work is pending.</summary>
    public bool Dispatch(ulong quotaInMicroseconds) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)Slot(3))(ptr, quotaInMicroseconds) != 0;

    public int OpenWaitHandle(out IntPtr waitHandle)
    {
        IntPtr h = IntPtr.Zero;
        int hr = ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)Slot(4))(ptr, &h);
        waitHandle = h;
        return hr;
    }
}

/// <summary>Non-owning view of an IGameInputReading pointer.</summary>
internal readonly unsafe struct IGameInputReading(IntPtr ptr)
{
    private void* Slot(int index) => (*(void***)ptr)[index];

    public uint GetInputKind() => GetUInt32(3);
    public ulong GetTimestamp() => ((delegate* unmanaged[Stdcall]<IntPtr, ulong>)Slot(4))(ptr);

    /// <summary>The caller owns the returned reference.</summary>
    public void GetDevice(out IntPtr device)
    {
        IntPtr p = IntPtr.Zero;
        ((delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)Slot(5))(ptr, &p);
        device = p;
    }

    public uint GetControllerAxisCount() => GetUInt32(6);

    /// <param name="stateArrayCount">Number of elements.</param>
    /// <param name="stateArray">float*.</param>
    public uint GetControllerAxisState(uint stateArrayCount, IntPtr stateArray) => GetArray(7, stateArrayCount, stateArray);

    public uint GetControllerButtonCount() => GetUInt32(8);

    /// <param name="stateArrayCount">Number of elements.</param>
    /// <param name="stateArray">C++ bool* (one byte per button).</param>
    public uint GetControllerButtonState(uint stateArrayCount, IntPtr stateArray) => GetArray(9, stateArrayCount, stateArray);

    public uint GetControllerSwitchCount() => GetUInt32(10);

    /// <param name="stateArrayCount">Number of elements.</param>
    /// <param name="stateArray">GameInputSwitchPosition* (int32).</param>
    public uint GetControllerSwitchState(uint stateArrayCount, IntPtr stateArray) => GetArray(11, stateArrayCount, stateArray);

    public uint GetKeyCount() => GetUInt32(12);

    /// <param name="stateArrayCount">Number of elements.</param>
    /// <param name="stateArray">GameInputKeyState*.</param>
    public uint GetKeyState(uint stateArrayCount, IntPtr stateArray) => GetArray(13, stateArrayCount, stateArray);

    public bool GetMouseState(out GameInputMouseState state) => GetState(14, out state);
    public bool GetSensorsState(out GameInputSensorsState state) => GetState(15, out state);
    public bool GetArcadeStickState(out GameInputArcadeStickState state) => GetState(16, out state);
    public bool GetFlightStickState(out GameInputFlightStickState state) => GetState(17, out state);
    public bool GetGamepadState(out GameInputGamepadState state) => GetState(18, out state);
    public bool GetRacingWheelState(out GameInputRacingWheelState state) => GetState(19, out state);
    public bool GetRawReport(out IntPtr report) => GetState(20, out report);

    private uint GetUInt32(int slot) => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(slot))(ptr);

    private uint GetArray(int slot, uint count, IntPtr array) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, uint>)Slot(slot))(ptr, count, array);

    private bool GetState<T>(int slot, out T state) where T : unmanaged
    {
        T value = default;
        byte ok = ((delegate* unmanaged[Stdcall]<IntPtr, void*, byte>)Slot(slot))(ptr, &value);
        state = value;
        return ok != 0;
    }
}

/// <summary>Non-owning view of an IGameInputForceFeedbackEffect pointer.</summary>
internal readonly unsafe struct IGameInputForceFeedbackEffect(IntPtr ptr)
{
    private void* Slot(int index) => (*(void***)ptr)[index];

    public uint GetMotorIndex() => ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Slot(4))(ptr);
    public float GetGain() => ((delegate* unmanaged[Stdcall]<IntPtr, float>)Slot(5))(ptr);
    public void SetGain(float gain) => ((delegate* unmanaged[Stdcall]<IntPtr, float, void>)Slot(6))(ptr, gain);

    public bool SetParams(in GameInputForceFeedbackParamsUnion parameters)
    {
        fixed (GameInputForceFeedbackParamsUnion* p = &parameters)
            return ((delegate* unmanaged[Stdcall]<IntPtr, GameInputForceFeedbackParamsUnion*, byte>)Slot(8))(ptr, p) != 0;
    }

    public int GetState() => ((delegate* unmanaged[Stdcall]<IntPtr, int>)Slot(9))(ptr);
    public void SetState(int state) => ((delegate* unmanaged[Stdcall]<IntPtr, int, void>)Slot(10))(ptr, state);
}

/// <summary>Non-owning view of an IGameInputMapper pointer.</summary>
internal readonly unsafe struct IGameInputMapper(IntPtr ptr)
{
    private void* Slot(int index) => (*(void***)ptr)[index];

    public bool GetArcadeStickButtonMappingInfo(int element, out GameInputButtonMapping mapping) => Get(3, element, out mapping);
    public bool GetFlightStickAxisMappingInfo(int element, out GameInputAxisMapping mapping) => Get(4, element, out mapping);
    public bool GetFlightStickButtonMappingInfo(int element, out GameInputButtonMapping mapping) => Get(5, element, out mapping);
    public bool GetGamepadAxisMappingInfo(int element, out GameInputAxisMapping mapping) => Get(6, element, out mapping);
    public bool GetGamepadButtonMappingInfo(int element, out GameInputButtonMapping mapping) => Get(7, element, out mapping);
    public bool GetRacingWheelAxisMappingInfo(int element, out GameInputAxisMapping mapping) => Get(8, element, out mapping);
    public bool GetRacingWheelButtonMappingInfo(int element, out GameInputButtonMapping mapping) => Get(9, element, out mapping);

    private bool Get<T>(int slot, int element, out T mapping) where T : unmanaged
    {
        T value = default;
        byte ok = ((delegate* unmanaged[Stdcall]<IntPtr, int, void*, byte>)Slot(slot))(ptr, element, &value);
        mapping = value;
        return ok != 0;
    }
}

/// <summary>Non-owning view of an IGameInputRawDeviceReport pointer.</summary>
internal readonly unsafe struct IGameInputRawDeviceReport(IntPtr ptr)
{
    private void* Slot(int index) => (*(void***)ptr)[index];

    public void GetReportInfo(out GameInputRawDeviceReportInfo reportInfo)
    {
        GameInputRawDeviceReportInfo info = default;
        ((delegate* unmanaged[Stdcall]<IntPtr, GameInputRawDeviceReportInfo*, void>)Slot(4))(ptr, &info);
        reportInfo = info;
    }

    public nuint GetRawDataSize() => ((delegate* unmanaged[Stdcall]<IntPtr, nuint>)Slot(5))(ptr);

    public nuint GetRawData(nuint bufferSize, IntPtr buffer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint, IntPtr, nuint>)Slot(6))(ptr, bufferSize, buffer);

    public bool SetRawData(nuint bufferSize, IntPtr buffer) =>
        ((delegate* unmanaged[Stdcall]<IntPtr, nuint, IntPtr, byte>)Slot(7))(ptr, bufferSize, buffer) != 0;
}

/// <summary>APP_LOCAL_DEVICE_ID.</summary>
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct AppLocalDeviceId
{
    public const int Size = 32;

    public fixed byte Value[Size];

    /// <param name="bytes">At least <see cref="Size"/> bytes.</param>
    public static AppLocalDeviceId FromBytes(ReadOnlySpan<byte> bytes) => MemoryMarshal.Read<AppLocalDeviceId>(bytes);

    public readonly byte[] ToArray()
    {
        var result = new byte[Size];
        MemoryMarshal.Write(result, in this);
        return result;
    }
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputNativeUsage
{
    public ushort Page;
    public ushort Id;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputNativeVersion
{
    public ushort Major;
    public ushort Minor;
    public ushort Build;
    public ushort Revision;
}

/// <summary>
/// GameInputDeviceInfo. The fields are read through this struct, never through hand-written offsets, so the compiler
/// inserts the same alignment padding as C++ (two bytes before DeviceFamily, four before DisplayName on 64-bit).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputDeviceInfo
{
    public ushort VendorId;
    public ushort ProductId;
    public ushort RevisionNumber;
    public GameInputNativeUsage Usage;
    public GameInputNativeVersion HardwareVersion;
    public GameInputNativeVersion FirmwareVersion;
    public AppLocalDeviceId DeviceId;
    public AppLocalDeviceId DeviceRootId;
    public int DeviceFamily;
    public uint SupportedInput;
    public uint SupportedRumbleMotors;
    public uint SupportedSystemButtons;
    public Guid ContainerId;
    public IntPtr DisplayName;
    public IntPtr PnpPath;
    public IntPtr KeyboardInfo;
    public IntPtr MouseInfo;
    public IntPtr SensorsInfo;
    public IntPtr ControllerInfo;
    public IntPtr ArcadeStickInfo;
    public IntPtr FlightStickInfo;
    public IntPtr GamepadInfo;
    public IntPtr RacingWheelInfo;
    public uint ForceFeedbackMotorCount;
    public IntPtr ForceFeedbackMotorInfo;
    public uint InputReportCount;
    public IntPtr InputReportInfo;
    public uint OutputReportCount;
    public IntPtr OutputReportInfo;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct GameInputHapticInfo
{
    public const int MaxAudioEndpointIdSize = 256;
    public const int MaxLocations = 8;

    public fixed char AudioEndpointId[MaxAudioEndpointIdSize];
    public uint LocationCount;
    public LocationArray Locations;

    [InlineArray(MaxLocations)]
    public struct LocationArray
    {
        private Guid _first;
    }
}

/// <summary>Constant effect: envelope + magnitude. Union member for Kind=Constant.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackConstantParams
{
    public GameInputForceFeedbackEnvelope Envelope;
    public GameInputForceFeedbackMagnitude Magnitude;
}

/// <summary>Ramp effect: envelope + start/end magnitude. Union member for Kind=Ramp.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackRampParams
{
    public GameInputForceFeedbackEnvelope Envelope;
    public GameInputForceFeedbackMagnitude StartMagnitude;
    public GameInputForceFeedbackMagnitude EndMagnitude;
}

/// <summary>Periodic effect: envelope + magnitude + frequency, phase, bias. Union member for Sine/Square/Triangle/Sawtooth.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackPeriodicParams
{
    public GameInputForceFeedbackEnvelope Envelope;
    public GameInputForceFeedbackMagnitude Magnitude;
    public float Frequency;
    public float Phase;
    public float Bias;
}

/// <summary>Condition effect: magnitude + coefficients. Union member for Spring/Friction/Damper/Inertia.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackConditionParams
{
    public GameInputForceFeedbackMagnitude Magnitude;
    public float PositiveCoefficient;
    public float NegativeCoefficient;
    public float MaxPositiveMagnitude;
    public float MaxNegativeMagnitude;
    public float DeadZone;
    public float Bias;
}

/// <summary>GameInputForceFeedbackParams: kind plus a union of all effect kinds.</summary>
/// <remarks>The envelope starts with a uint64_t, so the union is 8-byte aligned and begins at offset 8, not 4.</remarks>
[StructLayout(LayoutKind.Explicit)]
internal struct GameInputForceFeedbackParamsUnion
{
    [FieldOffset(0)] public int Kind;
    [FieldOffset(8)] public GameInputForceFeedbackConstantParams Constant;
    [FieldOffset(8)] public GameInputForceFeedbackRampParams Ramp;
    [FieldOffset(8)] public GameInputForceFeedbackPeriodicParams Periodic;
    [FieldOffset(8)] public GameInputForceFeedbackConditionParams Condition;
}

/// <summary>Envelope. Durations are in microseconds.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackEnvelope
{
    public ulong AttackDuration;
    public ulong SustainDuration;
    public ulong ReleaseDuration;
    public float AttackGain;
    public float SustainGain;
    public float ReleaseGain;
    public uint PlayCount;
    public ulong RepeatDelay;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputForceFeedbackMagnitude
{
    public float LinearX, LinearY, LinearZ;
    public float AngularX, AngularY, AngularZ;
    public float Normal;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputRumbleParams
{
    public float LowFrequency;
    public float HighFrequency;
    public float LeftTrigger;
    public float RightTrigger;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputGamepadState
{
    public uint Buttons;
    public float LeftTrigger;
    public float RightTrigger;
    public float LeftThumbstickX;
    public float LeftThumbstickY;
    public float RightThumbstickX;
    public float RightThumbstickY;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputMouseState
{
    public uint Buttons;
    public uint Positions;
    public long PositionX;
    public long PositionY;
    public long AbsolutePositionX;
    public long AbsolutePositionY;
    public long WheelX;
    public long WheelY;
}

/// <summary>GameInputKeyState. 12 bytes: isDeadKey is a one-byte C++ bool directly after virtualKey.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputKeyState
{
    public uint ScanCode;
    public uint CodePoint;
    public byte VirtualKey;
    public byte IsDeadKey;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputSensorsState
{
    public float AccelerationInGX, AccelerationInGY, AccelerationInGZ;
    public float AngularVelocityInRadPerSecX, AngularVelocityInRadPerSecY, AngularVelocityInRadPerSecZ;
    public float HeadingInDegreesFromMagneticNorth;
    public uint HeadingAccuracy;
    public float OrientationW, OrientationX, OrientationY, OrientationZ;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputArcadeStickState
{
    public uint Buttons;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputFlightStickState
{
    public uint Buttons;
    public int HatSwitch;
    public float Roll, Pitch, Yaw, Throttle;
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputRacingWheelState
{
    public uint Buttons;
    public int PatternShifterGear;
    public float Wheel, Throttle, Brake, Clutch, Handbrake;
}

/// <summary>Force feedback effect state.</summary>
internal enum GameInputFeedbackEffectState
{
    Stopped = 0,
    Running = 1,
    Paused = 2
}

/// <summary>Force feedback effect kind (matches GameInputForceFeedbackEffectKind).</summary>
internal enum GameInputForceFeedbackEffectKind
{
    Constant = 0,
    Ramp = 1,
    SineWave = 2,
    SquareWave = 3,
    TriangleWave = 4,
    SawtoothUpWave = 5,
    SawtoothDownWave = 6,
    Spring = 7,
    Friction = 8,
    Damper = 9,
    Inertia = 10
}

/// <summary>Axis mapping: how a logical axis is mapped from controller elements (axis/button/switch).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputAxisMapping
{
    public int ControllerElementKind;
    public uint ControllerIndex;
    public byte IsInverted;
    public byte FromTwoButtons;
    public uint ButtonMinIndexValue;
    public int ReferenceDirection;
}

/// <summary>Button mapping: how a logical button is mapped from controller elements.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct GameInputButtonMapping
{
    public int ControllerElementKind;
    public uint ControllerIndex;
    public byte IsInverted;
    public int SwitchPosition;
}

internal enum GameInputRawDeviceReportKind
{
    InputReport = 0,
    OutputReport = 1
}

[StructLayout(LayoutKind.Sequential)]
internal struct GameInputRawDeviceReportInfo
{
    public GameInputRawDeviceReportKind Kind;
    public uint Id;
    public uint Size;
}
