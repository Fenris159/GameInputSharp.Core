// Receivers for native GameInput callbacks. GameInput calls these on its own worker threads, or on the thread that calls
// Dispatch while a dispatcher exists. GameInputManager drains them on the caller's thread.

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using GameInputSharp.Abstractions;
using GameInputSharp.Core.Native;

namespace GameInputSharp.Core;

/// <summary>Receives device callbacks. The device pointer is only borrowed for the duration of the call.</summary>
internal interface IDeviceCallbackSink
{
    void OnDevice(IntPtr device, ulong timestamp, uint currentStatus, uint previousStatus);
}

/// <summary>Queues device status changes for <see cref="GameInputManager.DeviceCallback"/>.</summary>
internal sealed class DeviceEventQueue : IDeviceCallbackSink
{
    private readonly ConcurrentQueue<DeviceCallbackEventArgs> _events = new();

    public void OnDevice(IntPtr device, ulong timestamp, uint currentStatus, uint previousStatus) =>
        _events.Enqueue(new DeviceCallbackEventArgs(timestamp, currentStatus, previousStatus, GameInputInterop.GetDeviceIdFromPtr(device)));

    public bool TryDequeue(out DeviceCallbackEventArgs? args) => _events.TryDequeue(out args);
}

/// <summary>
/// Keeps the list of connected devices up to date through one device callback that stays registered.
/// </summary>
/// <remarks>
/// GameInput discovers devices in the background, and a blocking enumeration is not guaranteed to report all of them. A
/// callback that is registered only for the duration of one enumeration misses the late ones; this one does not. It also
/// means that only the first enumeration has to wait (about one second in GameInput 3.4 and 4.1).
/// </remarks>
internal sealed class DeviceTracker : IDeviceCallbackSink, IDisposable
{
    private readonly List<(IntPtr Device, string Id)> _connected = new();  // owns one reference per device
    private readonly IGameInput _gameInput;
    private readonly IntPtr _contextId;
    private ulong _token;
    private bool _disposed;

    private DeviceTracker(IGameInput gameInput)
    {
        _gameInput = gameInput;
        _contextId = GameInputInterop.AddCallbackContext(this);
    }

    /// <summary>Registers the callback and runs the initial blocking enumeration. Returns null if registration fails.</summary>
    public static DeviceTracker? TryStart(IGameInput gameInput)
    {
        var tracker = new DeviceTracker(gameInput);
        if (GameInputInterop.RegisterDeviceCallback(gameInput, GameInputNative.GameInputDeviceConnected, GameInputNative.GameInputBlockingEnumeration, tracker._contextId, out tracker._token))
            return tracker;
        tracker.Dispose();
        return null;
    }

    public int Count
    {
        get { lock (_connected) return _connected.Count; }
    }

    /// <summary>Returns the connected devices. The caller owns one reference to each and must release it.</summary>
    public IntPtr[] GetDevices()
    {
        lock (_connected)
        {
            var devices = new IntPtr[_connected.Count];
            for (int i = 0; i < devices.Length; i++)
            {
                devices[i] = _connected[i].Device;
                Marshal.AddRef(devices[i]);
            }
            return devices;
        }
    }

    public void OnDevice(IntPtr device, ulong timestamp, uint currentStatus, uint previousStatus)
    {
        if (device == IntPtr.Zero)
            return;
        string id = GameInputInterop.GetDeviceIdFromPtr(device);
        bool connected = (currentStatus & GameInputNative.GameInputDeviceConnected) != 0;
        IntPtr released = IntPtr.Zero;
        lock (_connected)
        {
            if (_disposed)
                return;
            // Match by ID as well: a device that was unplugged and plugged back in may come back as a different object.
            int index = _connected.FindIndex(d => d.Device == device || (id.Length != 0 && d.Id == id));
            if (index >= 0)
            {
                released = _connected[index].Device;
                _connected.RemoveAt(index);
            }
            if (connected)
            {
                Marshal.AddRef(device);
                _connected.Insert(index >= 0 ? index : _connected.Count, (device, id));
            }
        }
        if (released != IntPtr.Zero)
            Marshal.Release(released);
    }

    public void Dispose()
    {
        // Not under the lock: UnregisterCallback waits for callbacks in progress, and those take the lock.
        if (_token != 0)
            GameInputInterop.UnregisterCallback(_gameInput, _token);
        GameInputInterop.RemoveCallbackContext(_contextId);

        (IntPtr Device, string Id)[] devices;
        lock (_connected)
        {
            _disposed = true;
            devices = _connected.ToArray();
            _connected.Clear();
        }
        foreach (var (device, _) in devices)
            Marshal.Release(device);
    }
}

/// <summary>Bounded queue of readings for <see cref="GameInputManager.ReadingCallback"/>. Drops the oldest reading when full.</summary>
internal sealed class ReadingQueue : IDisposable
{
    /// <summary>About one second of input from a 1000 Hz mouse.</summary>
    public const int Capacity = 1024;

    private readonly Queue<IntPtr> _readings = new();  // owns one reference per reading
    private bool _overrun;
    private bool _disposed;

    /// <summary>Adds a reference to the reading and queues it.</summary>
    public void Enqueue(IntPtr reading)
    {
        if (reading == IntPtr.Zero)
            return;
        IntPtr dropped = IntPtr.Zero;
        lock (_readings)
        {
            if (_disposed)
                return;
            if (_readings.Count == Capacity)
            {
                dropped = _readings.Dequeue();
                _overrun = true;
            }
            Marshal.AddRef(reading);
            _readings.Enqueue(reading);
        }
        if (dropped != IntPtr.Zero)
            Marshal.Release(dropped);
    }

    /// <param name="reading">Receives the oldest reading; the caller owns the reference.</param>
    /// <param name="hasOverrun">True if readings were dropped since the previous call.</param>
    public bool TryDequeue(out IntPtr reading, out bool hasOverrun)
    {
        lock (_readings)
        {
            hasOverrun = _overrun;
            if (!_readings.TryDequeue(out reading))
                return false;
            _overrun = false;
            return true;
        }
    }

    public void Dispose()
    {
        lock (_readings)
        {
            _disposed = true;
            while (_readings.TryDequeue(out IntPtr reading))
                Marshal.Release(reading);
        }
    }
}
