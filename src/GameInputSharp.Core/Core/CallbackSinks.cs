// GameInputSharp.Core — receivers for native GameInput callbacks.
// This is a third-party C# wrapper library. It requires the official Microsoft.GameInput NuGet package.
// Not affiliated with, endorsed by, or supported by Microsoft Corporation. Intended for Windows PC development.
//
// GameInput calls these on its own worker threads, or on the thread that calls Dispatch while a dispatcher exists.
// GameInputManager drains them on the caller's thread. Apart from AddRef, no sink may call into GameInput while it holds its lock:
// a callback in progress can hold a lock inside GameInput and wait for ours.

using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using GameInputSharp.Abstractions;
using GameInputSharp.Core.Native;

namespace GameInputSharp.Core;

/// <summary>
/// An object that native callbacks can reach. Native code gets an ID instead of a GCHandle, so a callback that is still in
/// flight after the sink was disposed finds nothing instead of dereferencing a freed handle.
/// </summary>
internal abstract class CallbackSink : IDisposable
{
    private static readonly ConcurrentDictionary<IntPtr, CallbackSink> s_sinks = new();
    private static long s_lastContextId;

    protected CallbackSink()
    {
        ContextId = (IntPtr)Interlocked.Increment(ref s_lastContextId);
        s_sinks[ContextId] = this;
    }

    /// <summary>The context to pass to Register*Callback. Dispose the sink after unregistering.</summary>
    public IntPtr ContextId { get; }

    public static T? Find<T>(IntPtr contextId) where T : CallbackSink => s_sinks.GetValueOrDefault(contextId) as T;

    public virtual void Dispose() => s_sinks.TryRemove(ContextId, out _);
}

/// <summary>Queue of events, each with the token of the registration that caused it.</summary>
internal sealed class EventQueue<T> : CallbackSink
{
    private readonly ConcurrentQueue<(ulong Token, T Args)> _events = new();

    public int Count => _events.Count;

    public void Enqueue(ulong token, T args) => _events.Enqueue((token, args));

    public bool TryDequeue(out (ulong Token, T Args) item) => _events.TryDequeue(out item);
}

/// <summary>
/// Keeps the list of connected devices up to date through a device callback that stays registered, and records the changes
/// for <see cref="GameInputManager.DeviceCallback"/>.
/// </summary>
/// <remarks>
/// GameInput discovers devices in the background, and a blocking enumeration is not guaranteed to report all of them. A
/// callback that is registered only for the duration of one enumeration misses the late ones; this one does not. The list
/// and the events come from the same callback, so whoever sees an event also sees the list that belongs to it.
/// </remarks>
internal sealed class DeviceTracker(IGameInput gameInput) : CallbackSink
{
    // Each entry owns one reference to the device and holds its last change. That can be a disconnect: GameInput sends no
    // callback when an aggregate device is disabled, and none when the same one is created again.
    private readonly List<(IntPtr Device, DeviceCallbackEventArgs LastChange)> _known = new();
    private Queue<DeviceCallbackEventArgs>? _events;  // null until EnableEvents
    private ulong _token;
    private bool _disposed;

    /// <summary>
    /// Registers the native callback. Can be called again with another enumeration kind: devices that are already listed are
    /// not reported twice, and the new registration replaces the old one.
    /// </summary>
    /// <returns>The HRESULT. After a failure, an earlier registration stays active.</returns>
    public int Register(int enumerationKind)
    {
        int hr = GameInputInterop.RegisterDeviceCallback(gameInput, GameInputNative.GameInputDeviceConnected, enumerationKind, this, out ulong token);
        if (hr != 0)
            return hr;
        if (_token != 0)
            GameInputInterop.UnregisterCallback(gameInput, _token);
        _token = token;
        return hr;
    }

    /// <summary>Starts recording events, beginning with the devices that are already listed. Does nothing if already started.</summary>
    public void EnableEvents()
    {
        if (_events != null)
            return;
        CountDevices();  // records missed changes
        lock (_known)
            _events ??= new Queue<DeviceCallbackEventArgs>(_known.Select(d => d.LastChange).Where(c => IsConnected(c.CurrentStatus)));
    }

    public int EventCount
    {
        get { lock (_known) return _events?.Count ?? 0; }
    }

    public bool TryDequeueEvent([NotNullWhen(true)] out DeviceCallbackEventArgs? args)
    {
        args = null;
        lock (_known)
            return _events != null && _events.TryDequeue(out args);
    }

    /// <summary>Returns the connected devices. The caller owns one reference to each and must release it.</summary>
    public List<IntPtr> GetDevices()
    {
        (IntPtr Device, DeviceCallbackEventArgs LastChange)[] known;
        lock (_known)
        {
            known = _known.ToArray();
            foreach (var entry in known)
                Marshal.AddRef(entry.Device);
        }
        var devices = new List<IntPtr>(known.Length);
        foreach (var entry in known)
        {
            uint status = new IGameInputDevice(entry.Device).GetDeviceStatus();
            if (IsConnected(status) != IsConnected(entry.LastChange.CurrentStatus))
                RecordMissedChange(entry, status);
            if (IsConnected(status))
                devices.Add(entry.Device);
            else
                Marshal.Release(entry.Device);
        }
        return devices;
    }

