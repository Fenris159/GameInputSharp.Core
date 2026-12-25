// An in-memory GameInput runtime: COM objects in unmanaged memory with hand-built vtables, so the interop layer runs
// unchanged without the real DLL, hardware or Windows. Every object counts its references, which lets tests detect leaks
// and double releases. Behavior follows what was observed on the real 3.4 and 4.1 runtimes:
//  - blocking enumeration calls back before RegisterDeviceCallback returns, async enumeration later;
//  - callbacks arrive on their own, except while a dispatcher exists: then they wait for Dispatch, which stops when its
//    quota is used up and reports that by its return value, not by signalling the wait handle again. Of several
//    dispatchers, only one is signalled per callback. Callbacks that still wait when the last one is released are lost;
//  - real callbacks arrive on a worker thread; here they run on the thread that causes them, so tests are deterministic;
//  - a kind filter of 0 matches no device;
//  - Get*Reading, GetDevice, Create* and Find* return a reference that the caller owns.

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using GameInputSharp.Core;
using GameInputSharp.Core.Native;

namespace GameInputSharp.Tests;

/// <summary>A COM object in unmanaged memory. The memory is never freed, so a late access is detected instead of crashing.</summary>
internal unsafe class FakeObject
{
    private static readonly ConcurrentDictionary<IntPtr, FakeObject> s_objects = new();
    private readonly Guid _iid;
    private int _refCount = 1;

    public FakeObject(Guid iid, params void*[] methods)
    {
        _iid = iid;
        var vtable = (void**)NativeMemory.AllocZeroed((nuint)(methods.Length + 3), (nuint)sizeof(void*));
        vtable[0] = (delegate* unmanaged[Stdcall]<IntPtr, Guid*, IntPtr*, int>)&QueryInterface;
        vtable[1] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&AddRef;
        vtable[2] = (delegate* unmanaged[Stdcall]<IntPtr, uint>)&Release;
        for (int i = 0; i < methods.Length; i++)
            vtable[i + 3] = methods[i];
        var instance = (void***)NativeMemory.Alloc((nuint)sizeof(void*));
        *instance = vtable;
        Ptr = (IntPtr)instance;
        s_objects[Ptr] = this;
    }

    public IntPtr Ptr { get; }

    /// <summary>Starts at 1: the reference held by the fake runtime (or handed to the caller for objects the caller creates).</summary>
    public int RefCount => Volatile.Read(ref _refCount);

    public static T Get<T>(IntPtr ptr) where T : FakeObject => (T)s_objects[ptr];

    public IntPtr AddRefAndGetPtr()
    {
        Interlocked.Increment(ref _refCount);
        return Ptr;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int QueryInterface(IntPtr self, Guid* iid, IntPtr* result)
    {
        var o = s_objects[self];
        bool supported = *iid == o._iid;
        *result = supported ? o.AddRefAndGetPtr() : IntPtr.Zero;
        return supported ? 0 : unchecked((int)0x80004002);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint AddRef(IntPtr self) => (uint)Interlocked.Increment(ref s_objects[self]._refCount);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint Release(IntPtr self) => (uint)Interlocked.Decrement(ref s_objects[self]._refCount);
}

internal sealed unsafe class FakeDevice : FakeObject
{
    private readonly GameInputDeviceInfo* _info;

    public FakeDevice(uint supportedInput, string name, byte id) : base(IGameInputDevice.Iid,
        (delegate* unmanaged[Stdcall]<IntPtr, GameInputDeviceInfo**, int>)&GetDeviceInfo,
        (delegate* unmanaged[Stdcall]<IntPtr, GameInputHapticInfo*, int>)&GetHapticInfo,
        (delegate* unmanaged[Stdcall]<IntPtr, uint>)&GetDeviceStatus,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, IntPtr*, int>)&CreateForceFeedbackEffect,
        null,
        null,
        (delegate* unmanaged[Stdcall]<IntPtr, float*, void>)&SetRumbleState,
        null,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&CreateInputMapper,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, int>)&GetExtraCount,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, uint*, int>)&GetExtraCount,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, byte*, int>)&GetExtraIndexes,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, uint, byte*, int>)&GetExtraIndexes)
    {
        SupportedInput = supportedInput;
        Id = Enumerable.Repeat(id, AppLocalDeviceId.Size).ToArray();
        byte[] utf8 = Encoding.UTF8.GetBytes(name + '\0');
        var nativeName = (byte*)NativeMemory.Alloc((nuint)utf8.Length);
        utf8.CopyTo(new Span<byte>(nativeName, utf8.Length));
        _info = (GameInputDeviceInfo*)NativeMemory.AllocZeroed((nuint)sizeof(GameInputDeviceInfo));
        _info->VendorId = 0x045E;
        _info->ProductId = id;
        _info->DeviceFamily = 3;
        _info->SupportedInput = supportedInput;
        _info->DeviceId = AppLocalDeviceId.FromBytes(Id);
        _info->DisplayName = (IntPtr)nativeName;
    }

    public uint SupportedInput { get; }
    public byte[] Id { get; }
    public uint Status = GameInputNative.GameInputDeviceConnected;
    public FakeReading? Reading;
    public float[]? Rumble;
    public FakeEffect? Effect;
    public byte[]? EffectParams;
    public FakeObject? Mapper;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetDeviceInfo(IntPtr self, GameInputDeviceInfo** info)
    {
        *info = Get<FakeDevice>(self)._info;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetHapticInfo(IntPtr self, GameInputHapticInfo* info)
    {
        "endpoint\0garbage".CopyTo(new Span<char>(info->AudioEndpointId, GameInputHapticInfo.MaxAudioEndpointIdSize));
        info->LocationCount = 2;
        info->Locations[0] = new Guid(1, 0, 0, new byte[8]);
        info->Locations[1] = new Guid(2, 0, 0, new byte[8]);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetDeviceStatus(IntPtr self) => Get<FakeDevice>(self).Status;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateForceFeedbackEffect(IntPtr self, uint motorIndex, byte* parameters, IntPtr* effect)
    {
        var device = Get<FakeDevice>(self);
        device.EffectParams = new Span<byte>(parameters, 112).ToArray();
        device.Effect = new FakeEffect();
        *effect = device.Effect.Ptr;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SetRumbleState(IntPtr self, float* rumble) => Get<FakeDevice>(self).Rumble = new Span<float>(rumble, 4).ToArray();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateInputMapper(IntPtr self, IntPtr* mapper)
    {
        var fake = new FakeObject(Guid.Empty,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&ArcadeStickButton,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&FlightStickAxis,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&FlightStickButton,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&GamepadAxis,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&GamepadButton,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&RacingWheelAxis,
            (delegate* unmanaged[Stdcall]<IntPtr, int, byte*, byte>)&RacingWheelButton);
        Get<FakeDevice>(self).Mapper = fake;
        *mapper = fake.Ptr;
        return 0;
    }

    // Each method reports its own vtable slot as the controller index. Offsets are those of GameInput*Mapping in the header.
    private static byte Map(byte* mapping, uint slot)
    {
        *(int*)mapping = 1;
        *(uint*)(mapping + 4) = slot;
        mapping[8] = 1;
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte ArcadeStickButton(IntPtr self, int element, byte* m) => Map(m, 3);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte FlightStickAxis(IntPtr self, int element, byte* m) => Map(m, 4);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte FlightStickButton(IntPtr self, int element, byte* m) => Map(m, 5);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte GamepadAxis(IntPtr self, int element, byte* m) => Map(m, 6);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte GamepadButton(IntPtr self, int element, byte* m) => Map(m, 7);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte RacingWheelAxis(IntPtr self, int element, byte* m) => Map(m, 8);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])] private static byte RacingWheelButton(IntPtr self, int element, byte* m) => Map(m, 9);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetExtraCount(IntPtr self, uint inputKind, uint* count)
    {
        *count = 5;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetExtraIndexes(IntPtr self, uint inputKind, uint count, byte* indexes)
    {
        for (byte i = 0; i < count; i++)
            indexes[i] = (byte)(i + 10);
        return 0;
    }
}

internal sealed unsafe class FakeEffect() : FakeObject(Guid.Empty,
    null,
    null,
    null,
    null,
    null,
    (delegate* unmanaged[Stdcall]<IntPtr, byte*, byte>)&SetParams,
    null,
    (delegate* unmanaged[Stdcall]<IntPtr, int, void>)&SetState)
{
    public int State;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static byte SetParams(IntPtr self, byte* parameters) => 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SetState(IntPtr self, int state) => Get<FakeEffect>(self).State = state;
}

internal sealed unsafe class FakeReading(FakeDevice device, uint inputKind) : FakeObject(Guid.Empty,
    (delegate* unmanaged[Stdcall]<IntPtr, uint>)&GetInputKind,
    (delegate* unmanaged[Stdcall]<IntPtr, ulong>)&GetTimestamp,
    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, void>)&GetDevice,
    (delegate* unmanaged[Stdcall]<IntPtr, uint>)&GetControllerAxisCount,
    (delegate* unmanaged[Stdcall]<IntPtr, uint, float*, uint>)&GetControllerAxisState,
    (delegate* unmanaged[Stdcall]<IntPtr, uint>)&GetControllerButtonCount,
    (delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, uint>)&GetControllerButtonState,
    null,
    null,
    (delegate* unmanaged[Stdcall]<IntPtr, uint>)&GetKeyCount,
    (delegate* unmanaged[Stdcall]<IntPtr, uint, byte*, uint>)&GetKeyState,
    (delegate* unmanaged[Stdcall]<IntPtr, uint*, byte>)&GetMouseState,
    null,
    null,
    null,
    (delegate* unmanaged[Stdcall]<IntPtr, float*, byte>)&GetGamepadState,
    null,
    (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, byte>)&GetRawReport)
{
    public FakeDevice Device { get; } = device;
    public uint InputKind { get; } = inputKind;
    public ulong Timestamp;
    public uint GamepadButtons;
    public float LeftTrigger;
    public bool[] Buttons = [];
    public float[] Axes = [];
    public (uint ScanCode, uint CodePoint, byte VirtualKey, bool IsDeadKey)[] Keys = [];
    public (uint Buttons, uint Positions, long[] Values) Mouse = (0, 0, new long[6]);
    public FakeObject? RawReport;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static byte GetMouseState(IntPtr self, uint* state)
    {
        var mouse = Get<FakeReading>(self).Mouse;
        state[0] = mouse.Buttons;
        state[1] = mouse.Positions;
        mouse.Values.CopyTo(new Span<long>(state + 2, 6));
        return 1;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetInputKind(IntPtr self) => Get<FakeReading>(self).InputKind;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static ulong GetTimestamp(IntPtr self) => Get<FakeReading>(self).Timestamp;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void GetDevice(IntPtr self, IntPtr* device) => *device = Get<FakeReading>(self).Device.AddRefAndGetPtr();

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetControllerAxisCount(IntPtr self) => (uint)Get<FakeReading>(self).Axes.Length;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetControllerAxisState(IntPtr self, uint count, float* state)
    {
        for (int i = 0; i < count; i++)
            state[i] = Get<FakeReading>(self).Axes[i];
        return count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetControllerButtonCount(IntPtr self) => (uint)Get<FakeReading>(self).Buttons.Length;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetControllerButtonState(IntPtr self, uint count, byte* state)
    {
        for (int i = 0; i < count; i++)
            state[i] = Get<FakeReading>(self).Buttons[i] ? (byte)1 : (byte)0;
        return count;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetKeyCount(IntPtr self) => (uint)Get<FakeReading>(self).Keys.Length;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint GetKeyState(IntPtr self, uint count, byte* state)
    {
        var keys = Get<FakeReading>(self).Keys;
        uint written = Math.Min(count, (uint)keys.Length);
        for (int i = 0; i < written; i++, state += 12)
        {
            *(uint*)state = keys[i].ScanCode;
            *(uint*)(state + 4) = keys[i].CodePoint;
            state[8] = keys[i].VirtualKey;
            state[9] = keys[i].IsDeadKey ? (byte)1 : (byte)0;
            state[10] = state[11] = 0xCC;  // C++ leaves the padding uninitialized
        }
        return written;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static byte GetGamepadState(IntPtr self, float* state)
    {
        var reading = Get<FakeReading>(self);
        *(uint*)state = reading.GamepadButtons;
        state[1] = reading.LeftTrigger;
        return (reading.InputKind & GameInputNative.GameInputKindGamepad) != 0 ? (byte)1 : (byte)0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static byte GetRawReport(IntPtr self, IntPtr* report)
    {
        var reading = Get<FakeReading>(self);
        reading.RawReport = new FakeObject(Guid.Empty);
        *report = reading.RawReport.Ptr;
        return 1;
    }
}

internal sealed unsafe class FakeGameInput : FakeObject
{
    public sealed record Registration(ulong Token, char Type, uint Filter, uint StatusFilter, IntPtr Context, IntPtr Callback)
    {
        public void InvokeDevice(IntPtr device, uint current, uint previous) =>
            ((delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, ulong, uint, uint, void>)Callback)(Token, Context, device, 42, current, previous);

        public void InvokeReading(IntPtr reading) =>
            ((delegate* unmanaged[Stdcall]<ulong, IntPtr, IntPtr, void>)Callback)(Token, Context, reading);
    }

    private readonly ConcurrentQueue<Action> _pending = new();
    private readonly List<FakeDispatcher> _dispatchers = new();
    private ulong _lastToken;

    public FakeGameInput(params FakeDevice[] devices) : base(Guid.Empty,
        (delegate* unmanaged[Stdcall]<IntPtr, ulong>)&GetCurrentTimestamp,
        (delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr, IntPtr*, int>)&GetCurrentReading,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr*, int>)&GetNextReading,
        null,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)&RegisterReadingCallback,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, uint, int, IntPtr, IntPtr, ulong*, int>)&RegisterDeviceCallback,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, uint, IntPtr, IntPtr, ulong*, int>)&RegisterSystemButtonCallback,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr, IntPtr, ulong*, int>)&RegisterKeyboardLayoutCallback,
        null,
        (delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)&UnregisterCallback,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&CreateDispatcher,
        (delegate* unmanaged[Stdcall]<IntPtr, byte*, IntPtr*, int>)&FindDeviceFromId)
    {
        Devices = devices.ToList();
    }

    public List<FakeDevice> Devices { get; }
    public List<Registration> Registrations { get; } = new();
    public int DeviceRegistrationCount { get; private set; }

    /// <summary>Returns an IGameInput that owns a reference, as GameInputInitialize does.</summary>
    public IGameInput Create() => new(AddRefAndGetPtr());

    public void Connect(FakeDevice device)
    {
        Devices.Add(device);
        ChangeStatus(device, GameInputNative.GameInputDeviceConnected);
    }

    public void Disconnect(FakeDevice device)
    {
        Devices.Remove(device);
        ChangeStatus(device, GameInputNative.GameInputDeviceNoStatus);
    }

    public void ChangeStatus(FakeDevice device, uint status)
    {
        uint previous = device.Status == status ? 0 : device.Status;
        device.Status = status;
        foreach (var r in Registrations.Where(r => r.Type == 'D' && (r.Filter & device.SupportedInput) != 0 && (r.StatusFilter & (status ^ previous)) != 0).ToList())
            Deliver(() => r.InvokeDevice(device.Ptr, status, previous));
    }

    /// <summary>Delivers a reading to the reading callbacks that are registered for its kind.</summary>
    public void Send(FakeReading reading)
    {
        foreach (var r in Registrations.Where(r => r.Type == 'R' && (r.Filter & reading.InputKind) != 0).ToList())
            Deliver(() => r.InvokeReading(reading.Ptr));
    }

    private void Deliver(Action callback)
    {
        var dispatchers = _dispatchers.Where(d => d.RefCount > 0).ToList();
        if (dispatchers.Count == 0)
        {
            callback();
            return;
        }
        _pending.Enqueue(callback);
        dispatchers[0].Signal();
    }

    private ulong Add(char type, uint filter, uint statusFilter, IntPtr context, IntPtr callback)
    {
        Registrations.Add(new Registration(++_lastToken, type, filter, statusFilter, context, callback));
        return _lastToken;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static ulong GetCurrentTimestamp(IntPtr self) => 1234;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetCurrentReading(IntPtr self, uint inputKind, IntPtr device, IntPtr* reading)
    {
        var match = Get<FakeGameInput>(self).Devices.FirstOrDefault(d =>
            (device == IntPtr.Zero || d.Ptr == device) && d.Reading != null && (d.Reading.InputKind & inputKind) != 0);
        *reading = match?.Reading!.AddRefAndGetPtr() ?? IntPtr.Zero;
        return match != null ? 0 : unchecked((int)0x838A0003);  // GAMEINPUT_E_READING_NOT_FOUND
    }

    /// <summary>The fake has no history: every reference is too old, like the placeholder reading of a device without input.</summary>
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int GetNextReading(IntPtr self, IntPtr reference, uint inputKind, IntPtr device, IntPtr* reading)
    {
        *reading = IntPtr.Zero;
        return unchecked((int)0x838A0004);  // GAMEINPUT_E_REFERENCE_READING_TOO_OLD
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RegisterReadingCallback(IntPtr self, IntPtr device, uint inputKind, IntPtr context, IntPtr callback, ulong* token)
    {
        *token = Get<FakeGameInput>(self).Add('R', inputKind, 0, context, callback);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RegisterDeviceCallback(IntPtr self, IntPtr device, uint inputKind, uint statusFilter, int enumerationKind, IntPtr context, IntPtr callback, ulong* token)
    {
        var fake = Get<FakeGameInput>(self);
        fake.DeviceRegistrationCount++;
        *token = fake.Add('D', inputKind, statusFilter, context, callback);
        var registration = fake.Registrations[^1];
        foreach (var d in fake.Devices.Where(d => (d.SupportedInput & inputKind) != 0).ToList())
        {
            void Invoke() => registration.InvokeDevice(d.Ptr, d.Status, 0);
            if (enumerationKind == GameInputNative.GameInputBlockingEnumeration)
                Invoke();
            else if (enumerationKind == GameInputNative.GameInputAsyncEnumeration)
                fake.Deliver(Invoke);
        }
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RegisterSystemButtonCallback(IntPtr self, IntPtr device, uint buttonFilter, IntPtr context, IntPtr callback, ulong* token)
    {
        *token = Get<FakeGameInput>(self).Add('S', buttonFilter, 0, context, callback);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int RegisterKeyboardLayoutCallback(IntPtr self, IntPtr device, IntPtr context, IntPtr callback, ulong* token)
    {
        *token = Get<FakeGameInput>(self).Add('K', 0, 0, context, callback);
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static byte UnregisterCallback(IntPtr self, ulong token) =>
        Get<FakeGameInput>(self).Registrations.RemoveAll(r => r.Token == token) > 0 ? (byte)1 : (byte)0;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int CreateDispatcher(IntPtr self, IntPtr* dispatcher)
    {
        var fake = Get<FakeGameInput>(self);
        fake._dispatchers.Add(new FakeDispatcher(fake._pending));
        *dispatcher = fake._dispatchers[^1].Ptr;
        return 0;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int FindDeviceFromId(IntPtr self, byte* id, IntPtr* device)
    {
        byte[] wanted = new Span<byte>(id, AppLocalDeviceId.Size).ToArray();
        var match = Get<FakeGameInput>(self).Devices.FirstOrDefault(d => d.Id.SequenceEqual(wanted));
        *device = match?.AddRefAndGetPtr() ?? IntPtr.Zero;
        return match != null ? 0 : unchecked((int)0x838A0002);  // GAMEINPUT_E_DEVICE_NOT_FOUND
    }

    private sealed class FakeDispatcher(ConcurrentQueue<Action> pending) : FakeObject(Guid.Empty,
        (delegate* unmanaged[Stdcall]<IntPtr, ulong, byte>)&Dispatch,
        (delegate* unmanaged[Stdcall]<IntPtr, IntPtr*, int>)&OpenWaitHandle)
    {
        private readonly ConcurrentQueue<Action> _pending = pending;
        private readonly EventWaitHandle _workArrived = new(false, EventResetMode.AutoReset);

        public void Signal() => _workArrived.Set();

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static int OpenWaitHandle(IntPtr self, IntPtr* handle)
        {
            // The caller closes the handle, so the fake keeps a view that does not own it.
            var workArrived = Get<FakeDispatcher>(self)._workArrived;
            *handle = workArrived.SafeWaitHandle.DangerousGetHandle();
            workArrived.SafeWaitHandle.SetHandleAsInvalid();
            workArrived.SafeWaitHandle = new Microsoft.Win32.SafeHandles.SafeWaitHandle(*handle, ownsHandle: false);
            return 0;
        }

        /// <summary>One callback per microsecond, and at least one.</summary>
        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
        private static byte Dispatch(IntPtr self, ulong quota)
        {
            var pending = Get<FakeDispatcher>(self)._pending;
            for (ulong i = 0; i < Math.Max(quota, 1) && pending.TryDequeue(out var action); i++)
                action();
            return pending.IsEmpty ? (byte)0 : (byte)1;
        }
    }
}