    /// <summary>Records a change that GameInput has not reported, unless a callback has changed the entry in the meantime.</summary>
    private void RecordMissedChange((IntPtr Device, DeviceCallbackEventArgs LastChange) entry, uint status)
    {
        var change = new DeviceCallbackEventArgs(gameInput.GetCurrentTimestamp(), status, entry.LastChange.CurrentStatus, entry.LastChange.DeviceId);
        lock (_known)
        {
            int index = _known.IndexOf(entry);
            if (index < 0)
                return;
            _known[index] = (entry.Device, change);
            _events?.Enqueue(change);
        }
    }

    private static bool IsConnected(uint status) => (status & GameInputNative.GameInputDeviceConnected) != 0;

    public int CountDevices()
    {
        var devices = GetDevices();
        devices.ForEach(d => Marshal.Release(d));
        return devices.Count;
    }

    /// <param name="device">Only borrowed for the duration of the call.</param>
    /// <param name="timestamp">Time of the change.</param>
    /// <param name="currentStatus">GameInputDeviceStatus after the change.</param>
    /// <param name="previousStatus">GameInputDeviceStatus before the change.</param>
    public void OnDevice(IntPtr device, ulong timestamp, uint currentStatus, uint previousStatus)
    {
        if (device == IntPtr.Zero)
            return;
        var args = new DeviceCallbackEventArgs(timestamp, currentStatus, previousStatus, GameInputInterop.GetDeviceIdFromPtr(device));
        IntPtr released = IntPtr.Zero;
        lock (_known)
        {
            if (_disposed)
                return;
            int index = _known.FindIndex(d => d.Device == device);
            bool wasConnected = index >= 0 && IsConnected(_known[index].LastChange.CurrentStatus);
            if (IsConnected(currentStatus))
            {
                // A device that was unplugged and plugged back in may come back as a different object with the same ID. The
                // disconnect of the old object can arrive later; it must not remove the new one, so it matches by object only.
                if (index < 0 && args.DeviceId.Length != 0)
                    index = _known.FindIndex(d => d.LastChange.DeviceId == args.DeviceId);
                Marshal.AddRef(device);
                if (index >= 0)
                {
                    released = _known[index].Device;
                    _known[index] = (device, args);
                }
                else
                {
                    _known.Add((device, args));
                }
            }
            else
            {
                if (index < 0)
                    return;
                released = device;
                _known.RemoveAt(index);
            }
            if (IsConnected(currentStatus) != wasConnected)
                _events?.Enqueue(args);
        }
        if (released != IntPtr.Zero)
            Marshal.Release(released);
    }

    public override void Dispose()
    {
        // Not under the lock: UnregisterCallback waits for callbacks in progress, and those take the lock.
        if (_token != 0)
            GameInputInterop.UnregisterCallback(gameInput, _token);
        base.Dispose();

        IntPtr[] devices;
        lock (_known)
        {
            _disposed = true;
            devices = _known.Select(d => d.Device).ToArray();
            _known.Clear();
        }
        foreach (IntPtr device in devices)
            Marshal.Release(device);
    }
}

/// <summary>Bounded queue of readings for <see cref="GameInputManager.ReadingCallback"/>. Drops the oldest reading when full.</summary>
internal sealed class ReadingQueue : CallbackSink
{
    /// <summary>About one second of input from a 1000 Hz mouse.</summary>
    public const int Capacity = 1024;

    private readonly Queue<(ulong Token, IntPtr Reading)> _readings = new();  // owns one reference per reading
    private bool _overrun;
    private bool _disposed;

    public int Count
    {
        get { lock (_readings) return _readings.Count; }
    }

    /// <summary>Adds a reference to the reading and queues it.</summary>
    public void Enqueue(ulong token, IntPtr reading)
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
                dropped = _readings.Dequeue().Reading;
                _overrun = true;
            }
            Marshal.AddRef(reading);
            _readings.Enqueue((token, reading));
        }
        if (dropped != IntPtr.Zero)
            Marshal.Release(dropped);
    }

    /// <param name="item">Receives the oldest reading and the token of its registration; the caller owns the reference.</param>
    /// <param name="hasOverrun">True if readings were dropped since the previous call.</param>
    public bool TryDequeue(out (ulong Token, IntPtr Reading) item, out bool hasOverrun)
    {
        lock (_readings)
        {
            hasOverrun = _overrun;
            if (!_readings.TryDequeue(out item))
                return false;
            _overrun = false;
            return true;
        }
    }

    public override void Dispose()
    {
        base.Dispose();
        lock (_readings)
        {
            _disposed = true;
            while (_readings.TryDequeue(out var item))
                Marshal.Release(item.Reading);
        }
    }
}
